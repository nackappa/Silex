using Notchify.Core.Audio;

namespace Notchify.Tests;

public class VolumeTests
{
    [Theory]
    [InlineData(0.50, 1, 0.52)]
    [InlineData(0.50, -1, 0.48)]
    [InlineData(0.51, 1, 0.54)]   // snaps to the 2 % grid first (0.51 → 0.52) then steps
    [InlineData(0.99, 3, 1.00)]
    [InlineData(0.01, -5, 0.00)]
    [InlineData(0.30, 0, 0.30)]
    public void Wheel_moves_in_two_percent_steps_and_clamps(double level, int notches, double expected) =>
        Assert.Equal(expected, VolumeMath.AfterWheel(level, notches), 6);

    [Theory]
    [InlineData(0.5, true, "")]
    [InlineData(0.0, false, "")]
    [InlineData(0.2, false, "")]
    [InlineData(0.5, false, "")]
    [InlineData(0.9, false, "")]
    public void Glyph_reflects_level_and_mute(double level, bool muted, string glyph) =>
        Assert.Equal(glyph, VolumeMath.Glyph(level, muted));

    [Fact]
    public void Percent_is_rounded_and_clamped()
    {
        Assert.Equal(45, VolumeMath.Percent(0.449));
        Assert.Equal(100, VolumeMath.Percent(1.2));
        Assert.Equal(0, VolumeMath.Percent(-1));
    }
}
