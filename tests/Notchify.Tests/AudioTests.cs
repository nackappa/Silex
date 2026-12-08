using Notchify.Core.Audio;

namespace Notchify.Tests;

public class AudioTests
{
    private const int SampleRate = 48000;

    private static float[] Sine(double hz, double amplitude, int n = 2048)
    {
        var s = new float[n];
        for (var i = 0; i < n; i++) s[i] = (float)(amplitude * Math.Sin(2 * Math.PI * hz * i / SampleRate));
        return s;
    }

    [Fact]
    public void Fft_finds_the_frequency_of_a_pure_tone()
    {
        const int n = 1024;
        var re = new double[n];
        var im = new double[n];
        for (var i = 0; i < n; i++) re[i] = Math.Cos(2 * Math.PI * 64 * i / n);
        Fft.Forward(re, im);
        var peak = Enumerable.Range(1, n / 2 - 1).MaxBy(k => re[k] * re[k] + im[k] * im[k]);
        Assert.Equal(64, peak);
        Assert.Equal(n / 2.0, Math.Sqrt(re[64] * re[64] + im[64] * im[64]), 6);
    }

    [Fact]
    public void Fft_rejects_non_power_of_two()
    {
        Assert.Throws<ArgumentException>(() => Fft.Forward(new double[100], new double[100]));
    }

    [Fact]
    public void Silence_produces_flat_bars()
    {
        var analyzer = new SpectrumAnalyzer(SampleRate, 18);
        var bands = new float[18];
        var frame = analyzer.Analyze(new float[2048], bands);
        Assert.All(bands, b => Assert.Equal(0f, b));
        Assert.Equal(0, frame.Rms);
        Assert.Equal(0, frame.Bass);
    }

    [Theory]
    [InlineData(80)]
    [InlineData(440)]
    [InlineData(1000)]
    [InlineData(5000)]
    public void Tone_lights_up_the_matching_band(double hz)
    {
        var analyzer = new SpectrumAnalyzer(SampleRate, 18);
        var bands = new float[18];
        analyzer.Analyze(Sine(hz, 0.4), bands);
        var loudest = Array.IndexOf(bands, bands.Max());
        Assert.True(analyzer.BandContains(loudest, hz) || Math.Abs(analyzer.BandCenterHz(loudest) - hz) / hz < 0.35,
            $"{hz} Hz peaked in band {loudest} (~{analyzer.BandCenterHz(loudest):0} Hz)");
        Assert.True(bands[loudest] > 0.5f);
    }

    [Fact]
    public void Louder_signal_gives_taller_bars_with_fixed_scale()
    {
        var analyzer = new SpectrumAnalyzer(SampleRate, 18) { AutoGain = false };
        var quiet = new float[18];
        var loud = new float[18];
        analyzer.Analyze(Sine(440, 0.01), quiet);
        analyzer.Analyze(Sine(440, 0.5), loud);
        Assert.True(loud.Max() > quiet.Max());
    }

    [Fact]
    public void Auto_gain_keeps_quiet_music_lively()
    {
        var quietTone = Sine(440, 0.003); // about -50 dBFS: low system volume
        var bands = new float[18];
        var auto = new SpectrumAnalyzer(SampleRate, 18);
        for (var i = 0; i < 20; i++) auto.Analyze(quietTone, bands);
        Assert.True(bands.Max() > 0.8f, $"auto gain max {bands.Max():F2}");

        var fixedScale = new SpectrumAnalyzer(SampleRate, 18) { AutoGain = false };
        fixedScale.Analyze(quietTone, bands);
        Assert.True(bands.Max() < 0.4f, $"fixed scale max {bands.Max():F2}");
    }

    [Fact]
    public void Auto_gain_does_not_turn_near_silence_into_full_bars()
    {
        var analyzer = new SpectrumAnalyzer(SampleRate, 18);
        var bands = new float[18];
        for (var i = 0; i < 40; i++) analyzer.Analyze(Sine(440, 0.0003), bands); // ~ -70 dBFS hiss
        Assert.True(bands.Max() < 0.5f, $"max {bands.Max():F2}");
    }

    [Fact]
    public void Sudden_beats_kick_higher_than_sustained_sound()
    {
        var analyzer = new SpectrumAnalyzer(SampleRate, 18) { BlockSeconds = 1024.0 / SampleRate };
        var bands = new float[18];
        var steady = Sine(440, 0.3);
        for (var i = 0; i < 60; i++) analyzer.Analyze(steady, bands);

        var withBeat = Mix(steady, Sine(80, 0.05));
        var bassBand = Enumerable.Range(0, 18).First(b => analyzer.BandContains(b, 80));
        analyzer.Analyze(withBeat, bands);
        var onset = bands[bassBand];
        for (var i = 0; i < 60; i++) analyzer.Analyze(withBeat, bands);
        var sustained = bands[bassBand];
        Assert.True(onset > sustained + 0.15f, $"onset {onset:F2} vs sustained {sustained:F2}");
    }

    private static float[] Mix(float[] a, float[] b)
    {
        var r = new float[a.Length];
        for (var i = 0; i < r.Length; i++) r[i] = a[i] + b[i];
        return r;
    }

    [Fact]
    public void Bass_energy_reacts_to_low_frequencies_only()
    {
        var analyzer = new SpectrumAnalyzer(SampleRate, 18);
        var bands = new float[18];
        var bass = analyzer.Analyze(Sine(60, 0.5), bands).Bass;
        var treble = analyzer.Analyze(Sine(6000, 0.5), bands).Bass;
        Assert.True(bass > 0.7);
        Assert.True(treble < 0.2);
    }

    [Fact]
    public void Smoother_rises_fast_and_falls_slowly_then_rests()
    {
        var smoother = new LevelSmoother(1);
        smoother.Update(new[] { 1f }, 1 / 30.0);
        var afterAttack = smoother.Values[0];
        Assert.True(afterAttack > 0.5f);
        smoother.Update(new[] { 0f }, 1 / 30.0);
        Assert.True(smoother.Values[0] > 0.5f * afterAttack, "release should be slower than attack");
        for (var i = 0; i < 200; i++) smoother.Update(new[] { 0f }, 1 / 30.0);
        Assert.Equal(0f, smoother.Values[0]);
        Assert.False(smoother.Update(new[] { 0f }, 1 / 30.0));
    }
}
