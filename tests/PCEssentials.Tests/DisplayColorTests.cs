using PCEssentials.Services;
using Xunit;

namespace PCEssentials.Tests;

public class DisplayColorTests
{
    [Fact]
    public void DefaultsGiveAStraightLine()
    {
        var ramp = DisplayColorCurve.Ramp(50, 50, 1);
        Assert.Equal(DisplayColorCurve.Points * 3, ramp.Length);
        for (var i = 0; i < DisplayColorCurve.Points; i++)
        {
            Assert.Equal(i / 1023.0, ramp[i * 3], 1e-5);
            Assert.Equal(ramp[i * 3], ramp[i * 3 + 1]);
            Assert.Equal(ramp[i * 3], ramp[i * 3 + 2]);
        }
    }

    [Fact]
    public void RaisedSettingsBrightenAndNeverFallBack()
    {
        // 65% and 62% are the panel's steps 106 and 105: mid grey becomes 0.56, then gamma 1.12 lifts it.
        var ramp = DisplayColorCurve.Ramp(65, 62, 1.12);
        Assert.Equal(Math.Pow(0.56 + (511 / 1023.0 - 0.5) / 0.95, 1 / 1.12), ramp[511 * 3], 1e-5);
        Assert.Equal(1f, ramp[1023 * 3]);
        Assert.True(ramp[0] > 0);
        for (var i = 1; i < DisplayColorCurve.Points; i++) Assert.True(ramp[i * 3] >= ramp[(i - 1) * 3]);
    }

    [Fact]
    public void LoweredContrastSqueezesTowardsGrey()
    {
        var ramp = DisplayColorCurve.Ramp(50, 0, 1);
        Assert.Equal(0.1, ramp[0], 1e-5);
        Assert.Equal(0.9, ramp[1023 * 3], 1e-5);
    }
}
