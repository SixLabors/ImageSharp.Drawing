// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;

namespace SixLabors.ImageSharp.Drawing.Tests.Shapes;

public class BezierLineSegmentTests
{
    [Fact]
    public void SingleSegmentConstructor()
    {
        CubicBezierLineSegment segment = new(new Vector2(0, 0), new Vector2(10, 0), new Vector2(10, 0), new Vector2(20, 0));
        PointF[] points = new PointF[segment.LinearVertexCount(Vector2.One)];
        segment.CopyTo(points, skipFirstPoint: false, Vector2.One);
        Assert.Contains(new Vector2(0, 0), points);
        Assert.Contains(new Vector2(10, 0), points);
        Assert.Contains(new Vector2(20, 0), points);
    }

    [Fact]
    public void MustHaveAtLeast4Points()
    {
        ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(() => new CubicBezierLineSegment(
            [new PointF(0, 0)]));
    }

    [Theory]
    [InlineData(100000F)]
    [InlineData(10000000F)]
    public void FarFromOrigin_HasNoMorePointsThanNearOrigin(float offset)
    {
        // Far from the origin, single precision places points less exactly than near the origin,
        // so the same curve cannot need more points there.
        CubicBezierLineSegment near = QuarterCircle(Vector2.Zero);
        CubicBezierLineSegment far = QuarterCircle(new Vector2(offset));

        Assert.InRange(far.LinearVertexCount(Vector2.One), 2, near.LinearVertexCount(Vector2.One));
    }

    [Theory]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NaN)]
    public void ControlPointNotFinite_KeepsEndPointsAndRootMidpoint(float value)
    {
        // The root span is always split once. The deviation of a span with a point that is not finite
        // cannot be measured, so each half is accepted as it is.
        CubicBezierLineSegment segment = new(new Vector2(0, 0), new Vector2(value, 0), new Vector2(10, 10), new Vector2(20, 0));

        Assert.Equal(3, segment.LinearVertexCount(Vector2.One));
    }

    /// <summary>
    /// Creates a cubic that approximates a quarter circle of radius 100 around <paramref name="center"/>.
    /// </summary>
    /// <param name="center">The center of the circle.</param>
    /// <returns>The cubic.</returns>
    private static CubicBezierLineSegment QuarterCircle(Vector2 center)
    {
        const float radius = 100F;
        const float handle = radius * 0.5522847F;

        return new CubicBezierLineSegment(
            center + new Vector2(radius, 0),
            center + new Vector2(radius, handle),
            center + new Vector2(handle, radius),
            center + new Vector2(0, radius));
    }
}
