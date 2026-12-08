using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using Notchify.Core.Audio;
using Notchify.Core.Diagnostics;

namespace Notchify.App.Audio;

/// <summary>
/// Captures what the speakers are playing (WASAPI loopback) and analyses it with an FFT.
/// Capture only runs while something needs it (<see cref="Demand"/>), and follows the
/// default output device when the user switches speakers/headphones.
/// </summary>
public sealed class LoopbackAudioService : IDisposable
{
    public const int BandCount = 18;
    private const int FftSize = 2048;
    private const int HopSize = 1024;      // ~21 ms at 48 kHz → ~46 analyses per second
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMilliseconds(180);

    private readonly object _gate = new();
    private readonly float[] _ring = new float[FftSize];
    private readonly float[] _block = new float[FftSize];
    private readonly float[] _bands = new float[BandCount];
    private readonly float[] _published = new float[BandCount];
    private static readonly Guid IeeeFloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");

    private int _ringFill;
    private int _ringWrite;
    private int _sinceLastAnalysis;
    private double _bass;
    private long _lastDataTicks;

    private MMDeviceEnumerator? _enumerator;
    private DeviceNotifier? _notifier;
    private WasapiLoopbackCapture? _capture;
    private SpectrumAnalyzer? _analyzer;
    private bool _demand;
    private bool _disposed;
    private int _restartScheduled;

    public bool IsCapturing => _capture is not null;

    /// <summary>Start or stop capturing depending on whether the UI needs audio data.</summary>
    public bool Demand
    {
        get => _demand;
        set
        {
            if (_demand == value) return;
            _demand = value;
            if (value) Start(); else Stop();
        }
    }

    /// <summary>Copies the latest band levels (0..1). Returns zeros when audio is silent or stale.</summary>
    public void ReadBands(Span<float> destination, out double bass)
    {
        lock (_gate)
        {
            var stale = DateTime.UtcNow.Ticks - _lastDataTicks > StaleAfter.Ticks;
            if (stale || _capture is null)
            {
                destination.Clear();
                bass = 0;
                return;
            }
            _published.AsSpan(0, Math.Min(BandCount, destination.Length)).CopyTo(destination);
            bass = _bass;
        }
    }

    private readonly object _lifecycle = new();

    private void Start()
    {
        lock (_lifecycle) StartCore();
    }

    private void StartCore()
    {
        if (_disposed || _capture is not null) return;
        try
        {
            _enumerator ??= new MMDeviceEnumerator();
            if (_notifier is null)
            {
                _notifier = new DeviceNotifier(ScheduleRestart);
                _enumerator.RegisterEndpointNotificationCallback(_notifier);
            }

            if (!_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                Log.Info("No audio output device; visualizer idle.");
                return;
            }

            var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var capture = new WasapiLoopbackCapture(device);
            _analyzer = new SpectrumAnalyzer(capture.WaveFormat.SampleRate, BandCount, FftSize)
            {
                BlockSeconds = (double)HopSize / capture.WaveFormat.SampleRate,
            };
            capture.DataAvailable += OnDataAvailable;
            capture.RecordingStopped += OnRecordingStopped;
            _ringFill = 0;
            _ringWrite = 0;
            _sinceLastAnalysis = 0;
            capture.StartRecording();
            _capture = capture;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not start loopback capture.", ex);
            _capture = null;
        }
    }

    private void Stop()
    {
        lock (_lifecycle) StopCore();
    }

    private void StopCore()
    {
        var capture = _capture;
        _capture = null;
        if (capture is null) return;
        try
        {
            capture.DataAvailable -= OnDataAvailable;
            capture.RecordingStopped -= OnRecordingStopped;
            capture.StopRecording();
            capture.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn("Error while stopping loopback capture.", ex);
        }
        lock (_gate)
        {
            Array.Clear(_published);
            _bass = 0;
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is not null)
        {
            Log.Warn("Loopback capture stopped unexpectedly.", e.Exception);
            ScheduleRestart();
        }
    }

    private void ScheduleRestart()
    {
        if (Interlocked.Exchange(ref _restartScheduled, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(700);
            Interlocked.Exchange(ref _restartScheduled, 0);
            if (_disposed || !_demand) return;
            Stop();
            Start();
        });
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        var capture = _capture;
        var analyzer = _analyzer;
        if (capture is null || analyzer is null || e.BytesRecorded <= 0) return;

        var format = capture.WaveFormat;
        var channels = Math.Max(1, format.Channels);
        var bytesPerSample = format.BitsPerSample / 8;
        var frameSize = bytesPerSample * channels;
        if (frameSize == 0) return;
        var isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat
                      || (format is WaveFormatExtensible ext && ext.SubFormat == IeeeFloatSubtype);

        var buffer = e.Buffer;
        var frames = e.BytesRecorded / frameSize;
        for (var f = 0; f < frames; f++)
        {
            var offset = f * frameSize;
            double sum = 0;
            for (var c = 0; c < channels; c++)
                sum += ReadSample(buffer, offset + c * bytesPerSample, bytesPerSample, isFloat);

            // Circular buffer: O(1) per sample.
            _ring[_ringWrite] = (float)(sum / channels);
            _ringWrite = (_ringWrite + 1) % FftSize;
            if (_ringFill < FftSize) _ringFill++;
            _sinceLastAnalysis++;

            if (_ringFill == FftSize && _sinceLastAnalysis >= HopSize)
            {
                _sinceLastAnalysis = 0;
                // Unroll the ring so the oldest sample comes first.
                var tail = FftSize - _ringWrite;
                Array.Copy(_ring, _ringWrite, _block, 0, tail);
                Array.Copy(_ring, 0, _block, tail, _ringWrite);
                var frame = analyzer.Analyze(_block, _bands);
                lock (_gate)
                {
                    Array.Copy(_bands, _published, BandCount);
                    _bass = frame.Bass;
                    _lastDataTicks = DateTime.UtcNow.Ticks;
                }
            }
        }
    }

    private static double ReadSample(byte[] buffer, int offset, int bytesPerSample, bool isFloat)
    {
        switch (bytesPerSample)
        {
            case 4 when isFloat:
                return BitConverter.ToSingle(buffer, offset);
            case 4:
                return BitConverter.ToInt32(buffer, offset) / 2147483648.0;
            case 3:
                var v = buffer[offset] | (buffer[offset + 1] << 8) | ((sbyte)buffer[offset + 2] << 16);
                return v / 8388608.0;
            case 2:
                return BitConverter.ToInt16(buffer, offset) / 32768.0;
            case 8 when isFloat:
                return BitConverter.ToDouble(buffer, offset);
            default:
                return 0;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
        try
        {
            if (_notifier is not null) _enumerator?.UnregisterEndpointNotificationCallback(_notifier);
            _enumerator?.Dispose();
        }
        catch { /* ignore */ }
    }

    /// <summary>Restarts capture when the default output device changes.</summary>
    private sealed class DeviceNotifier : IMMNotificationClient
    {
        private readonly Action _onChange;

        public DeviceNotifier(Action onChange) => _onChange = onChange;

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && role == Role.Multimedia) _onChange();
        }

        public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
