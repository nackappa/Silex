using System.Globalization;
using Notchify.Core.Formatting;
using Notchify.Core.Hardware;
using Notchify.Core.Media;
using Notchify.Core.Mascot;
using Notchify.Core.Settings;
using Notchify.Core.Timing;

namespace Notchify.Tests;

public class CountdownTests
{
    private readonly ManualClock _clock = new();

    [Fact]
    public void Counts_down_and_finishes_exactly_once()
    {
        var timer = new CountdownTimer(_clock, TimeSpan.FromSeconds(10));
        var finished = 0;
        timer.Finished += (_, _) => finished++;
        timer.Start();
        _clock.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(TimeSpan.FromSeconds(6), timer.Remaining);
        Assert.False(timer.Tick());

        _clock.Advance(TimeSpan.FromSeconds(7));
        Assert.True(timer.Tick());
        Assert.False(timer.Tick());
        Assert.Equal(1, finished);
        Assert.Equal(CountdownState.Finished, timer.State);
        Assert.Equal(TimeSpan.Zero, timer.Remaining);
    }

    [Fact]
    public void Pause_freezes_remaining_time_and_resume_continues()
    {
        var timer = new CountdownTimer(_clock, TimeSpan.FromMinutes(1));
        timer.Start();
        _clock.Advance(TimeSpan.FromSeconds(20));
        timer.Pause();
        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(TimeSpan.FromSeconds(40), timer.Remaining);
        timer.Start();
        _clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(TimeSpan.FromSeconds(30), timer.Remaining);
    }

    [Fact]
    public void Reset_restores_full_duration()
    {
        var timer = new CountdownTimer(_clock, TimeSpan.FromSeconds(30));
        timer.Start();
        _clock.Advance(TimeSpan.FromSeconds(12));
        timer.Reset();
        Assert.Equal(CountdownState.Idle, timer.State);
        Assert.Equal(TimeSpan.FromSeconds(30), timer.Remaining);
        Assert.Equal(0, timer.Progress, 6);
    }

    [Fact]
    public void Duration_cannot_change_while_running()
    {
        var timer = new CountdownTimer(_clock, TimeSpan.FromSeconds(30));
        timer.Start();
        Assert.False(timer.SetDuration(TimeSpan.FromSeconds(5)));
        timer.Reset();
        Assert.True(timer.SetDuration(TimeSpan.FromSeconds(5)));
        Assert.Equal(TimeSpan.FromSeconds(5), timer.Remaining);
    }

    [Fact]
    public void Zero_duration_does_not_start()
    {
        var timer = new CountdownTimer(_clock, TimeSpan.Zero);
        timer.Start();
        Assert.Equal(CountdownState.Idle, timer.State);
    }

    [Fact]
    public void Restart_after_finish_uses_full_duration()
    {
        var timer = new CountdownTimer(_clock, TimeSpan.FromSeconds(3));
        timer.Start();
        _clock.Advance(TimeSpan.FromSeconds(5));
        timer.Tick();
        timer.Start();
        Assert.Equal(TimeSpan.FromSeconds(3), timer.Remaining);
    }
}

public class StopwatchTests
{
    [Fact]
    public void Start_pause_resume_reset()
    {
        var clock = new ManualClock();
        var sw = new StopwatchTimer(clock);
        sw.Start();
        clock.Advance(TimeSpan.FromSeconds(3));
        sw.Pause();
        clock.Advance(TimeSpan.FromSeconds(100));
        Assert.Equal(TimeSpan.FromSeconds(3), sw.Elapsed);
        sw.Start();
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(TimeSpan.FromSeconds(5), sw.Elapsed);
        Assert.Equal(StopwatchState.Running, sw.State);
        sw.Reset();
        Assert.Equal(TimeSpan.Zero, sw.Elapsed);
        Assert.Equal(StopwatchState.Idle, sw.State);
    }
}

public class MediaTimelineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Playing_position_advances_since_last_update()
    {
        var pos = MediaTimeline.EstimatePosition(TimeSpan.FromSeconds(30), TimeSpan.Zero, TimeSpan.FromMinutes(3), T0, T0.AddSeconds(5), isPlaying: true);
        Assert.Equal(TimeSpan.FromSeconds(35), pos);
    }

    [Fact]
    public void Paused_position_does_not_advance()
    {
        var pos = MediaTimeline.EstimatePosition(TimeSpan.FromSeconds(30), TimeSpan.Zero, TimeSpan.FromMinutes(3), T0, T0.AddSeconds(5), isPlaying: false);
        Assert.Equal(TimeSpan.FromSeconds(30), pos);
    }

    [Fact]
    public void Position_is_clamped_to_end()
    {
        var pos = MediaTimeline.EstimatePosition(TimeSpan.FromSeconds(170), TimeSpan.Zero, TimeSpan.FromSeconds(180), T0, T0.AddMinutes(1), isPlaying: true);
        Assert.Equal(TimeSpan.FromSeconds(180), pos);
    }

    [Fact]
    public void Missing_timeline_is_reported_as_unknown_not_invented()
    {
        Assert.Null(MediaTimeline.EstimatePosition(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, T0, T0, true));
        Assert.Null(MediaTimeline.Duration(TimeSpan.Zero, TimeSpan.Zero));
    }

    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("Chrome", "Google Chrome")]
    [InlineData("MSEdge", "Microsoft Edge")]
    [InlineData("308046B0AF4A39CB", "308046B0AF4A39CB")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Media Player")]
    [InlineData("", "")]
    public void Friendly_app_names(string id, string expected)
    {
        Assert.Equal(expected, MediaAppNames.Friendly(id));
    }
}

public class GpuAggregationTests
{
    [Fact]
    public void Sums_processes_per_engine_and_takes_busiest_engine()
    {
        var samples = new[]
        {
            ("pid_100_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 20.0),
            ("pid_200_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 15.0),
            ("pid_100_luid_0x0_0xA_phys_0_eng_3_engtype_VideoDecode", 30.0),
            ("pid_300_luid_0x0_0xA_phys_0_eng_1_engtype_Copy", 5.0),
        };
        Assert.Equal(35.0, GpuEngineAggregator.Compute(samples));
    }

    [Fact]
    public void Clamps_to_100_and_handles_empty()
    {
        Assert.Equal(100.0, GpuEngineAggregator.Compute(new[] { ("pid_1_luid_x_eng_0", 80.0), ("pid_2_luid_x_eng_0", 70.0) }));
        Assert.Null(GpuEngineAggregator.Compute(Array.Empty<(string, double)>()));
    }
}

public class FormatTests
{
    public FormatTests()
    {
        Format.Culture = CultureInfo.GetCultureInfo("pt-BR");
    }

    [Fact]
    public void Durations()
    {
        Assert.Equal("3:07", Format.Duration(TimeSpan.FromSeconds(187)));
        Assert.Equal("1:02:03", Format.Duration(new TimeSpan(1, 2, 3)));
        Assert.Equal("05:00", Format.Countdown(TimeSpan.FromMinutes(5)));
        Assert.Equal("00:01", Format.Countdown(TimeSpan.FromMilliseconds(200)), ignoreCase: false);
        Assert.Equal("00:00", Format.Countdown(TimeSpan.Zero));
        Assert.Equal("01:05,50", Format.Stopwatch(TimeSpan.FromMilliseconds(65_500)));
    }

    [Fact]
    public void Sizes_and_speeds()
    {
        Assert.Equal("512 B", Format.Bytes(512));
        Assert.Equal("1,5 KB", Format.Bytes(1536));
        Assert.Equal("16,0 GB", Format.Bytes(16L * 1024 * 1024 * 1024));
        Assert.Equal("2,0 MB/s", Format.Speed(2 * 1024 * 1024));
        Assert.Equal("—", Format.Temperature(null));
        Assert.Equal("63°", Format.Temperature(62.6));
    }

    [Fact]
    public void Relative_times()
    {
        var now = new DateTimeOffset(2026, 12, 8, 15, 0, 0, TimeSpan.Zero);
        Assert.Equal("agora", Format.RelativeTime(now.AddSeconds(-20), now));
        Assert.Equal("há 12 min", Format.RelativeTime(now.AddMinutes(-12), now));
    }
}

public class SettingsTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Defaults_round_trip_and_values_are_clamped()
    {
        var path = _dir.File("settings.json");
        var store = new SettingsStore(path);
        store.Current.AnimationSpeed = 99;
        store.Current.ExpandMode = ExpandMode.Click;
        store.Current.BlinkFrequency = BlinkFrequency.High;
        store.Current.ExpressionSleepy = false;
        store.Save();

        var reloaded = new SettingsStore(path);
        Assert.Equal(2.0, reloaded.Current.AnimationSpeed);
        Assert.Equal(ExpandMode.Click, reloaded.Current.ExpandMode);
        Assert.Equal(BlinkFrequency.High, reloaded.Current.BlinkFrequency);
        Assert.False(reloaded.Current.ExpressionSleepy);
        Assert.Contains("\"Click\"", File.ReadAllText(path));
    }

    [Fact]
    public void Settings_map_onto_mascot_preferences()
    {
        var s = new AppSettings { EyesFollowCursor = false, ExpressionHappy = false, BlinkFrequency = BlinkFrequency.Low };
        var m = new MascotSettings();
        s.ApplyTo(m);
        Assert.False(m.FollowCursor);
        Assert.False(m.IsEnabled(Expression.Happy));
        Assert.True(m.IsEnabled(Expression.Curious));
        Assert.Equal(BlinkFrequency.Low, m.BlinkFrequency);
    }

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var store = new SettingsStore(_dir.File("nope.json"));
        Assert.True(store.Current.EyesFollowCursor);
        Assert.Equal(ExpandMode.Hover, store.Current.ExpandMode);
    }
}
