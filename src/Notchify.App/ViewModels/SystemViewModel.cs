using System.Collections.ObjectModel;
using Notchify.App.Hardware;
using Notchify.App.Mvvm;
using Notchify.Core.Formatting;

namespace Notchify.App.ViewModels;

public sealed class DriveItem
{
    public required string Name { get; init; }
    public required double Fraction { get; init; }
    public required string Detail { get; init; }
}

public sealed class SystemViewModel : ObservableObject
{
    private const int HistoryLength = 48;
    private readonly Queue<double> _cpuHistory = new();
    private readonly Queue<double> _gpuHistory = new();
    private readonly Queue<double> _netHistory = new();

    private string _cpuText = "—", _ramText = "—", _ramDetail = string.Empty, _gpuText = "—";
    private string _cpuTempText = "—", _gpuTempText = "—", _cpuTempSource = "Indisponível", _gpuTempSource = "Indisponível";
    private string _downText = "—", _upText = "—";
    private double _cpuFraction, _ramFraction, _gpuFraction, _cpuTempFraction, _gpuTempFraction;
    private double[]? _cpuSeries, _gpuSeries, _netSeries;
    private bool _hasData;

    public ObservableCollection<DriveItem> Drives { get; } = new();

    public bool HasData { get => _hasData; private set => Set(ref _hasData, value); }
    public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }
    public double CpuFraction { get => _cpuFraction; private set => Set(ref _cpuFraction, value); }
    public string RamText { get => _ramText; private set => Set(ref _ramText, value); }
    public string RamDetail { get => _ramDetail; private set => Set(ref _ramDetail, value); }
    public double RamFraction { get => _ramFraction; private set => Set(ref _ramFraction, value); }
    public string GpuText { get => _gpuText; private set => Set(ref _gpuText, value); }
    public double GpuFraction { get => _gpuFraction; private set => Set(ref _gpuFraction, value); }
    public string CpuTempText { get => _cpuTempText; private set => Set(ref _cpuTempText, value); }
    public double CpuTempFraction { get => _cpuTempFraction; private set => Set(ref _cpuTempFraction, value); }
    public string CpuTempSource { get => _cpuTempSource; private set => Set(ref _cpuTempSource, value); }
    public string GpuTempText { get => _gpuTempText; private set => Set(ref _gpuTempText, value); }
    public double GpuTempFraction { get => _gpuTempFraction; private set => Set(ref _gpuTempFraction, value); }
    public string GpuTempSource { get => _gpuTempSource; private set => Set(ref _gpuTempSource, value); }
    public string DownText { get => _downText; private set => Set(ref _downText, value); }
    public string UpText { get => _upText; private set => Set(ref _upText, value); }
    public double[]? CpuSeries { get => _cpuSeries; private set => Set(ref _cpuSeries, value); }
    public double[]? GpuSeries { get => _gpuSeries; private set => Set(ref _gpuSeries, value); }
    public double[]? NetSeries { get => _netSeries; private set => Set(ref _netSeries, value); }

    /// <summary>Call on the UI thread.</summary>
    public void Apply(SystemSnapshot s)
    {
        HasData = true;
        CpuText = Format.Percent(s.CpuPercent);
        CpuFraction = s.CpuPercent / 100;
        RamText = Format.Percent(s.RamPercent);
        RamFraction = s.RamPercent / 100;
        RamDetail = $"{Format.Bytes(s.RamUsedBytes)} de {Format.Bytes(s.RamTotalBytes)}";

        GpuText = s.GpuPercent is double g ? Format.Percent(g) : "—";
        GpuFraction = (s.GpuPercent ?? 0) / 100;

        CpuTempText = Format.Temperature(s.CpuTemperature);
        CpuTempFraction = TempFraction(s.CpuTemperature);
        CpuTempSource = s.CpuTemperatureSource is null ? "Indisponível neste sistema (veja o README)" : "Fonte: " + s.CpuTemperatureSource;
        GpuTempText = Format.Temperature(s.GpuTemperature);
        GpuTempFraction = TempFraction(s.GpuTemperature);
        GpuTempSource = s.GpuTemperatureSource is null ? "Indisponível neste sistema" : "Fonte: " + s.GpuTemperatureSource;

        DownText = Format.Speed(s.DownloadBytesPerSec);
        UpText = Format.Speed(s.UploadBytesPerSec);

        CpuSeries = Push(_cpuHistory, s.CpuPercent);
        GpuSeries = Push(_gpuHistory, s.GpuPercent ?? 0);
        NetSeries = Push(_netHistory, s.DownloadBytesPerSec + s.UploadBytesPerSec);

        var wanted = s.Drives.Take(3)
            .Select(d => new DriveItem { Name = d.Name, Fraction = d.Percent / 100, Detail = DriveDetail(d) })
            .ToList();
        if (!Drives.Select(d => d.Name + d.Detail).SequenceEqual(wanted.Select(d => d.Name + d.Detail)))
        {
            Drives.Clear();
            foreach (var d in wanted) Drives.Add(d);
        }
    }

    private static string DriveDetail(DriveUsage d) => $"{Format.Bytes(d.UsedBytes)} de {Format.Bytes(d.TotalBytes)}";

    private static double TempFraction(double? celsius) => celsius is double c ? Math.Clamp((c - 25) / 75.0, 0, 1) : 0;

    private static double[] Push(Queue<double> queue, double value)
    {
        if (queue.Count == 0)
            for (var i = 0; i < HistoryLength - 1; i++) queue.Enqueue(0);
        queue.Enqueue(value);
        while (queue.Count > HistoryLength) queue.Dequeue();
        return queue.ToArray();
    }
}
