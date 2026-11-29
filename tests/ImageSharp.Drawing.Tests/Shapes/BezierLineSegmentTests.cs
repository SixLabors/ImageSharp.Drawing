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

    [Fact]
    public void NonFiniteControlPoint_KeepsOnlyTheEndPoints()
    {
        // The flatness test cannot pass for such a curve, so a subdivision would run to its depth limit.
        CubicBezierLineSegment segment = new(new Vector2(0, 0), new Vector2(float.PositiveInfinity, 0), new Vector2(10, float.NaN), new Vector2(20, 0));

        PointF[] points = new PointF[segment.LinearVertexCount(Vector2.One)];
        segment.CopyTo(points, skipFirstPoint: false, Vector2.One);

        Assert.Equal([new PointF(0, 0), new PointF(20, 0)], points);
    }

    [Theory]
    [InlineData(1e7F)]
    [InlineData(1e20F)]
    public void FarFromTheOrigin_FlattensToABoundedNumberOfPoints(float origin)
    {
        // At these magnitudes the rounding error of the flatness test is larger than its tolerance, so a test against the
        // tolerance alone fails at every depth and the subdivision runs to its depth limit (about two million points).
        // The tolerance is never below that error, and a span reaches it within 11 levels: at most 2^11 points.
        CubicBezierLineSegment segment = new(
            new Vector2(origin, 0),
            new Vector2(origin + (origin / 1000), origin / 2000),
            new Vector2(origin + (origin / 500), origin / 2000),
            new Vector2(origin + (origin / 333), 0));

        int count = segment.LinearVertexCount(Vector2.One);
        PointF[] points = new PointF[count];
        segment.CopyTo(points, skipFirstPoint: false, Vector2.One);

        Assert.InRange(count, 3, (1 << 11) + 1);
        Assert.Equal(segment.StartPoint, points[0]);
        Assert.Equal(segment.EndPoint, points[^1]);
    }
}
