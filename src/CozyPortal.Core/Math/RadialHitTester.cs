using System;

namespace CozyPortal.Core.Math;

public enum RingLevel
{
    None = 0,
    Center = 1,
    Inner = 2,
    Outer = 3,
    Sub = 4
}

public sealed record RadialLayoutConfig(
    double CenterRadius = 52,
    double InnerOuterRadius = 144,
    double OuterMaxRadius = 278,
    double SubMaxRadius = 350,
    double DeadzoneRadius = 0,
    double InnerStartAngleDeg = -90.0);

public readonly record struct RadialHitResult(
    RingLevel Ring,
    int SectorIndex,
    double AngleDeg,
    double Distance);

public readonly record struct Point2D(double X, double Y);

public sealed class RadialHitTester
{
    public RadialHitResult HitTest(
        double dx,
        double dy,
        RadialLayoutConfig config,
        int innerCount,
        int outerCount = 0,
        double outerStartAngleDeg = -90.0,
        double outerArcSpanDeg = 360.0,
        int subCount = 0,
        double subStartAngleDeg = -90.0,
        double subArcSpanDeg = 360.0)
    {
        var distance = double.Hypot(dx, dy);
        var angleDeg = System.Math.Atan2(dy, dx) * (180.0 / System.Math.PI);

        if (distance < config.DeadzoneRadius)
        {
            return new RadialHitResult(RingLevel.None, -1, angleDeg, distance);
        }

        if (distance <= config.CenterRadius)
        {
            return new RadialHitResult(RingLevel.Center, 0, angleDeg, distance);
        }

        if (distance <= config.InnerOuterRadius)
        {
            if (innerCount <= 0)
            {
                return new RadialHitResult(RingLevel.None, -1, angleDeg, distance);
            }

            var index = ResolveSector(angleDeg, innerCount, config.InnerStartAngleDeg, 360.0, centeredOnStart: true);
            return new RadialHitResult(RingLevel.Inner, index, angleDeg, distance);
        }

        if (outerCount > 0 && distance <= config.OuterMaxRadius)
        {
            var index = ResolveSector(angleDeg, outerCount, outerStartAngleDeg, outerArcSpanDeg, centeredOnStart: outerArcSpanDeg >= 359.9);
            return index >= 0
                ? new RadialHitResult(RingLevel.Outer, index, angleDeg, distance)
                : new RadialHitResult(RingLevel.None, -1, angleDeg, distance);
        }

        if (subCount > 0 && distance > config.OuterMaxRadius && distance <= config.SubMaxRadius)
        {
            var index = ResolveSector(angleDeg, subCount, subStartAngleDeg, subArcSpanDeg, centeredOnStart: subArcSpanDeg >= 359.9);
            return index >= 0
                ? new RadialHitResult(RingLevel.Sub, index, angleDeg, distance)
                : new RadialHitResult(RingLevel.None, -1, angleDeg, distance);
        }

        return new RadialHitResult(RingLevel.None, -1, angleDeg, distance);
    }

    /// <summary>
    /// Directional Corridor Lock: when an outer ring is expanded for an inner sector,
    /// moving diagonally outward through the outer edge of the inner ring toward the
    /// expanded fan should NOT accidentally switch to an adjacent inner sector.
    /// </summary>
    public static bool ShouldKeepExpandedSector(
        double dx,
        double dy,
        RadialLayoutConfig config,
        double outerStartAngleDeg,
        double outerArcSpanDeg)
    {
        if (outerArcSpanDeg <= 0) return false;

        var distance = double.Hypot(dx, dy);
        // Only engage corridor protection in the outer 45% of the inner ring & gap leading to outer ring
        var corridorInnerBoundary = config.CenterRadius + ((config.InnerOuterRadius - config.CenterRadius) * 0.52);
        if (distance < corridorInnerBoundary || distance > config.OuterMaxRadius + 16)
        {
            return false;
        }

        var angleDeg = System.Math.Atan2(dy, dx) * (180.0 / System.Math.PI);
        var padDeg = 10.0;
        var relative = NormalizeAngle(angleDeg - (outerStartAngleDeg - padDeg));
        return relative <= outerArcSpanDeg + (padDeg * 2.0);
    }

    public static double NormalizeAngle(double degrees)
    {
        var normalized = degrees % 360.0;
        return normalized < 0 ? normalized + 360.0 : normalized;
    }

    public static int ResolveSector(
        double angleDeg,
        int count,
        double startAngleDeg,
        double arcSpanDeg,
        bool centeredOnStart)
    {
        if (count <= 0 || arcSpanDeg <= 0)
        {
            return -1;
        }

        var sectorSpan = arcSpanDeg / count;
        var origin = centeredOnStart
            ? startAngleDeg - (sectorSpan / 2.0)
            : startAngleDeg;

        var relative = NormalizeAngle(angleDeg - origin);

        if (arcSpanDeg < 359.9 && relative > arcSpanDeg)
        {
            return -1;
        }

        var idx = (int)System.Math.Floor(relative / sectorSpan);
        return System.Math.Clamp(idx, 0, count - 1);
    }

    public static Point2D GetSectorCenterPoint(
        double radius,
        int index,
        int count,
        double startAngleDeg = -90.0,
        double arcSpanDeg = 360.0,
        bool centeredOnStart = true)
    {
        if (count <= 0)
        {
            return new Point2D(0, 0);
        }

        var step = arcSpanDeg / count;
        var centerAngleDeg = centeredOnStart
            ? startAngleDeg + (index * step)
            : startAngleDeg + ((index + 0.5) * step);

        var rad = centerAngleDeg * (System.Math.PI / 180.0);
        return new Point2D(System.Math.Cos(rad) * radius, System.Math.Sin(rad) * radius);
    }

    public static (double StartDeg, double SpanDeg) ComputeFanArc(double anchorCenterDeg, int itemCount, double stepDeg = 32.0)
    {
        if (itemCount <= 0)
        {
            return (anchorCenterDeg, 0);
        }

        var span = System.Math.Min(260.0, itemCount * stepDeg);
        var start = anchorCenterDeg - (span / 2.0);
        return (start, span);
    }
}
