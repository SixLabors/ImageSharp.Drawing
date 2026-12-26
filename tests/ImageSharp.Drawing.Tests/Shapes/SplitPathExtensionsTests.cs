// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Tests.Shapes;

public class SplitPathExtensionsTests
{
    [Theory]
    [InlineData(0F)]
    [InlineData(1000000F)]
    public void GenerateDashes_SplitsLineIntoOnSegments(float x)
    {
        // A line of length 10 with a pattern of one on and one off has five on segments.
        // At x = 10^6 the spacing of float values is 1/16, so every split can still move.
        Path path = new(new LinearLineSegment(new PointF(x, 0), new PointF(x + 10, 0)));

        IPath dashes = path.GenerateDashes(1F, [1F, 1F]);

        Assert.Equal(5, dashes.Flatten().Count());
    }

    [Fact]
    public void GenerateDashes_ZeroLengthElement_DoesNotStopTheWalker()
    {
        // The zero-length off element ends each on segment at the point where the next one starts.
        Path path = new(new LinearLineSegment(new PointF(0, 0), new PointF(10, 0)));

        IPath dashes = path.GenerateDashes(1F, [2F, 0F]);

        Assert.Equal(5, dashes.Flatten().Count());
    }

    [Fact]
    public void GenerateDashes_ZeroLengthOnElement_EmitsZeroLengthDashes()
    {
        // Pattern [0, 2] is a dotted line: each on element has length 0.
        // A line of length 10 produces dashes at 0, 2, 4, 6 and 8.
        Path path = new(new LinearLineSegment(new PointF(0, 0), new PointF(10, 0)));

        IPath dashes = path.GenerateDashes(1F, [0F, 2F]);
        ISimplePath[] subpaths = [.. dashes.Flatten()];

        Assert.Equal(5, subpaths.Length);
        foreach (ISimplePath dash in subpaths)
        {
            ReadOnlySpan<PointF> points = dash.Points.Span;
            Assert.True(points.Length >= 2);
            Assert.Equal(points[0], points[^1]);
        }
    }

    [Fact]
    public void GenerateDashes_SplitCannotMove_ReturnsPathUnsplit()
    {
        // At x = 10^8 the spacing of float values is 8, so a split one unit along the line
        // rounds back to the current point.
        Path path = new(new LinearLineSegment(new PointF(100000000, 50), new PointF(100000100, 50)));

        IPath dashes = path.GenerateDashes(1F, [1F, 1F]);

        Assert.Same(path, dashes);
    }

    [Theory]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(float.NaN)]
    public void GenerateDashes_OffsetNotFinite_ReturnsPathUnsplit(float offset)
    {
        Path path = new(new LinearLineSegment(new PointF(0, 0), new PointF(100, 0)));

        IPath dashes = path.GenerateDashes(1F, [5F, 5F], offset);

        Assert.Same(path, dashes);
    }

    [Fact]
    public void GenerateDashes_PatternElementNaN_ReturnsPathUnsplit()
    {
        Path path = new(new LinearLineSegment(new PointF(0, 0), new PointF(100, 0)));

        IPath dashes = path.GenerateDashes(1F, [float.NaN, 5F]);

        Assert.Same(path, dashes);
    }

    [Fact]
    public void GenerateDashes_StrokeWidthNaN_ReturnsPathUnsplit()
    {
        Path path = new(new LinearLineSegment(new PointF(0, 0), new PointF(100, 0)));

        IPath dashes = path.GenerateDashes(float.NaN, [5F, 5F]);

        Assert.Same(path, dashes);
    }

    [Theory]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NaN)]
    public void GenerateDashes_PointNotFinite_ReturnsPathUnsplit(float x)
    {
        Path path = new(new LinearLineSegment(new PointF(0, 0), new PointF(x, 0)));

        IPath dashes = path.GenerateDashes(1F, [5F, 5F]);

        Assert.Same(path, dashes);
    }

    [Fact]
    public void GenerateDashes_ArcWithRadiusNearFloatMax_ReturnsPathUnsplit()
    {
        // The radius is close to float.MaxValue, so the flattened points of the arc are not finite.
        Assert.True(Path.TryParseSvgPath("M10 80 A 340000000000000000000000000000000000000 20 15 1 0 80 90", out IPath path));

        IPath dashes = path.GenerateDashes(1F, [5F, 5F]);

        Assert.Same(path, dashes);
    }
}
