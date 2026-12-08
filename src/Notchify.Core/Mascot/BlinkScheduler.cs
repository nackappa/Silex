namespace Notchify.Core.Mascot;

/// <summary>
/// Schedules natural-looking blinks: randomised intervals, occasional double blinks,
/// and an asymmetric curve (fast close, slower open).
/// </summary>
public sealed class BlinkScheduler
{
    public const double CloseTime = 0.07;
    public const double HoldTime = 0.04;
    public const double OpenTime = 0.14;
    public const double TotalTime = CloseTime + HoldTime + OpenTime;

    private readonly Random _random;
    private double _nextBlinkAt = double.NaN;
    private double _blinkStart = double.NaN;
    private bool _pendingDouble;

    public BlinkScheduler(Random random)
    {
        _random = random;
    }

    public bool IsBlinking { get; private set; }
    public int BlinkCount { get; private set; }

    public static double MeanInterval(BlinkFrequency frequency) => frequency switch
    {
        BlinkFrequency.Low => 7.0,
        BlinkFrequency.High => 2.4,
        _ => 4.2,
    };

    public void TriggerNow(double time)
    {
        _blinkStart = time;
        IsBlinking = true;
        BlinkCount++;
    }

    /// <summary>Returns how closed the eyes are because of blinking (0 open .. 1 closed).</summary>
    public double Update(double time, BlinkFrequency frequency, bool allowed)
    {
        if (frequency == BlinkFrequency.Off || !allowed)
        {
            // Keep a pending schedule so blinking resumes naturally later.
            IsBlinking = false;
            _blinkStart = double.NaN;
            _nextBlinkAt = double.NaN;
            return 0;
        }

        if (double.IsNaN(_nextBlinkAt))
            _nextBlinkAt = time + NextInterval(frequency);

        if (!IsBlinking && time >= _nextBlinkAt)
        {
            TriggerNow(time);
            _pendingDouble = _random.NextDouble() < 0.14;
        }

        if (!IsBlinking) return 0;

        var t = time - _blinkStart;
        double closure;
        if (t < CloseTime) closure = MathX.EaseInOutSine(t / CloseTime);
        else if (t < CloseTime + HoldTime) closure = 1;
        else if (t < TotalTime) closure = 1 - MathX.EaseOutCubic((t - CloseTime - HoldTime) / OpenTime);
        else
        {
            IsBlinking = false;
            closure = 0;
            if (_pendingDouble)
            {
                _pendingDouble = false;
                _nextBlinkAt = time + 0.09;
            }
            else
            {
                _nextBlinkAt = time + NextInterval(frequency);
            }
        }
        return closure;
    }

    private double NextInterval(BlinkFrequency frequency)
    {
        var mean = MeanInterval(frequency);
        return mean * (0.45 + _random.NextDouble() * 1.1);
    }
}
