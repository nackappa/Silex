namespace Notchify.Core.Audio;

/// <summary>Small helpers for the volume control (pure, testable).</summary>
public static class VolumeMath
{
    /// <summary>Volume change per mouse-wheel notch (2 %, like the Windows flyout).</summary>
    public const double WheelStep = 0.02;

    /// <summary>New level after <paramref name="notches"/> wheel notches (positive = up), snapped to the step grid.</summary>
    public static double AfterWheel(double level, int notches)
    {
        var steps = Math.Round(level / WheelStep) + notches;
        return Math.Clamp(steps * WheelStep, 0, 1);
    }

    /// <summary>Segoe Fluent speaker glyph for a level (muted / 0, low, medium, high).</summary>
    public static string Glyph(double level, bool muted) =>
        muted || level <= 0.001 ? ""
        : level < 0.34 ? ""
        : level < 0.67 ? ""
        : "";

    public static int Percent(double level) => (int)Math.Round(Math.Clamp(level, 0, 1) * 100);
}
