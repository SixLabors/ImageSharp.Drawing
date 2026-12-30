// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Drawing.Processing.Backends;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace SixLabors.ImageSharp.Drawing.Tests.Processing.Backends;

public class DefaultRasterizerStrokeTests
{
    // Half widths of 12, 100 and 500 pixel pens.
    public static TheoryData<float> RoundArcRadii { get; } = new() { 6F, 50F, 250F };

    [Theory]
    [MemberData(nameof(RoundArcRadii))]
    public void GetArcSubdivisionCount_IncreasesWithArcDetailScale(float radius)
    {
        double[] scales = [0.01D, 0.5D, 1D, 4D, 16D];
        int previous = DefaultRasterizer.GetArcSubdivisionCount(radius, Math.PI, scales[0]);
        for (int i = 1; i < scales.Length; i++)
        {
            int count = DefaultRasterizer.GetArcSubdivisionCount(radius, Math.PI, scales[i]);

            Assert.True(count > previous, $"Scale {scales[i]} gave {count} vertices, scale {scales[i - 1]} gave {previous}.");
            previous = count;
        }
    }

    [Theory]
    [InlineData(0D)]
    [InlineData(-1D)]
    public void GetArcSubdivisionCount_FloorsScaleAtOneHundredth(double arcDetailScale)
    {
        int floored = DefaultRasterizer.GetArcSubdivisionCount(6F, Math.PI, 0.01D);

        Assert.Equal(floored, DefaultRasterizer.GetArcSubdivisionCount(6F, Math.PI, arcDetailScale));
    }

    [Fact]
    public void GetArcSubdivisionCount_LargeRadius_StaysBelowGpuBound()
    {
        // path_lowering.wgsl clamps the count at 1024 interior vertices. A 1000 pixel pen at the
        // highest scale under test must stay below that so both backends emit the same count.
        int count = DefaultRasterizer.GetArcSubdivisionCount(500F, Math.PI, 16D);

        Assert.InRange(count, 1, 1023);
    }

    /// <summary>
    /// Checks that the CPU stroke joins the ends only when the path is closed.
    /// </summary>
    /// <param name="isClosed">Whether the path is closed.</param>
    /// <param name="endsMeet">Whether both ends have the same coordinates.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Stroke_UsesDeclaredClosure(bool isClosed, bool endsMeet)
    {
        using Image<Rgba32> image = new(64, 64, Color.White.ToPixel<Rgba32>());
        image.Mutate(context => context.Paint(canvas => DrawClosureTestPath(canvas, isClosed, endsMeet)));

        Rgba32 expected = (isClosed ? Color.Black : Color.White).ToPixel<Rgba32>();
        Assert.Equal(expected, image[21, 21]);
    }

    /// <summary>
    /// Checks that a zero-length dash pattern with round caps draws a dot at each dash.
    /// </summary>
    [Fact]
    public void Draw_ZeroLengthDashPattern_RoundCap_CoversDashPoints()
    {
        using Image<Rgba32> image = new(48, 32, Color.White.ToPixel<Rgba32>());
        Path path = new(new LinearLineSegment(new PointF(8, 16), new PointF(40, 16)));
        PatternPen pen = new(new PenOptions(Color.Black, 4F, [0F, 2F])
        {
            StrokeOptions = new StrokeOptions { LineCap = LineCap.Round },
        });

        image.Mutate(context => context.Paint(canvas => canvas.Draw(pen, path)));

        Rgba32 white = Color.White.ToPixel<Rgba32>();
        Assert.NotEqual(white, image[8, 16]);
        Assert.NotEqual(white, image[16, 16]);
        Assert.NotEqual(white, image[24, 16]);
        Assert.NotEqual(white, image[32, 16]);
        Assert.Equal(white, image[12, 16]);
    }

    /// <summary>
    /// Checks that zero-length dashes draw nothing with butt caps, for both stroke routes.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ZeroLengthDash_ButtCap_DrawsNothing(bool fill)
    {
        Path path = new(new LinearLineSegment(new PointF(20, 40), new PointF(100, 40)));

        using Image<Rgba32> dots = DrawDashes(path, 10F, [0F, 2F], LineCap.Butt, fill);
        using Image<Rgba32> dashDot = DrawDashes(path, 10F, [2F, 1F, 0F, 1F], LineCap.Butt, fill);

        // The dash covers x = 20 to 40. The zero-length dash is at x = 50.
        Rgba32 white = Color.White.ToPixel<Rgba32>();
        Assert.Equal(white, dots[20, 40]);
        Assert.Equal(white, dots[60, 40]);
        Assert.NotEqual(white, dashDot[30, 40]);
        Assert.Equal(white, dashDot[50, 40]);
    }

    /// <summary>
    /// Checks that square dots are turned to the direction of the path, for both stroke routes.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ZeroLengthDash_SquareCap_FollowsPathDirection(bool fill)
    {
        Path path = new(new LinearLineSegment(new PointF(60, 60), new PointF(100, 100)));

        // The gap is longer than the path, so there is one dot at (60, 60) with half width 10.
        using Image<Rgba32> image = DrawDashes(path, 20F, [0F, 10F], LineCap.Square, fill);

        // Along the axes the turned square reaches 14 pixels, and its sides cut the corners of an upright one.
        Rgba32 white = Color.White.ToPixel<Rgba32>();
        Assert.NotEqual(white, image[72, 60]);
        Assert.NotEqual(white, image[60, 47]);
        Assert.Equal(white, image[68, 68]);
        Assert.Equal(white, image[51, 51]);
    }

    /// <summary>
    /// Checks that a zero-length dash keeps its cap where float values are far apart.
    /// </summary>
    [Fact]
    public void ZeroLengthDash_FarFromOrigin_IsKept()
    {
        Path path = new(new LinearLineSegment(new PointF(1000000, 0), new PointF(1000100, 0)));

        IPath outline = path.GenerateOutline(10F, [0F, 2F], false, 0F, new StrokeOptions { LineCap = LineCap.Round });

        Assert.Equal(5, outline.Flatten().Count());
    }

    private static Image<Rgba32> DrawDashes(IPath path, float width, float[] pattern, LineCap cap, bool fill)
    {
        PatternPen pen = new(new PenOptions(Color.Black, width, pattern)
        {
            StrokeOptions = new StrokeOptions { LineCap = cap },
        });

        Image<Rgba32> image = new(120, 120, Color.White.ToPixel<Rgba32>());
        image.Mutate(context => context.Paint(canvas =>
        {
            if (fill)
            {
                canvas.Fill(pen, path);
            }
            else
            {
                canvas.Draw(pen, path);
            }
        }));

        return image;
    }

    /// <summary>
    /// Draws the dashed ellipse from issue 430.
    /// </summary>
    /// <param name="canvas">The canvas to draw on.</param>
    internal static void DrawDashedEllipse(DrawingCanvas canvas)
    {
        IPath ellipse = new EllipsePolygon(128, 128, 200, 200);
        StrokeOptions stroke = new() { LineJoin = LineJoin.Miter, LineCap = LineCap.Butt };
        Pen dashed = new PatternPen(new PenOptions(Color.Black, 2, [4F, 2F, 1F, 2F]) { StrokeOptions = stroke });
        canvas.Draw(dashed, ellipse);
    }

    /// <summary>
    /// Draws a clipped point and segments with equal or close endpoints.
    /// </summary>
    /// <param name="canvas">The canvas to draw on.</param>
    /// <param name="cap">The stroke cap.</param>
    internal static void DrawPointAndSegments(DrawingCanvas canvas, LineCap cap)
    {
        Pen pen = new SolidPen(new PenOptions(Color.Black, 10) { StrokeOptions = new StrokeOptions { LineCap = cap } });
        Path first = new([new PointF(8, 8), new PointF(24, 24)]);
        Path second = new([new PointF(8, 24), new PointF(24, 8)]);
        IPath point = first.Clip(second);
        PointF zeroStart = new(32, 16);
        PointF zeroLineStart = new(48, 16);
        PointF shortStart = new(64, 16);
        PointF shortEnd = new(64.005F, 16.005F);
        PointF shortLineStart = new(80, 16);
        PointF shortLineEnd = new(80.005F, 16.005F);
        Path zeroPath = new([zeroStart, zeroStart]);
        Path shortPath = new([shortStart, shortEnd]);

        canvas.Draw(pen, point);
        canvas.Draw(pen, zeroPath);
        canvas.DrawLine(pen, zeroLineStart, zeroLineStart);

        // These short diagonal lines still give square caps a direction.
        canvas.Draw(pen, shortPath);
        canvas.DrawLine(pen, shortLineStart, shortLineEnd);
    }

    /// <summary>
    /// Draws a path with a miter corner at its start when it is closed.
    /// </summary>
    /// <param name="canvas">The canvas to draw on.</param>
    /// <param name="isClosed">Whether the path is closed.</param>
    /// <param name="endsMeet">Whether both ends have the same coordinates.</param>
    internal static void DrawClosureTestPath(DrawingCanvas canvas, bool isClosed, bool endsMeet)
    {
        PointF[] points =
        [
            new(24, 24),
            new(54, 24),
            new(24, 54),
            new(24, endsMeet ? 24 : 30)
        ];

        // Only the miter at the start covers pixel (21, 21). The open path
        // uses butt caps, even when the gap is shorter than the stroke width.
        IPath path = isClosed ? new Polygon(points) : new Path(points);
        SolidPen pen = new(new PenOptions(Color.Black, 10)
        {
            StrokeOptions = new StrokeOptions { LineCap = LineCap.Butt, LineJoin = LineJoin.Miter },
        });

        canvas.Draw(pen, path);
    }
}
