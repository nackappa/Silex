namespace Notchify.Core.Animation;

/// <summary>
/// Critically damped smoothing (no overshoot). Good for eyelids, gaze and opacity:
/// it eases in and out naturally and never oscillates.
/// </summary>
public sealed class SmoothValue
{
    public double Value;
    public double Velocity;
    public double Target;

    public SmoothValue(double initial = 0)
    {
        Value = Target = initial;
    }

    public void Snap(double value)
    {
        Value = Target = value;
        Velocity = 0;
    }

    public bool IsSettled(double epsilon = 1e-3) =>
        Math.Abs(Value - Target) < epsilon && Math.Abs(Velocity) < epsilon * 10;

    /// <summary>Advances the value. Returns true while still moving.</summary>
    public bool Update(double dt, double smoothTime, double epsilon = 1e-3)
    {
        if (dt <= 0) return !IsSettled(epsilon);

        smoothTime = Math.Max(1e-4, smoothTime);
        var omega = 2.0 / smoothTime;
        var x = omega * dt;
        var exp = 1.0 / (1.0 + x + 0.48 * x * x + 0.235 * x * x * x);
        var change = Value - Target;
        var temp = (Velocity + omega * change) * dt;
        Velocity = (Velocity - omega * temp) * exp;
        Value = Target + (change + temp) * exp;

        if (IsSettled(epsilon))
        {
            Value = Target;
            Velocity = 0;
            return false;
        }
        return true;
    }
}

/// <summary>
/// Physical (mass-spring-damper) spring that may overshoot slightly. Used for the capsule
/// size so expansion feels elastic, similar to Apple's spring animations.
/// </summary>
public sealed class SpringValue
{
    private const double MaxStep = 1.0 / 240.0;

    public double Value;
    public double Velocity;
    public double Target;

    public SpringValue(double initial = 0)
    {
        Value = Target = initial;
    }

    public void Snap(double value)
    {
        Value = Target = value;
        Velocity = 0;
    }

    public bool IsSettled(double epsilon) =>
        Math.Abs(Value - Target) < epsilon && Math.Abs(Velocity) < epsilon * 4;

    public bool Update(double dt, SpringSpec spec, double epsilon = 0.05) =>
        Update(dt, spec.FrequencyHz, spec.DampingRatio, epsilon);

    /// <param name="frequencyHz">Natural frequency; higher is snappier.</param>
    /// <param name="dampingRatio">1 = critically damped, &lt;1 overshoots.</param>
    /// <returns>True while still moving.</returns>
    public bool Update(double dt, double frequencyHz, double dampingRatio, double epsilon = 0.05)
    {
        if (dt <= 0) return !IsSettled(epsilon);

        var omega = 2 * Math.PI * Math.Max(0.01, frequencyHz);
        var k = omega * omega;
        var c = 2 * dampingRatio * omega;
        var steps = (int)Math.Ceiling(dt / MaxStep);
        var h = dt / steps;

        for (var i = 0; i < steps; i++)
        {
            var accel = -k * (Value - Target) - c * Velocity;
            Velocity += accel * h;
            Value += Velocity * h;
        }

        if (IsSettled(epsilon))
        {
            Value = Target;
            Velocity = 0;
            return false;
        }
        return true;
    }
}
