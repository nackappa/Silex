using System.Windows.Threading;
using Notchify.App.Mvvm;
using Notchify.Core.Formatting;
using Notchify.Core.Settings;
using Notchify.Core.Timing;

namespace Notchify.App.ViewModels;

/// <summary>
/// Countdown timer + stopwatch. Owns the ticking, so both keep running while the panel
/// is collapsed; display properties update only when the panel is visible.
/// </summary>
public sealed class TimerViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly DispatcherTimer _ticker;
    private int _minutes;
    private int _seconds;
    private string _timerText = "05:00";
    private string _stopwatchText = "00:00,00";
    private double _timerProgress;
    private bool _isVisible;

    public TimerViewModel(IClock clock, AppSettings settings, Action saveSettings)
    {
        _settings = settings;
        _saveSettings = saveSettings;
        Countdown = new CountdownTimer(clock, TimeSpan.FromMinutes(settings.TimerLastMinutes) + TimeSpan.FromSeconds(settings.TimerLastSeconds));
        if (Countdown.Duration <= TimeSpan.Zero) Countdown.SetDuration(TimeSpan.FromMinutes(5));
        Stopwatch = new StopwatchTimer(clock);
        _minutes = (int)Countdown.Duration.TotalMinutes;
        _seconds = Countdown.Duration.Seconds;

        _ticker = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(200) };
        _ticker.Tick += (_, _) => Tick();

        Countdown.StateChanged += (_, _) => OnStateChanged();
        Countdown.Finished += (_, _) => Finished?.Invoke(this, EventArgs.Empty);
        Stopwatch.StateChanged += (_, _) => OnStateChanged();

        TimerStartPauseCommand = new RelayCommand(TimerStartPause, () => Countdown.State != CountdownState.Idle || Countdown.Duration > TimeSpan.Zero);
        TimerResetCommand = new RelayCommand(() => Countdown.Reset());
        PresetCommand = new RelayCommand(p =>
        {
            if (p is string s && int.TryParse(s, out var m)) ApplyDuration(m, 0, start: true);
        });
        AdjustCommand = new RelayCommand(p =>
        {
            if (p is not string s || !int.TryParse(s, out var deltaSeconds) || !IsEditable) return;
            var total = Math.Clamp(Minutes * 60 + Seconds + deltaSeconds, 0, 999 * 60 + 59);
            ApplyDuration(total / 60, total % 60, start: false);
        });
        StopwatchStartPauseCommand = new RelayCommand(() =>
        {
            if (Stopwatch.State == StopwatchState.Running) Stopwatch.Pause(); else Stopwatch.Start();
        });
        StopwatchResetCommand = new RelayCommand(() => Stopwatch.Reset());
        UpdateDisplay();
    }

    public CountdownTimer Countdown { get; }
    public StopwatchTimer Stopwatch { get; }

    public event EventHandler? Finished;

    public RelayCommand TimerStartPauseCommand { get; }
    public RelayCommand TimerResetCommand { get; }
    public RelayCommand PresetCommand { get; }
    public RelayCommand AdjustCommand { get; }
    public RelayCommand StopwatchStartPauseCommand { get; }
    public RelayCommand StopwatchResetCommand { get; }

    public bool IsEditable => Countdown.State is CountdownState.Idle or CountdownState.Finished;
    public bool IsCounting => !IsEditable;
    public bool IsTimerRunning => Countdown.State == CountdownState.Running;
    public bool IsTimerFinished => Countdown.State == CountdownState.Finished;
    public string TimerStartPauseText => Countdown.State switch
    {
        CountdownState.Running => "Pausar",
        CountdownState.Paused => "Continuar",
        _ => "Iniciar",
    };
    public string TimerStartPauseGlyph => Countdown.State == CountdownState.Running ? "" : "";

    public string StopwatchStartPauseText => Stopwatch.State switch
    {
        StopwatchState.Running => "Pausar",
        StopwatchState.Paused => "Continuar",
        _ => "Iniciar",
    };
    public string StopwatchStartPauseGlyph => Stopwatch.State == StopwatchState.Running ? "" : "";
    public bool IsStopwatchRunning => Stopwatch.State == StopwatchState.Running;

    /// <summary>True while either clock runs (used to show a hint in the header).</summary>
    public bool AnyRunning => Countdown.State == CountdownState.Running || Stopwatch.State == StopwatchState.Running;

    public int Minutes
    {
        get => _minutes;
        set => ApplyDuration(value, _seconds, start: false);
    }

    public int Seconds
    {
        get => _seconds;
        set => ApplyDuration(_minutes, value, start: false);
    }

    public string TimerText { get => _timerText; private set => Set(ref _timerText, value); }
    public string StopwatchText { get => _stopwatchText; private set => Set(ref _stopwatchText, value); }
    public double TimerProgress { get => _timerProgress; private set => Set(ref _timerProgress, value); }

    /// <summary>The panel shows the timer page; enables smooth display updates.</summary>
    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (!Set(ref _isVisible, value)) return;
            UpdateTicker();
            UpdateDisplay();
        }
    }

    public string RemainingShort => Format.Countdown(Countdown.Remaining);

    private void ApplyDuration(int minutes, int seconds, bool start)
    {
        if (!IsEditable) return;
        minutes = Math.Clamp(minutes, 0, 999);
        seconds = Math.Clamp(seconds, 0, 59);
        _minutes = minutes;
        _seconds = seconds;
        Countdown.SetDuration(TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(seconds));
        _settings.TimerLastMinutes = minutes;
        _settings.TimerLastSeconds = seconds;
        _saveSettings();
        Raise(nameof(Minutes));
        Raise(nameof(Seconds));
        TimerStartPauseCommand.RaiseCanExecuteChanged();
        if (start && Countdown.Duration > TimeSpan.Zero) Countdown.Start();
        UpdateDisplay();
    }

    private void TimerStartPause()
    {
        switch (Countdown.State)
        {
            case CountdownState.Running: Countdown.Pause(); break;
            default: Countdown.Start(); break;
        }
    }

    private void Tick()
    {
        Countdown.Tick();
        if (_isVisible) UpdateDisplay();
    }

    private void OnStateChanged()
    {
        UpdateTicker();
        foreach (var name in new[]
                 {
                     nameof(IsEditable), nameof(IsCounting), nameof(IsTimerRunning), nameof(IsTimerFinished),
                     nameof(TimerStartPauseText), nameof(TimerStartPauseGlyph), nameof(StopwatchStartPauseText),
                     nameof(StopwatchStartPauseGlyph), nameof(IsStopwatchRunning), nameof(AnyRunning),
                 })
        {
            Raise(name);
        }
        TimerStartPauseCommand.RaiseCanExecuteChanged();
        UpdateDisplay();
    }

    private void UpdateTicker()
    {
        var needed = Countdown.State == CountdownState.Running || (Stopwatch.State == StopwatchState.Running && _isVisible);
        // Stopwatch hundredths need a faster refresh while visible.
        _ticker.Interval = Stopwatch.State == StopwatchState.Running && _isVisible ? TimeSpan.FromMilliseconds(33) : TimeSpan.FromMilliseconds(200);
        if (needed && !_ticker.IsEnabled) _ticker.Start();
        else if (!needed && _ticker.IsEnabled) _ticker.Stop();
    }

    private void UpdateDisplay()
    {
        TimerText = Format.Countdown(Countdown.Remaining);
        TimerProgress = Countdown.State == CountdownState.Idle ? 0 : Countdown.Progress;
        StopwatchText = Format.Stopwatch(Stopwatch.Elapsed);
    }
}
