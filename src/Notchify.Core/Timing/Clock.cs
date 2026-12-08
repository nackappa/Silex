using System.Diagnostics;

namespace Notchify.Core.Timing;

/// <summary>Abstraction over time so timers and notes can be tested deterministically.</summary>
public interface IClock
{
    /// <summary>Wall-clock time (for display and timestamps).</summary>
    DateTimeOffset Now { get; }

    /// <summary>Monotonic time that never jumps (for measuring durations).</summary>
    TimeSpan Monotonic { get; }
}

public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();

    public DateTimeOffset Now => DateTimeOffset.Now;
    public TimeSpan Monotonic => Stopwatch.GetElapsedTime(0);
}

/// <summary>Manually driven clock for tests.</summary>
public sealed class ManualClock : IClock
{
    public ManualClock(DateTimeOffset? start = null)
    {
        Now = start ?? new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    }

    public DateTimeOffset Now { get; private set; }
    public TimeSpan Monotonic { get; private set; }

    public void Advance(TimeSpan by)
    {
        Now += by;
        Monotonic += by;
    }
}
