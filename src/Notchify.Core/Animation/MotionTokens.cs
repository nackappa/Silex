namespace Notchify.Core.Animation;

/// <summary>A spring described the way designers tune it: natural frequency and damping.</summary>
public readonly record struct SpringSpec(double FrequencyHz, double DampingRatio)
{
    public SpringSpec Faster(double factor) => this with { FrequencyHz = FrequencyHz * Math.Max(0.1, factor) };
}

/// <summary>
/// Single source of truth for Notchify's motion: springs, durations and easing curves.
/// Every animated part of the app (capsule, mascot, panels, buttons, numbers) reads its
/// timing from here so the whole UI moves with one consistent personality.
/// </summary>
public static class MotionTokens
{
    // Springs (physics-based, frame-rate independent).
    public static readonly SpringSpec CapsuleExpand = new(3.1, 0.74);    // elastic, a hint of overshoot
    public static readonly SpringSpec CapsuleCollapse = new(4.1, 0.92);  // quicker, almost no bounce
    public static readonly SpringSpec EyeShape = new(2.7, 0.80);         // soft, organic morphs
    public static readonly SpringSpec EyeShapeSleepy = new(0.85, 1.0);   // slow, heavy eyelids
    public static readonly SpringSpec EyeGaze = new(3.4, 0.86);          // drifting towards the cursor

    // Durations (seconds) for the declarative WPF animations.
    public const double Instant = 0.08;
    public const double Fast = 0.14;
    public const double Normal = 0.24;
    public const double Slow = 0.38;
    public const double Number = 0.55;     // numeric tweens in the system monitor
    public const double Chart = 0.6;       // sparkline scrolling

    // Interaction.
    public const double PressScale = 0.94;
    public const double EnterOffset = 8;   // DIPs a panel travels while fading in
}

/// <summary>Easing curves (input and output 0..1). Pure functions, used by code-driven animation.</summary>
public static class Easing
{
    public static double Linear(double t) => MathX.Clamp01(t);

    public static double OutCubic(double t) => MathX.EaseOutCubic(t);

    public static double InOutCubic(double t)
    {
        t = MathX.Clamp01(t);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    public static double OutQuint(double t)
    {
        t = MathX.Clamp01(t);
        return 1 - Math.Pow(1 - t, 5);
    }

    /// <summary>Ease-out with a small overshoot (amplitude ~ 0.1 for s = 1.2).</summary>
    public static double OutBack(double t, double s = 1.2)
    {
        t = MathX.Clamp01(t);
        var u = t - 1;
        return 1 + (s + 1) * u * u * u + s * u * u;
    }

    public static double InOutSine(double t) => MathX.EaseInOutSine(t);
}
