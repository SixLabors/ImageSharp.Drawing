// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;

namespace SixLabors.ImageSharp.Drawing.Tests.Shapes;

/// <summary>
/// The internal path tests.
/// </summary>
public class PathTests
{
    [Fact]
    public void Bounds()
    {
        LinearLineSegment seg1 = new(new PointF(0, 0), new PointF(2, 2));
        LinearLineSegment seg2 = new(new PointF(4, 4), new PointF(5, 5));

        Path path = new(seg1, seg2);

        Assert.Equal(0, path.Bounds.Left);
        Assert.Equal(5, path.Bounds.Right);
        Assert.Equal(0, path.Bounds.Top);
        Assert.Equal(5, path.Bounds.Bottom);
    }

    [Fact]
    public void SimplePath()
    {
        Path path = new(new LinearLineSegment(new PointF(0, 0), new PointF(10, 0), new PointF(10, 10), new PointF(0, 10)));
        PointF[] points = path.Flatten().Single().Points.ToArray();

        Assert.Equal(4, points.Length);
        Assert.Equal(new PointF(0, 0), points[0]);
        Assert.Equal(new PointF(10, 0), points[1]);
        Assert.Equal(new PointF(10, 10), points[2]);
        Assert.Equal(new PointF(0, 10), points[3]);
    }

    [Fact]
    public void EmptyPath_SingletonsExposeExpectedPathTypes()
    {
        Assert.Same(EmptyPath.OpenPath, Path.Empty);
        Assert.Equal(PathTypes.Open, EmptyPath.OpenPath.PathType);
        Assert.Equal(PathTypes.Closed, EmptyPath.ClosedPath.PathType);
    }

    [Fact]
    public void EmptyPath_OperationsPreserveSingletons()
    {
        Matrix4x4 transform = Matrix4x4.CreateTranslation(12, 34, 0);

        Assert.Same(EmptyPath.ClosedPath, EmptyPath.OpenPath.AsClosedPath());
        Assert.Same(EmptyPath.ClosedPath, EmptyPath.ClosedPath.AsClosedPath());
        Assert.Same(EmptyPath.OpenPath, EmptyPath.OpenPath.Transform(transform));
        Assert.Same(EmptyPath.ClosedPath, EmptyPath.ClosedPath.Transform(transform));
    }

    [Fact]
    public void EmptyPath_ExposesNoPathData()
    {
        Assert.Equal(RectangleF.Empty, EmptyPath.OpenPath.Bounds);
        Assert.Equal(RectangleF.Empty, EmptyPath.ClosedPath.Bounds);
        Assert.Empty(EmptyPath.OpenPath.Flatten());
        Assert.Empty(EmptyPath.ClosedPath.Flatten());
    }

    [Fact]
    public void EmptyPath_ToLinearGeometry_ReturnsEmptyGeometry()
    {
        LinearGeometry identity = EmptyPath.OpenPath.ToLinearGeometry(Vector2.One);
        LinearGeometry scaled = EmptyPath.ClosedPath.ToLinearGeometry(new Vector2(2F, 3F));

        Assert.Same(identity, scaled);
        Assert.Equal(RectangleF.Empty, identity.Info.Bounds);
        Assert.Equal(0, identity.Info.ContourCount);
        Assert.Equal(0, identity.Info.PointCount);
        Assert.Equal(0, identity.Info.SegmentCount);
        Assert.Empty(identity.Contours);
        Assert.Empty(identity.Points);

        SegmentEnumerator segments = identity.GetSegments();

        Assert.False(segments.MoveNext());
    }

    [Theory]
    [InlineData("M")]
    [InlineData("M 5")]
    [InlineData("V")]
    [InlineData("H")]
    [InlineData("C 1 2")]
    [InlineData("S 6 7")]
    [InlineData("Q 3 4 5")]
    [InlineData("T")]
    [InlineData("A 1 2 3 4 5 6")]
    [InlineData("~ 7 6 5")]
    public void TryParseSvgPath_ReturnsFalseForMalformedPathData(string svgPath)
        => Assert.False(Path.TryParseSvgPath(svgPath, out _));

    [Theory]
    [InlineData("M 10 10 L 1e999 20")]
    [InlineData("M 10 10 L NaN 20")]
    [InlineData("M 10 10 L Infinity 20")]
    [InlineData("M 10 10 h 1e999")]
    [InlineData("M 10 10 v 1e999")]
    [InlineData("M 10 10 A 25 25 0 2 0 50 50")]
    [InlineData("M 10 10 A 25 25 0 0 2 50 50")]
    [InlineData("M 10 10 L")]
    [InlineData("M 10 10 Q 20 20")]
    [InlineData("M 10 10 C 20 20 30 30")]
    public void TryParseSvgPath_ReturnsFalseForInvalidPathDataBoundaries(string svgPath)
        => Assert.False(Path.TryParseSvgPath(svgPath, out _));

    // SVG path numbers allow an exponent, as in "1e1". The number scanner used to stop at the exponent marker.
    [Theory]
    [InlineData("M 1e1 0 L 2E1 1e-0")]
    [InlineData("M1e1,0L2e+1,1")]
    [InlineData("M 100e-1 0 h 10 v 1")]
    public void TryParseSvgPath_ReadsNumbersWithExponents(string svgPath)
    {
        Assert.True(Path.TryParseSvgPath(svgPath, out IPath path));
        Assert.Equal(new RectangleF(10, 0, 10, 1), path.Bounds);
    }

    [Fact]
    public void PathCollection_EnumerableConstructor_PreservesPaths()
    {
        IPath first = new RectanglePolygon(1, 2, 3, 4);
        IPath second = new RectanglePolygon(10, 20, 5, 6);

        PathCollection collection = new(new[] { first, second }.AsEnumerable());

        IPath[] paths = collection.ToArray();
        Assert.Equal(2, paths.Length);
        Assert.Same(first, paths[0]);
        Assert.Same(second, paths[1]);
    }

    [Fact]
    public void PathCollection_Bounds_AggregatesPathBounds()
    {
        PathCollection collection = new(
            new RectanglePolygon(1, 2, 3, 4),
            new RectanglePolygon(10, 20, 5, 6));

        Assert.Equal(new RectangleF(1, 2, 14, 24), collection.Bounds);
    }

    [Fact]
    public void PathCollection_Bounds_ReturnsEmptyForEmptyCollection()
    {
        PathCollection collection = new();

        Assert.Equal(RectangleF.Empty, collection.Bounds);
    }

    [Theory]
    [InlineData(-30, -30, 0, 0, 1, 0)] // extrapolates backward along the first segment
    [InlineData(0, 0, 0, 0, 1, 0)]
    [InlineData(150, 100, 50, 90, 0, 1)]
    [InlineData(230, 100, 130, 90, 0, 1)] // extrapolates forward along the last segment
    public void PointOnPathUnbounded(float distance, float expectedX, float expectedY, float expectedAngle, float expectedTangentX, float expectedTangentY)
    {
        IPath path = new Path(new LinearLineSegment(new PointF(0, 0), new PointF(100, 0), new PointF(100, 100)));

        Assert.True(path.TryGetPathPointAtDistanceUnbounded(distance, out PathPoint point));
        Assert.Equal(expectedX, point.Point.X, 4F);
        Assert.Equal(expectedY, point.Point.Y, 4F);
        Assert.Equal(expectedTangentX, point.Tangent.X, 4F);
        Assert.Equal(expectedTangentY, point.Tangent.Y, 4F);
        Assert.Equal(expectedAngle, point.Angle, 4F);
    }

    [Theory]
    [InlineData(-30)]
    [InlineData(230)]
    public void PointOnPathUnbounded_StrictVariantRejectsOutOfRangeDistances(float distance)
    {
        IPath path = new Path(new LinearLineSegment(new PointF(0, 0), new PointF(100, 0), new PointF(100, 100)));

        Assert.False(path.TryGetPathPointAtDistance(distance, out _));
        Assert.True(path.TryGetPathPointAtDistanceUnbounded(distance, out _));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void PointOnPathUnbounded_RejectsNonFiniteDistances(float distance)
    {
        IPath path = new Path(new LinearLineSegment(new PointF(0, 0), new PointF(100, 0)));

        Assert.False(path.TryGetPathPointAtDistanceUnbounded(distance, out _));
    }

    [Fact]
    public void PathCollection_Transform_TransformsEachPath()
    {
        PathCollection collection = new(
            new RectanglePolygon(1, 2, 3, 4),
            new RectanglePolygon(10, 20, 5, 6));
        Matrix4x4 matrix = Matrix4x4.CreateTranslation(7, 11, 0);

        IPathCollection transformed = collection.Transform(matrix);

        Assert.NotSame(collection, transformed);
        Assert.Equal(new RectangleF(8, 13, 14, 24), transformed.Bounds);
        Assert.Equal(new RectangleF(1, 2, 14, 24), collection.Bounds);

        RectangleF[] transformedBounds = transformed.Select(x => x.Bounds).ToArray();
        Assert.Equal(2, transformedBounds.Length);
        Assert.Equal(new RectangleF(8, 13, 3, 4), transformedBounds[0]);
        Assert.Equal(new RectangleF(17, 31, 5, 6), transformedBounds[1]);
    }

    [Theory]

    // Far from the origin the spacing of the coordinates (8 at 1e8) exceeds the dash, so a split cannot advance.
    [InlineData("M100000000 50 h100", 1F, 1F, 0F)]

    // An arc with a radius near the largest float flattens to points that are not finite.
    [InlineData("M10 80 A 3.4e38 20 15 1 0 80 90", 1F, 5F, 0F)]

    // Pattern elements and an offset that overflow as multiples of a tiny stroke width.
    [InlineData("M0 0 h100", 1E-45F, float.PositiveInfinity, 0F)]
    [InlineData("M0 0 h100", 1F, 5F, float.PositiveInfinity)]
    [InlineData("M0 0 h100", 1F, 5F, float.NaN)]
    public void GenerateDashes_ReturnsForAPatternItCannotWalk(string data, float strokeWidth, float dash, float offset)
    {
        Assert.True(Path.TryParseSvgPath(data, out IPath path));

        // The walker looped forever on these inputs, so the call runs apart from the test thread.
        Task<IPath> dashes = Task.Run(() => path.GenerateDashes(strokeWidth, [dash, dash], offset));

        Assert.True(dashes.Wait(TimeSpan.FromSeconds(30)));
    }
}
