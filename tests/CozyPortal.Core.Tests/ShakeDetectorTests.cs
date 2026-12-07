using CozyPortal.Core.Math;
using Xunit;

namespace CozyPortal.Core.Tests;

public sealed class ShakeDetectorTests
{
    [Fact]
    public void FeedSample_QuickHorizontalWiggle_TriggersSummon()
    {
        var detector = new ShakeDetector(minSegmentPx: 28, windowMs: 420, requiredReversals: 3);

        Assert.False(detector.FeedSample(500, 0));
        Assert.False(detector.FeedSample(540, 40));  // initial right
        Assert.False(detector.FeedSample(495, 90));  // reversal 1 (left)
        Assert.False(detector.FeedSample(545, 150)); // reversal 2 (right)
        Assert.True(detector.FeedSample(490, 210));  // reversal 3 (left) -> TRIGGER!
    }

    [Fact]
    public void FeedSample_StraightLineDrag_NeverTriggers()
    {
        var detector = new ShakeDetector(minSegmentPx: 28, windowMs: 420, requiredReversals: 3);

        for (var i = 0; i < 20; i++)
        {
            Assert.False(detector.FeedSample(100 + i * 35, i * 25));
        }
    }

    [Fact]
    public void FeedSample_SlowDriftingBackAndForth_DoesNotTrigger()
    {
        var detector = new ShakeDetector(minSegmentPx: 28, windowMs: 400, requiredReversals: 3);

        Assert.False(detector.FeedSample(500, 0));
        Assert.False(detector.FeedSample(550, 300));
        Assert.False(detector.FeedSample(490, 800));
        Assert.False(detector.FeedSample(550, 1400));
        Assert.False(detector.FeedSample(490, 2000));
    }

    [Fact]
    public void RadialHitTester_CorridorLock_KeepsExpandedSectorDuringOutwardDiagonalMove()
    {
        var layout = new RadialLayoutConfig(CenterRadius: 52, InnerOuterRadius: 144, OuterMaxRadius: 278);
        var (start, span) = RadialHitTester.ComputeFanArc(-90.0, 5, stepDeg: 34.0); // Top fan

        // Moving diagonally up-right near the outer edge of the inner ring
        Assert.True(RadialHitTester.ShouldKeepExpandedSector(68, -100, layout, start, span));

        // Moving completely opposite (straight down) should NOT keep top fan locked
        Assert.False(RadialHitTester.ShouldKeepExpandedSector(0, 120, layout, start, span));
    }

    [Fact]
    public void RadialHitTester_FourPetalDropMode_MapsAllFourQuadrants()
    {
        var tester = new RadialHitTester();
        var layout = new RadialLayoutConfig(CenterRadius: 52, InnerOuterRadius: 158, InnerStartAngleDeg: -90.0);

        Assert.Equal(0, tester.HitTest(0, -100, layout, innerCount: 4).SectorIndex); // Top
        Assert.Equal(1, tester.HitTest(100, 0, layout, innerCount: 4).SectorIndex);  // Right
        Assert.Equal(2, tester.HitTest(0, 100, layout, innerCount: 4).SectorIndex);  // Bottom
        Assert.Equal(3, tester.HitTest(-100, 0, layout, innerCount: 4).SectorIndex); // Left
    }
}
