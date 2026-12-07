using CozyPortal.Core.Math;
using Xunit;

namespace CozyPortal.Core.Tests;

public sealed class RadialHitTesterTests
{
    private readonly RadialHitTester _tester = new();
    private readonly RadialLayoutConfig _layout = new(
        CenterRadius: 56,
        InnerOuterRadius: 152,
        OuterMaxRadius: 252,
        SubMaxRadius: 338,
        DeadzoneRadius: 0,
        InnerStartAngleDeg: -90.0);

    [Fact]
    public void HitTest_WithinCenterRadius_ReturnsCenter()
    {
        var hit = _tester.HitTest(10, -20, _layout, innerCount: 8);
        Assert.Equal(RingLevel.Center, hit.Ring);
        Assert.Equal(0, hit.SectorIndex);
    }

    [Theory]
    [InlineData(0, -100, 0)]   // Top (-90 deg) -> sector 0
    [InlineData(70, -70, 1)]   // Top-Right (-45 deg) -> sector 1
    [InlineData(100, 0, 2)]    // Right (0 deg) -> sector 2
    [InlineData(70, 70, 3)]    // Bottom-Right (45 deg) -> sector 3
    [InlineData(0, 100, 4)]    // Bottom (90 deg) -> sector 4
    [InlineData(-70, 70, 5)]   // Bottom-Left (135 deg) -> sector 5
    [InlineData(-100, 0, 6)]   // Left (180 deg) -> sector 6
    [InlineData(-70, -70, 7)]  // Top-Left (-135 deg) -> sector 7
    public void HitTest_InnerRingEightSectors_MapsCorrectly(double dx, double dy, int expectedIndex)
    {
        var hit = _tester.HitTest(dx, dy, _layout, innerCount: 8);
        Assert.Equal(RingLevel.Inner, hit.Ring);
        Assert.Equal(expectedIndex, hit.SectorIndex);
    }

    [Fact]
    public void HitTest_PartialOuterFanArc_HitsInsideAndMissesOutside()
    {
        // Fan of 3 items centered around right (0 deg), span 90 deg -> [-45, +45]
        var (start, span) = RadialHitTester.ComputeFanArc(0.0, 3, stepDeg: 30.0);

        var centerHit = _tester.HitTest(200, 0, _layout, innerCount: 8, outerCount: 3, outerStartAngleDeg: start, outerArcSpanDeg: span);
        Assert.Equal(RingLevel.Outer, centerHit.Ring);
        Assert.Equal(1, centerHit.SectorIndex);

        var outsideMiss = _tester.HitTest(-200, 0, _layout, innerCount: 8, outerCount: 3, outerStartAngleDeg: start, outerArcSpanDeg: span);
        Assert.Equal(RingLevel.None, outsideMiss.Ring);
        Assert.Equal(-1, outsideMiss.SectorIndex);
    }

    [Fact]
    public void HitTest_BeyondAllRings_ReturnsNone()
    {
        var hit = _tester.HitTest(400, 400, _layout, innerCount: 8, outerCount: 6);
        Assert.Equal(RingLevel.None, hit.Ring);
    }
}
