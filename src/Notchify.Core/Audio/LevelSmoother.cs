namespace Notchify.Core.Audio;

/// <summary>
/// Visual smoothing for visualiser bars: quick attack, slower gravity-like release,
/// so bars feel physical instead of jittery.
/// </summary>
public sealed class LevelSmoother
{
    private readonly float[] _values;

    public LevelSmoother(int count)
    {
        _values = new float[count];
    }

    public ReadOnlySpan<float> Values => _values;
    public double AttackPerSecond { get; set; } = 40;
    public double ReleasePerSecond { get; set; } = 11;

    /// <returns>True while any bar is still visibly moving or above rest.</returns>
    public bool Update(ReadOnlySpan<float> targets, double dt)
    {
        var active = false;
        var attack = 1 - Math.Exp(-AttackPerSecond * dt);
        var release = 1 - Math.Exp(-ReleasePerSecond * dt);
        for (var i = 0; i < _values.Length; i++)
        {
            var target = i < targets.Length ? targets[i] : 0f;
            var current = _values[i];
            var k = target > current ? attack : release;
            var next = (float)(current + (target - current) * k);
            if (next < 0.002f && target <= 0) next = 0;
            _values[i] = next;
            if (next > 0.002f || Math.Abs(next - target) > 0.002f) active = true;
        }
        return active;
    }

    public void Reset() => Array.Clear(_values);
}
