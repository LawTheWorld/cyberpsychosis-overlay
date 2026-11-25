using Cyberpsychosis.Audio.Processing;
using Cyberpsychosis.Core.Model;

namespace Cyberpsychosis.Tests;

public class VolumeLaneTests
{
    [Fact]
    public void HeldDipRespectsFloorAndRecoversAfterTaggedRelease()
    {
        var lane = new VolumeLane { Floor = 0.4 };
        Assert.True(lane.Add(0, priority: 2, depth: 0.9, attack: 1, hold: double.PositiveInfinity,
            release: 1, curve: RecoveryCurve.Linear, tag: 7));
        Assert.Equal(1, lane.Update(0));
        Assert.Equal(0.4, lane.Update(1));
        lane.ReleaseTag(10, 8);
        Assert.Equal(0.4, lane.Update(20));
        lane.ReleaseTag(20, 7);
        Assert.Equal(0.55, lane.Update(20.5), 10);
        Assert.Equal(1, lane.Update(21));
        Assert.False(lane.AnyActive(21));
    }

    [Fact]
    public void HigherPriorityTakesOverSmoothlyAndDropsLowerRequests()
    {
        var lane = new VolumeLane();
        Assert.True(lane.Add(0, 1, 0.4, 1, double.PositiveInfinity, 1, tag: 1));
        var previous = lane.Update(1);
        Assert.True(lane.Add(1, 3, 0.8, 1, 1, 1, tag: 3));
        Assert.Equal(previous, lane.Update(1));
        Assert.False(lane.Add(1, 2, 1, 1, 1, 1, tag: 2));
        for (var tick = 1; tick <= 60; tick++)
        {
            var gain = lane.Update(1 + tick * 0.05);
            Assert.InRange(Math.Abs(gain - previous), 0, 0.09);
            if (tick == 20) Assert.Equal(0.2, gain, 10);
            previous = gain;
        }
        Assert.Equal(1, previous);
        Assert.False(lane.AnyActive(4));
    }
}
