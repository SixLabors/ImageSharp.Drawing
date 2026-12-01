// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;

namespace SixLabors.ImageSharp.Drawing.Tests.Shapes;

public class BezierLineSegmentTests
{
    [Fact]
    public void SingleSegmentConstructor()
    {
        var segment = new CubicBezierLineSegment(new Vector2(0, 0), new Vector2(10, 0), new Vector2(10, 0), new Vector2(20, 0));
        IReadOnlyList<PointF> points = segment.Flatten().ToArray();
        Assert.Contains(new Vector2(0, 0), points);
        Assert.Contains(new Vector2(10, 0), points);
        Assert.Contains(new Vector2(20, 0), points);
    }

    [Fact]
    public void MustHaveAtLeast4Points()
    {
        ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(() => new CubicBezierLineSegment(new[] { new PointF(0, 0) }));
    }

    [Fact]
    public void NearFloatMax_HasNoMorePointsThanAtSmallScale()
    {
        // The subdivision compares the directions of the two halves of a span, and directions do not depend
        // on the scale of the curve. A radius of 1000 keeps every span longer than the minimum span length,
        // so the same curve near float.MaxValue cannot need more points.
        int small = QuarterCircle(1000F).Flatten().Length;
        int huge = QuarterCircle(1E37F).Flatten().Length;

        Assert.InRange(huge, 2, small);
    }

    /// <summary>
    /// Creates a cubic that approximates a quarter circle around the origin.
    /// </summary>
    /// <param name="radius">The radius of the circle.</param>
    /// <returns>The cubic.</returns>
    private static CubicBezierLineSegment QuarterCircle(float radius)
    {
        float handle = radius * 0.5522847F;

        return new CubicBezierLineSegment(
            new Vector2(radius, 0),
            new Vector2(radius, handle),
            new Vector2(handle, radius),
            new Vector2(0, radius));
    }
}
