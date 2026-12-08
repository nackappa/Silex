namespace Notchify.Core.Timing;

public enum StopwatchState
{
    Idle,
    Running,
    Paused,
}

/// <summary>Start / pause / resume / reset stopwatch on a monotonic clock.</summary>
public sealed class StopwatchTimer
{
    private readonly IClock _clock;
    private TimeSpan _accumulated;
    private TimeSpan _startedAt;

    public StopwatchTimer(IClock clock)
    {
        _clock = clock;
    }

    public event EventHandler? StateChanged;

    public StopwatchState State { get; private set; } = StopwatchState.Idle;

    public TimeSpan Elapsed => State == StopwatchState.Running
        ? _accumulated + (_clock.Monotonic - _startedAt)
        : _accumulated;

    /// <summary>Starts from zero, or resumes when paused.</summary>
    public void Start()
    {
        if (State == StopwatchState.Running) return;
        _startedAt = _clock.Monotonic;
        SetState(StopwatchState.Running);
    }

    public void Pause()
    {
        if (State != StopwatchState.Running) return;
        _accumulated += _clock.Monotonic - _startedAt;
        SetState(StopwatchState.Paused);
    }

    public void Reset()
    {
        _accumulated = TimeSpan.Zero;
        SetState(StopwatchState.Idle);
    }

    private void SetState(StopwatchState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
