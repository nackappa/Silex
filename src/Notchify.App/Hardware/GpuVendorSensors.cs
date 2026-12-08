using System.Runtime.InteropServices;
using Notchify.Core.Diagnostics;

namespace Notchify.App.Hardware;

/// <summary>GPU temperature / load straight from the vendor driver (no admin rights needed).</summary>
internal interface IGpuSensor : IDisposable
{
    string Source { get; }
    double? ReadTemperature();
    double? ReadUtilization();
}

/// <summary>AMD Display Library (atiadlxx.dll), shipped with every Radeon driver.</summary>
internal sealed class AmdAdlSensor : IGpuSensor
{
    private const string Dll = "atiadlxx.dll";
    private const int AdlOk = 0;
    private const int AdapterInfoSize = 1572;
    private const int MaxSensors = 256;
    private const int SensorTempEdge = 8;
    private const int SensorTempHotspot = 27;
    private const int SensorActivityGfx = 19;

    private delegate IntPtr AdlMallocCallback(int size);
    private static readonly AdlMallocCallback Malloc = size => Marshal.AllocHGlobal(size);

    private IntPtr _context;
    private readonly int _adapterIndex;
    private readonly IntPtr _pmLogBuffer;

    private AmdAdlSensor(IntPtr context, int adapterIndex)
    {
        _context = context;
        _adapterIndex = adapterIndex;
        _pmLogBuffer = Marshal.AllocHGlobal(4 + MaxSensors * 8);
    }

    public string Source => "AMD ADL";

    public static AmdAdlSensor? TryCreate()
    {
        try
        {
            if (ADL2_Main_Control_Create(Malloc, 1, out var context) != AdlOk) return null;
            if (ADL2_Adapter_NumberOfAdapters_Get(context, out var count) != AdlOk || count <= 0)
            {
                ADL2_Main_Control_Destroy(context);
                return null;
            }

            var size = count * AdapterInfoSize;
            var info = Marshal.AllocHGlobal(size);
            try
            {
                for (var i = 0; i < size; i++) Marshal.WriteByte(info, i, 0);
                if (ADL2_Adapter_AdapterInfo_Get(context, info, size) != AdlOk)
                {
                    ADL2_Main_Control_Destroy(context);
                    return null;
                }

                for (var i = 0; i < count; i++)
                {
                    var entry = info + i * AdapterInfoSize;
                    var index = Marshal.ReadInt32(entry, 4);
                    var vendor = Marshal.ReadInt32(entry, 276);
                    var present = Marshal.ReadInt32(entry, 792);
                    // ADL reports AMD's PCI vendor id as the decimal number 1002 (some docs show 0x1002).
                    if ((vendor != 1002 && vendor != 0x1002) || present == 0) continue;

                    var sensor = new AmdAdlSensor(context, index);
                    if (sensor.ReadTemperature() is not null || sensor.ReadUtilization() is not null)
                        return sensor;
                    sensor.FreeBufferOnly();
                }
            }
            finally
            {
                Marshal.FreeHGlobal(info);
            }

            ADL2_Main_Control_Destroy(context);
            return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
        catch (Exception ex)
        {
            Log.Warn("AMD ADL initialisation failed.", ex);
            return null;
        }
    }

    private bool ReadPmLog()
    {
        Marshal.WriteInt32(_pmLogBuffer, 0, 4 + MaxSensors * 8);
        return ADL2_New_QueryPMLogData_Get(_context, _adapterIndex, _pmLogBuffer) == AdlOk;
    }

    private int? Sensor(int id)
    {
        var supported = Marshal.ReadInt32(_pmLogBuffer, 4 + id * 8);
        if (supported == 0) return null;
        return Marshal.ReadInt32(_pmLogBuffer, 4 + id * 8 + 4);
    }

    public double? ReadTemperature()
    {
        try
        {
            if (ReadPmLog())
            {
                var t = Sensor(SensorTempEdge) ?? Sensor(SensorTempHotspot);
                if (t is >= 5 and <= 125) return t;
            }
            // Older GCN cards: OverdriveN reports millidegrees.
            if (ADL2_OverdriveN_Temperature_Get(_context, _adapterIndex, 1, out var milli) == AdlOk)
            {
                var c = milli / 1000.0;
                if (c is >= 5 and <= 125) return c;
            }
        }
        catch (EntryPointNotFoundException) { }
        return null;
    }

    public double? ReadUtilization()
    {
        try
        {
            if (ReadPmLog() && Sensor(SensorActivityGfx) is int a && a is >= 0 and <= 100) return a;
        }
        catch (EntryPointNotFoundException) { }
        return null;
    }

    private void FreeBufferOnly() => Marshal.FreeHGlobal(_pmLogBuffer);

    public void Dispose()
    {
        if (_context == IntPtr.Zero) return;
        try { ADL2_Main_Control_Destroy(_context); } catch { /* ignore */ }
        _context = IntPtr.Zero;
        Marshal.FreeHGlobal(_pmLogBuffer);
    }

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int ADL2_Main_Control_Create(AdlMallocCallback callback, int enumConnectedAdapters, out IntPtr context);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int ADL2_Main_Control_Destroy(IntPtr context);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr context, out int count);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int ADL2_Adapter_AdapterInfo_Get(IntPtr context, IntPtr info, int size);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int ADL2_New_QueryPMLogData_Get(IntPtr context, int adapterIndex, IntPtr data);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int ADL2_OverdriveN_Temperature_Get(IntPtr context, int adapterIndex, int temperatureType, out int temperature);
}

/// <summary>NVIDIA Management Library (nvml.dll), shipped with every GeForce driver.</summary>
internal sealed class NvidiaNvmlSensor : IGpuSensor
{
    private const string Dll = "nvml.dll";
    private IntPtr _device;

    private NvidiaNvmlSensor(IntPtr device) => _device = device;

    public string Source => "NVIDIA NVML";

    public static NvidiaNvmlSensor? TryCreate()
    {
        try
        {
            if (nvmlInit_v2() != 0) return null;
            if (nvmlDeviceGetHandleByIndex_v2(0, out var device) != 0)
            {
                nvmlShutdown();
                return null;
            }
            return new NvidiaNvmlSensor(device);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
    }

    public double? ReadTemperature()
    {
        try
        {
            return nvmlDeviceGetTemperature(_device, 0, out var t) == 0 && t is > 0 and < 130 ? t : null;
        }
        catch { return null; }
    }

    public double? ReadUtilization()
    {
        try
        {
            return nvmlDeviceGetUtilizationRates(_device, out var u) == 0 ? u.Gpu : null;
        }
        catch { return null; }
    }

    public void Dispose()
    {
        if (_device == IntPtr.Zero) return;
        _device = IntPtr.Zero;
        try { nvmlShutdown(); } catch { /* ignore */ }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlUtilization
    {
        public uint Gpu;
        public uint Memory;
    }

    [DllImport(Dll)] private static extern int nvmlInit_v2();
    [DllImport(Dll)] private static extern int nvmlShutdown();
    [DllImport(Dll)] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport(Dll)] private static extern int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint temp);
    [DllImport(Dll)] private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtilization utilization);
}
