// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Tests.Shapes;

public class OutlinePathExtensionsTests
{
    [Theory]
    [InlineData(0F)]
    [InlineData(1000000F)]
    public void GenerateOutline_Pattern_OutlinesEachDash(float x)
    {
        // A line of length 10 with a pattern of one on and one off has five dashes.
        // At x = 10^6 the spacing of float values is 1/16, so every split can still move.
        Path path = new(new LinearLineSegment(new PointF(x, 0), new PointF(x + 10, 0)));

        IPath outline = path.GenerateOutline(1F, new float[] { 1F, 1F });

        Assert.Equal(5, outline.Flatten().Count());
    }

    [Fact]
    public void GenerateOutline_PatternElementNegative_UsesMagnitude()
    {
        Path path = new(new LinearLineSegment(new PointF(0, 0), new PointF(10, 0)));

        IPath outline = path.GenerateOutline(1F, new float[] { -1F, -1F });

        Assert.Equal(5, outline.Flatten().Count());
    }

    [Fact]
    public void GenerateOutline_SplitCannotMove_OutlinesPathWithoutDashes()
    {
        // At x = 10^8 the spacing of float values is 8, so a split one unit along the line
        // rounds back to the current point.
        Path path = new(new LinearLineSegment(new PointF(100000000, 50), new PointF(100000100, 50)));

        AssertSolidOutline(path, 1F, new float[] { 1F, 1F });
    }

    [Theory]
    [InlineData(float.NaN, 5F)]
    [InlineData(0F, 0F)]
    public void GenerateOutline_PatternWithoutLength_OutlinesPathWithoutDashes(float on, float off)
    {
        Path path = new(new LinearLineSegment(new PointF(0, 0), new PointF(100, 0)));

        AssertSolidOutline(path, 1F, new float[] { on, off });
    }

    [Fact]
    public void GenerateOutline_WidthScalesPathToInfinity_OutlinesPathWithoutDashes()
    {
        // A width less than 0.5 scales the path up by 1 / width, which is infinite for 1E-45.
        Path path = new(new LinearLineSegment(new PointF(0, 0), new PointF(100, 0)));

        AssertSolidOutline(path, 1E-45F, new float[] { float.PositiveInfinity, float.PositiveInfinity });
    }

    [Theory]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NaN)]
    public void GenerateOutline_PointNotFinite_OutlinesPathWithoutDashes(float x)
    {
        Path path = new(new LinearLineSegment(new PointF(0, 0), new PointF(x, 0)));

        AssertSolidOutline(path, 1F, new float[] { 5F, 5F });
    }

    /// <summary>
    /// Asserts that the dashed outline of <paramref name="path"/> is the outline without dashes.
    /// </summary>
    /// <param name="path">The path to outline.</param>
    /// <param name="width">The outline width.</param>
    /// <param name="pattern">The dash pattern.</param>
    private static void AssertSolidOutline(IPath path, float width, float[] pattern)
    {
        PointF[] expected = path.GenerateOutline(width).Flatten().SelectMany(p => p.Points.ToArray()).ToArray();
        PointF[] actual = path.GenerateOutline(width, pattern).Flatten().SelectMany(p => p.Points.ToArray()).ToArray();

        Assert.Equal(expected, actual);
    }
}
