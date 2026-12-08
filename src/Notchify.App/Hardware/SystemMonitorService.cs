using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using Notchify.App.Interop;
using Notchify.Core.Diagnostics;
using Notchify.Core.Hardware;

namespace Notchify.App.Hardware;

public sealed record DriveUsage(string Name, string Label, long TotalBytes, long UsedBytes)
{
    public double Percent => TotalBytes <= 0 ? 0 : UsedBytes * 100.0 / TotalBytes;
}

/// <summary>One sample of system health. Null means "not available on this machine".</summary>
public sealed record SystemSnapshot
{
    public double CpuPercent { get; init; }
    public double RamPercent { get; init; }
    public ulong RamUsedBytes { get; init; }
    public ulong RamTotalBytes { get; init; }
    public double? GpuPercent { get; init; }
    public double? CpuTemperature { get; init; }
    public string? CpuTemperatureSource { get; init; }
    public double? GpuTemperature { get; init; }
    public string? GpuTemperatureSource { get; init; }
    public double DownloadBytesPerSec { get; init; }
    public double UploadBytesPerSec { get; init; }
    public IReadOnlyList<DriveUsage> Drives { get; init; } = Array.Empty<DriveUsage>();
}

/// <summary>
/// Samples CPU, memory, GPU, temperatures, network and storage on a background thread,
/// only while <see cref="Active"/> (i.e. while the panel is open) to keep overhead tiny.
/// </summary>
public sealed class SystemMonitorService : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private bool _initialised;

    private ulong _prevIdle, _prevKernel, _prevUser;
    private long _prevRx, _prevTx;
    private DateTime _prevNetTime;
    private int _driveCounter;
    private IReadOnlyList<DriveUsage> _drives = Array.Empty<DriveUsage>();

    private PdhCounter? _gpuEngines;
    private PdhCounter? _thermalZones;
    private IGpuSensor? _gpuSensor;
    private string? _lhmNamespace;

    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(1.5);

    /// <summary>Raised on a background thread.</summary>
    public event EventHandler<SystemSnapshot>? Sampled;

    public SystemSnapshot? Latest { get; private set; }

    public bool Active
    {
        get => _cts is not null;
        set
        {
            lock (_gate)
            {
                if (value == (_cts is not null)) return;
                if (value)
                {
                    _cts = new CancellationTokenSource();
                    var token = _cts.Token;
                    _ = Task.Run(() => LoopAsync(token), token);
                }
                else
                {
                    _cts!.Cancel();
                    _cts.Dispose();
                    _cts = null;
                }
            }
        }
    }

    private async Task LoopAsync(CancellationToken token)
    {
        try
        {
            if (!_initialised) Initialise();
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var snapshot = Sample();
                    Latest = snapshot;
                    Sampled?.Invoke(this, snapshot);
                }
                catch (Exception ex)
                {
                    Log.Warn("System sample failed.", ex);
                }
                await Task.Delay(Interval, token);
            }
        }
        catch (OperationCanceledException) { }
    }

    private void Initialise()
    {
        _initialised = true;
        Native.GetSystemTimes(out var idle, out var kernel, out var user);
        (_prevIdle, _prevKernel, _prevUser) = (idle.Value, kernel.Value, user.Value);
        (_prevRx, _prevTx) = ReadNetworkTotals();
        _prevNetTime = DateTime.UtcNow;

        _gpuEngines = PdhCounter.TryCreate(@"\GPU Engine(*)\Utilization Percentage");
        _thermalZones = PdhCounter.TryCreate(@"\Thermal Zone Information(*)\High Precision Temperature");
        _gpuSensor = (IGpuSensor?)AmdAdlSensor.TryCreate() ?? NvidiaNvmlSensor.TryCreate();
        _lhmNamespace = DetectHardwareMonitorWmi();

        Log.Info($"System monitor: GPU engines={(_gpuEngines is not null)}, thermal zones={(_thermalZones is not null)}, " +
                 $"GPU sensor={_gpuSensor?.Source ?? "none"}, WMI sensors={_lhmNamespace ?? "none"}");
    }

    private SystemSnapshot Sample()
    {
        // CPU: share of non-idle time since the previous sample.
        double cpu = 0;
        if (Native.GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
        {
            var idle = idleFt.Value - _prevIdle;
            var kernel = kernelFt.Value - _prevKernel;
            var user = userFt.Value - _prevUser;
            var total = kernel + user; // kernel time includes idle time
            if (total > 0) cpu = Math.Clamp((total - idle) * 100.0 / total, 0, 100);
            (_prevIdle, _prevKernel, _prevUser) = (idleFt.Value, kernelFt.Value, userFt.Value);
        }

        var mem = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        Native.GlobalMemoryStatusEx(ref mem);
        var ramUsed = mem.ullTotalPhys - mem.ullAvailPhys;
        var ramPercent = mem.ullTotalPhys == 0 ? 0 : ramUsed * 100.0 / mem.ullTotalPhys;

        // GPU: Task-Manager-style aggregation of the GPU Engine counters; vendor API as fallback.
        double? gpu = null;
        var engines = _gpuEngines?.Sample();
        if (engines is not null) gpu = GpuEngineAggregator.Compute(engines) ?? 0;
        gpu ??= _gpuSensor?.ReadUtilization();

        var gpuTemp = _gpuSensor?.ReadTemperature();
        var gpuTempSource = gpuTemp is null ? null : _gpuSensor!.Source;
        var (cpuTemp, cpuTempSource) = ReadCpuTemperature();
        if (gpuTemp is null && _lhmNamespace is not null)
        {
            gpuTemp = QueryWmiTemperature(_lhmNamespace, isGpu: true);
            if (gpuTemp is not null) gpuTempSource = _lhmNamespace.Contains("Libre") ? "LibreHardwareMonitor" : "OpenHardwareMonitor";
        }

        // Network throughput.
        var now = DateTime.UtcNow;
        var (rx, tx) = ReadNetworkTotals();
        var seconds = Math.Max(0.001, (now - _prevNetTime).TotalSeconds);
        var down = Math.Max(0, (rx - _prevRx) / seconds);
        var up = Math.Max(0, (tx - _prevTx) / seconds);
        (_prevRx, _prevTx, _prevNetTime) = (rx, tx, now);

        // Storage changes slowly: refresh every ~10 samples.
        if (_driveCounter++ % 10 == 0) _drives = ReadDrives();

        return new SystemSnapshot
        {
            CpuPercent = cpu,
            RamPercent = ramPercent,
            RamUsedBytes = ramUsed,
            RamTotalBytes = mem.ullTotalPhys,
            GpuPercent = gpu,
            CpuTemperature = cpuTemp,
            CpuTemperatureSource = cpuTempSource,
            GpuTemperature = gpuTemp,
            GpuTemperatureSource = gpuTempSource,
            DownloadBytesPerSec = down,
            UploadBytesPerSec = up,
            Drives = _drives,
        };
    }

    private (double?, string?) ReadCpuTemperature()
    {
        if (_lhmNamespace is not null && QueryWmiTemperature(_lhmNamespace, isGpu: false) is double t)
            return (t, _lhmNamespace.Contains("Libre") ? "LibreHardwareMonitor" : "OpenHardwareMonitor");

        // ACPI thermal zones (no admin needed). Value is in tenths of Kelvin.
        var zones = _thermalZones?.Sample();
        if (zones is { Count: > 0 })
        {
            var max = zones.Select(z => z.Value / 10.0 - 273.15).Where(c => c is > 5 and < 125).DefaultIfEmpty(double.NaN).Max();
            if (!double.IsNaN(max)) return (max, "Zona térmica ACPI");
        }
        return (null, null);
    }

    /// <summary>If LibreHardwareMonitor/OpenHardwareMonitor is running, its WMI provider exposes exact sensors.</summary>
    private static string? DetectHardwareMonitorWmi()
    {
        foreach (var ns in new[] { @"root\LibreHardwareMonitor", @"root\OpenHardwareMonitor" })
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(ns, "SELECT Name FROM Sensor WHERE SensorType='Temperature'");
                searcher.Options.Timeout = TimeSpan.FromSeconds(2);
                using var results = searcher.Get();
                if (results.Count > 0) return ns;
            }
            catch
            {
                // Namespace not present: the tool isn't running.
            }
        }
        return null;
    }

    private static double? QueryWmiTemperature(string ns, bool isGpu)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(ns, "SELECT Name, Value, Identifier FROM Sensor WHERE SensorType='Temperature'");
            searcher.Options.Timeout = TimeSpan.FromSeconds(1);
            using var results = searcher.Get();
            double? best = null;
            foreach (ManagementBaseObject o in results)
            {
                var id = (o["Identifier"] as string ?? string.Empty).ToLowerInvariant();
                var name = (o["Name"] as string ?? string.Empty).ToLowerInvariant();
                var matches = isGpu ? id.Contains("gpu") : id.Contains("cpu");
                if (!matches) continue;
                var value = Convert.ToDouble(o["Value"]);
                if (value is <= 0 or > 125) continue;
                var preferred = isGpu ? name.Contains("core") || name.Contains("edge") : name.Contains("package") || name.Contains("tctl") || name.Contains("tdie");
                if (preferred) return value;
                best = Math.Max(best ?? 0, value);
            }
            return best;
        }
        catch
        {
            return null;
        }
    }

    private static (long Rx, long Tx) ReadNetworkTotals()
    {
        long rx = 0, tx = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var stats = nic.GetIPStatistics();
                rx += stats.BytesReceived;
                tx += stats.BytesSent;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Network statistics unavailable.", ex);
        }
        return (rx, tx);
    }

    private static IReadOnlyList<DriveUsage> ReadDrives()
    {
        var list = new List<DriveUsage>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Disco local" : d.VolumeLabel;
                list.Add(new DriveUsage(d.Name.TrimEnd('\\'), label, d.TotalSize, d.TotalSize - d.TotalFreeSpace));
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Drive information unavailable.", ex);
        }
        return list;
    }

    public void Dispose()
    {
        Active = false;
        _gpuEngines?.Dispose();
        _thermalZones?.Dispose();
        _gpuSensor?.Dispose();
    }
}
