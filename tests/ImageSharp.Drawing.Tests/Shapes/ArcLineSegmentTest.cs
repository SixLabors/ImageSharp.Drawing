// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Tests.Shapes;

public class ArcLineSegmentTest
{
    [Fact]
    public void ContainsStartAndEnd()
    {
        ArcLineSegment segment = new(new(10, 10), new(10, 20), 0, 0, 90);
        ReadOnlySpan<PointF> points = segment.Flatten().Span;
        Assert.Equal(20, points[0].X, 5F);
        Assert.Equal(10, points[0].Y, 5F);
        Assert.Equal(10, segment.EndPoint.X, 5F);
        Assert.Equal(30, segment.EndPoint.Y, 5F);
    }

    [Fact]
    public void CheckZeroRadii()
    {
        ReadOnlySpan<PointF> xRadiusZero = new ArcLineSegment(new(20, 10), new(0, 20), 0, 0, 360).Flatten().Span;
        ReadOnlySpan<PointF> yRadiusZero = new ArcLineSegment(new(20, 10), new(30, 0), 0, 0, 360).Flatten().Span;
        ReadOnlySpan<PointF> bothRadiiZero = new ArcLineSegment(new(20, 10), new(0, 0), 0, 0, 360).Flatten().Span;
        foreach (PointF point in xRadiusZero)
        {
            Assert.Equal(20, point.X);
        }

        foreach (PointF point in yRadiusZero)
        {
            Assert.Equal(10, point.Y);
        }

        foreach (PointF point in bothRadiiZero)
        {
            Assert.Equal(20, point.X);
            Assert.Equal(10, point.Y);
        }
    }

    [Fact]
    public void NearFloatMax_HasNoMorePointsThanAtSmallScale()
    {
        // The arc is drawn as cubics whose subdivision compares directions, and directions do not depend
        // on the scale of the arc. The same arc near float.MaxValue cannot need more points.
        int small = new ArcLineSegment(new(0, 0), new(1000, 500), 15, 0, 270).Flatten().Length;
        int huge = new ArcLineSegment(new(0, 0), new(1E37F, 5E36F), 15, 0, 270).Flatten().Length;

        Assert.InRange(huge, 2, small);
    }
}
