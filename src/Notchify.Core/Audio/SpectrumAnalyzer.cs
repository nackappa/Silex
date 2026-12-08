namespace Notchify.Core.Audio;

/// <summary>Loudness summary of one analysed block.</summary>
public readonly record struct SpectrumFrame(double Rms, double Bass);

/// <summary>
/// Turns a block of mono PCM samples into log-spaced frequency bands (0..1) suitable
/// for a minimalist bar visualiser. Uses a Hann window + FFT, maps amplitudes to dB with
/// a gentle high-frequency tilt (music energy falls off with frequency) and reports
/// silence as exact zeros so the bars rest when nothing is playing.
/// With <see cref="AutoGain"/> (default) the dB window follows the recent loudest band, so
/// the bars stay lively at any system volume, and sudden rises in a band (beats, attacks)
/// get an extra kick.
/// </summary>
public sealed class SpectrumAnalyzer
{
    private readonly double[] _window;
    private readonly double[] _re;
    private readonly double[] _im;
    private readonly double _windowSum;
    private readonly (int Lo, int Hi)[] _bandBins;
    private readonly double[] _bandWeightDb;
    private readonly (int Lo, int Hi) _bassBins;
    private readonly double[] _slowDb;      // per-band moving average, for transient emphasis
    private double _referenceDb = double.NaN;

    public SpectrumAnalyzer(int sampleRate, int bandCount = 20, int fftSize = 2048, double minHz = 40, double maxHz = 16000)
    {
        if (!Fft.IsPowerOfTwo(fftSize)) throw new ArgumentException("fftSize must be a power of two.", nameof(fftSize));
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (bandCount <= 0) throw new ArgumentOutOfRangeException(nameof(bandCount));

        SampleRate = sampleRate;
        FftSize = fftSize;
        BandCount = bandCount;

        _window = new double[fftSize];
        for (var i = 0; i < fftSize; i++)
        {
            _window[i] = 0.5 * (1 - Math.Cos(2 * Math.PI * i / (fftSize - 1)));
            _windowSum += _window[i];
        }
        _re = new double[fftSize];
        _im = new double[fftSize];

        var nyquist = sampleRate / 2.0;
        maxHz = Math.Min(maxHz, nyquist * 0.95);
        minHz = Math.Clamp(minHz, 10, maxHz / 2);
        var resolution = (double)sampleRate / fftSize;
        var maxBin = fftSize / 2 - 1;

        _bandBins = new (int, int)[bandCount];
        _bandWeightDb = new double[bandCount];
        for (var b = 0; b < bandCount; b++)
        {
            var f0 = minHz * Math.Pow(maxHz / minHz, (double)b / bandCount);
            var f1 = minHz * Math.Pow(maxHz / minHz, (double)(b + 1) / bandCount);
            var lo = Math.Clamp((int)Math.Floor(f0 / resolution), 1, maxBin);
            var hi = Math.Clamp((int)Math.Ceiling(f1 / resolution) - 1, lo, maxBin);
            _bandBins[b] = (lo, hi);
            var center = Math.Sqrt(f0 * f1);
            _bandWeightDb[b] = Math.Clamp(3.0 * Math.Log2(center / 300.0), -4, 9);
        }

        _bassBins = (Math.Max(1, (int)Math.Floor(40 / resolution)), Math.Max(1, (int)Math.Ceiling(140 / resolution)));
        _slowDb = new double[bandCount];
        Array.Fill(_slowDb, double.NaN);
        BlockSeconds = fftSize / 2.0 / sampleRate;
    }

    public int SampleRate { get; }
    public int FftSize { get; }
    public int BandCount { get; }

    /// <summary>Level (dBFS) mapped to 0.</summary>
    public double FloorDb { get; set; } = -62;
    /// <summary>Level (dBFS) mapped to 1.</summary>
    public double CeilingDb { get; set; } = -8;
    /// <summary>Blocks quieter than this RMS are treated as silence.</summary>
    public double SilenceRms { get; set; } = 1e-4;

    /// <summary>Normalise to the recent peak instead of fixed dBFS limits.</summary>
    public bool AutoGain { get; set; } = true;
    /// <summary>Dynamic range shown by the bars when <see cref="AutoGain"/> is on.</summary>
    public double AutoRangeDb { get; set; } = 30;
    /// <summary>How fast the reference level falls after loud passages (dB per second).</summary>
    public double AutoReleaseDbPerSecond { get; set; } = 5;
    /// <summary>Lowest reference (top of the window) auto gain may use, in dBFS.</summary>
    public double AutoMinReferenceDb { get; set; } = -60;
    /// <summary>Bands quieter than this (dBFS) always read as empty, whatever the gain.</summary>
    public double AutoFloorLimitDb { get; set; } = -72;
    /// <summary>Extra height for sudden rises in a band (0 = off).</summary>
    public double TransientBoost { get; set; } = 0.9;
    /// <summary>Time between successive calls to <see cref="Analyze"/> (the caller's hop).</summary>
    public double BlockSeconds { get; set; }

    /// <summary>Current top of the dB window (auto gain), for diagnostics and tests.</summary>
    public double ReferenceDb => _referenceDb;

    /// <summary>Centre frequency of a band, in Hz.</summary>
    public double BandCenterHz(int band)
    {
        var (lo, hi) = _bandBins[band];
        return (lo + hi) / 2.0 * SampleRate / FftSize;
    }

    public bool BandContains(int band, double hz)
    {
        var bin = (int)Math.Round(hz * FftSize / SampleRate);
        return bin >= _bandBins[band].Lo && bin <= _bandBins[band].Hi;
    }

    /// <param name="samples">Exactly <see cref="FftSize"/> mono samples in [-1, 1].</param>
    /// <param name="bands">Receives <see cref="BandCount"/> levels in [0, 1].</param>
    public SpectrumFrame Analyze(ReadOnlySpan<float> samples, Span<float> bands)
    {
        if (samples.Length != FftSize) throw new ArgumentException($"Expected {FftSize} samples.", nameof(samples));
        if (bands.Length < BandCount) throw new ArgumentException("Band buffer too small.", nameof(bands));

        double sumSq = 0;
        for (var i = 0; i < FftSize; i++)
        {
            double s = samples[i];
            sumSq += s * s;
            _re[i] = s * _window[i];
            _im[i] = 0;
        }
        var rms = Math.Sqrt(sumSq / FftSize);
        if (rms < SilenceRms || double.IsNaN(rms))
        {
            bands[..BandCount].Clear();
            return new SpectrumFrame(0, 0);
        }

        Fft.Forward(_re, _im);
        var norm = 2.0 / _windowSum;

        Span<double> dbs = stackalloc double[BandCount];
        var loudest = double.NegativeInfinity;
        for (var b = 0; b < BandCount; b++)
        {
            var (lo, hi) = _bandBins[b];
            double peak = 0;
            for (var k = lo; k <= hi; k++)
            {
                var mag = Math.Sqrt(_re[k] * _re[k] + _im[k] * _im[k]);
                if (mag > peak) peak = mag;
            }
            dbs[b] = 20 * Math.Log10(peak * norm + 1e-12) + _bandWeightDb[b];
            if (dbs[b] > loudest) loudest = dbs[b];
        }

        double floor = FloorDb, ceiling = CeilingDb;
        if (AutoGain)
        {
            // Reference follows the loudest band instantly upwards and drifts down slowly.
            var dt = BlockSeconds > 0 ? BlockSeconds : FftSize / 2.0 / SampleRate;
            if (double.IsNaN(_referenceDb) || loudest > _referenceDb) _referenceDb = loudest;
            else _referenceDb = Math.Max(loudest, _referenceDb - AutoReleaseDbPerSecond * dt);
            // Never amplify near-silence into full bars: the window can't drop below these limits.
            _referenceDb = Math.Max(_referenceDb, AutoMinReferenceDb);
            ceiling = _referenceDb - 1.5;
            floor = Math.Max(ceiling - AutoRangeDb, AutoFloorLimitDb);
        }

        var slowK = 1 - Math.Exp(-(BlockSeconds > 0 ? BlockSeconds : 0.02) / 0.22);
        for (var b = 0; b < BandCount; b++)
        {
            var level = MathX.Clamp01((dbs[b] - floor) / (ceiling - floor));
            if (AutoGain)
            {
                level = Math.Pow(level, 1.35); // more contrast between quiet and loud bands
                if (TransientBoost > 0 && !double.IsNaN(_slowDb[b]))
                {
                    var rise = (dbs[b] - _slowDb[b]) / AutoRangeDb;
                    if (rise > 0) level += TransientBoost * rise;
                }
                _slowDb[b] = double.IsNaN(_slowDb[b]) ? dbs[b] : _slowDb[b] + (dbs[b] - _slowDb[b]) * slowK;
            }
            bands[b] = (float)MathX.Clamp01(level);
        }

        double bassPeak = 0;
        for (var k = _bassBins.Lo; k <= _bassBins.Hi; k++)
        {
            var mag = Math.Sqrt(_re[k] * _re[k] + _im[k] * _im[k]);
            if (mag > bassPeak) bassPeak = mag;
        }
        var bassDb = 20 * Math.Log10(bassPeak * norm + 1e-12);
        var bass = MathX.Clamp01((bassDb + 48) / 40.0);

        return new SpectrumFrame(rms, bass);
    }
}
