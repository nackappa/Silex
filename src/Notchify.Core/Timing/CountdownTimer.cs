namespace Notchify.Core.Timing;

public enum CountdownState
{
    Idle,
    Running,
    Paused,
    Finished,
}

/// <summary>
/// Countdown based on a monotonic clock, so it stays exact regardless of how often
/// <see cref="Tick"/> is called and keeps running while the UI is collapsed.
/// </summary>
public sealed class CountdownTimer
{
    private readonly IClock _clock;
    private TimeSpan _remainingAtResume;
    private TimeSpan _resumedAt;

    public CountdownTimer(IClock clock, TimeSpan? duration = null)
    {
        _clock = clock;
        Duration = duration ?? TimeSpan.FromMinutes(5);
        _remainingAtResume = Duration;
    }

    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1);

    public event EventHandler? Finished;
    public event EventHandler? StateChanged;

    public TimeSpan Duration { get; private set; }
    public CountdownState State { get; private set; } = CountdownState.Idle;

    public TimeSpan Remaining
    {
        get
        {
            var remaining = State switch
            {
                CountdownState.Running => _remainingAtResume - (_clock.Monotonic - _resumedAt),
                CountdownState.Finished => TimeSpan.Zero,
                _ => _remainingAtResume,
            };
            return remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
        }
    }

    /// <summary>Fraction of the duration already elapsed, 0..1.</summary>
    public double Progress => Duration <= TimeSpan.Zero ? 0 : 1 - Remaining.TotalMilliseconds / Duration.TotalMilliseconds;

    /// <summary>Sets a new duration. Allowed only when not running; resets the timer.</summary>
    public bool SetDuration(TimeSpan duration)
    {
        if (State is CountdownState.Running or CountdownState.Paused) return false;
        if (duration < TimeSpan.Zero) duration = TimeSpan.Zero;
        if (duration > MaxDuration) duration = MaxDuration;
        Duration = duration;
        _remainingAtResume = duration;
        SetState(CountdownState.Idle);
        return true;
    }

    public void Start()
    {
        switch (State)
        {
            case CountdownState.Running:
                return;
            case CountdownState.Finished:
            case CountdownState.Idle:
                if (Duration <= TimeSpan.Zero) return;
                _remainingAtResume = Duration;
                break;
        }
        _resumedAt = _clock.Monotonic;
        SetState(CountdownState.Running);
    }

    public void Pause()
    {
        if (State != CountdownState.Running) return;
        _remainingAtResume = Remaining;
        SetState(CountdownState.Paused);
    }

    public void Reset()
    {
        _remainingAtResume = Duration;
        SetState(CountdownState.Idle);
    }

    /// <summary>Checks for completion. Returns true exactly once, when the timer finishes.</summary>
    public bool Tick()
    {
        if (State != CountdownState.Running || Remaining > TimeSpan.Zero) return false;
        _remainingAtResume = TimeSpan.Zero;
        SetState(CountdownState.Finished);
        Finished?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void SetState(CountdownState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
