namespace Notchify.Core;

/// <summary>Small immutable 2D vector used across the animation code.</summary>
public readonly record struct Vec(double X, double Y)
{
    public static readonly Vec Zero = new(0, 0);

    public double Length => Math.Sqrt(X * X + Y * Y);

    public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec operator *(Vec a, double k) => new(a.X * k, a.Y * k);

    public Vec ClampLength(double max)
    {
        var len = Length;
        return len > max && len > 0 ? this * (max / len) : this;
    }
}

public static class MathX
{
    public static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    public static double Lerp(double a, double b, double t) => a + (b - a) * t;

    public static double InverseLerp(double a, double b, double v) =>
        Math.Abs(b - a) < 1e-12 ? 0 : Clamp01((v - a) / (b - a));

    public static double SmoothStep(double edge0, double edge1, double x)
    {
        var t = InverseLerp(edge0, edge1, x);
        return t * t * (3 - 2 * t);
    }

    public static double EaseOutCubic(double t)
    {
        t = Clamp01(t);
        var u = 1 - t;
        return 1 - u * u * u;
    }

    public static double EaseInOutSine(double t) => -(Math.Cos(Math.PI * Clamp01(t)) - 1) / 2;
}
