// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace SixLabors.ImageSharp.Drawing.Tests.Processing;

/// <summary>
/// Checks that <see cref="ImageBrush{TPixel}"/> gives the same pixels as a renderer that samples every pixel of a coverage
/// row through the wrap modes and blends the row in one blender call: the renderer reads a span inside the source region
/// as one run and, for source composition at full opacity, copies the source pixels of full-coverage runs.
/// </summary>
public class ImageBrushRendererTests
{
    public static TheoryData<string> OptionNames { get; } =
    [
        "Default",
        "HalfOpacity",
        "SrcAtop",
        "Src",
        "SrcHalfOpacity",
    ];

    [Theory]
    [MemberData(nameof(OptionNames))]
    public void Fill_MatchesWholeRowBlend_Rgba32(string optionName) => AssertMatchesWholeRowBlend<Rgba32>(optionName);

    [Theory]
    [MemberData(nameof(OptionNames))]
    public void Fill_MatchesWholeRowBlend_Bgra32(string optionName) => AssertMatchesWholeRowBlend<Bgra32>(optionName);

    [Theory]
    [MemberData(nameof(OptionNames))]
    public void Fill_MatchesWholeRowBlend_Argb32(string optionName) => AssertMatchesWholeRowBlend<Argb32>(optionName);

    [Theory]
    [MemberData(nameof(OptionNames))]
    public void Fill_MatchesWholeRowBlend_Abgr32(string optionName) => AssertMatchesWholeRowBlend<Abgr32>(optionName);

    [Theory]
    [MemberData(nameof(OptionNames))]
    public void Fill_MatchesWholeRowBlend_Rgb24(string optionName) => AssertMatchesWholeRowBlend<Rgb24>(optionName);

    [Theory]
    [MemberData(nameof(OptionNames))]
    public void Fill_MatchesWholeRowBlend_Bgr24(string optionName) => AssertMatchesWholeRowBlend<Bgr24>(optionName);

    [Theory]
    [MemberData(nameof(OptionNames))]
    public void Fill_MatchesWholeRowBlend_Rgba64(string optionName) => AssertMatchesWholeRowBlend<Rgba64>(optionName);

    [Theory]
    [MemberData(nameof(OptionNames))]
    public void Fill_MatchesWholeRowBlend_RgbaVector(string optionName) => AssertMatchesWholeRowBlend<RgbaVector>(optionName);

    [Theory]
    [MemberData(nameof(OptionNames))]
    public void Fill_MatchesWholeRowBlend_L8(string optionName) => AssertMatchesWholeRowBlend<L8>(optionName);

    private static void AssertMatchesWholeRowBlend<TPixel>(string optionName)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        DrawingOptions options = CreateOptions(optionName);
        using Image<TPixel> large = CreateSource<TPixel>(300, 220, 0x2545F491);
        using Image<TPixel> small = CreateSource<TPixel>(37, 23, 0x68E31DA4);
        using Image<TPixel> expected = CreateSource<TPixel>(253, 181, 0x9E3779B9);
        using Image<TPixel> actual = expected.Clone();

        expected.Mutate(c => c.Paint(options, canvas => DrawScene(canvas, large, small, static brush => new WholeRowBlendImageBrush<TPixel>(brush))));
        actual.Mutate(c => c.Paint(options, canvas => DrawScene(canvas, large, small, static brush => brush)));
        AssertEqual(expected, actual);
    }

    private static void AssertEqual<TPixel>(Image<TPixel> expected, Image<TPixel> actual)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                TPixel e = expected[x, y];
                TPixel a = actual[x, y];
                if (!e.Equals(a))
                {
                    Assert.Fail($"Pixel ({x}, {y}) differs: expected {e}, actual {a}.");
                }
            }
        }
    }

    /// <summary>
    /// Draws shapes whose rows start and end at every column modulo the vector width, with interior runs of many lengths,
    /// with a source image larger than the scene (spans inside the source region) and a small one under every wrap mode
    /// (spans that wrap, clamp, mirror, or leave the region).
    /// </summary>
    private static void DrawScene<TPixel>(DrawingCanvas canvas, Image<TPixel> large, Image<TPixel> small, Func<ImageBrush<TPixel>, Brush> wrap)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        WrapMode[] modes = [WrapMode.Repeat, WrapMode.None, WrapMode.Clamp, WrapMode.Mirror];
        for (int i = 0; i < 24; i++)
        {
            Point offset = new((i * 7) - 40, (i * 5) - 30);
            ImageBrush<TPixel> brush = (i % 2) == 0
                ? new ImageBrush<TPixel>(large, large.Bounds, offset)
                : new ImageBrush<TPixel>(small, small.Bounds, offset, modes[(i / 2) % 4], modes[((i / 2) + 1) % 4]);

            canvas.Fill(wrap(brush), new RectanglePolygon(1.3F + (i * 2.37F), 0.6F + (i * 3.11F), 30F + (i * 7.9F), 8F + (i * 2.3F)));
            canvas.Fill(wrap(brush), new Rectangle(i * 3, (i * 2) + 40, 60 + (i * 5), 12 + i));
            canvas.Fill(wrap(brush), new EllipsePolygon(120F + (i * 3.7F), 60F + (i * 2.9F), 20F + (i * 6.1F), 10F + (i * 3.3F)));
            IPath rotated = new RectanglePolygon(40F + (i * 5F), 20F + (i * 4F), 90F, 25F)
                .Transform(Matrix4x4.CreateRotationZ(0.1F + (i * 0.13F), new Vector3(100F, 80F, 0F)));
            canvas.Fill(wrap(brush), rotated);
        }

        // Rows of every length from 1 to 79 pixels, at every start column modulo 16, on whole and fractional edges.
        for (int length = 1; length < 80; length++)
        {
            ImageBrush<TPixel> brush = (length % 2) == 0
                ? new ImageBrush<TPixel>(large, large.Bounds, new Point(length % 7, 0))
                : new ImageBrush<TPixel>(small, small.Bounds, new Point(length % 5, 3), WrapMode.Repeat, WrapMode.Repeat);
            canvas.Fill(wrap(brush), new RectanglePolygon(length % 16, 100 + length, length, 1));
            canvas.Fill(wrap(brush), new RectanglePolygon((length % 16) + 100.5F, 100 + length, length, 1));
        }
    }

    private static DrawingOptions CreateOptions(string name)
    {
        GraphicsOptions graphics = name switch
        {
            "HalfOpacity" => new GraphicsOptions { BlendPercentage = 0.5F },
            "SrcAtop" => new GraphicsOptions { AlphaCompositionMode = PixelAlphaCompositionMode.SrcAtop },
            "Src" => new GraphicsOptions { AlphaCompositionMode = PixelAlphaCompositionMode.Src },
            "SrcHalfOpacity" => new GraphicsOptions { AlphaCompositionMode = PixelAlphaCompositionMode.Src, BlendPercentage = 0.5F },
            _ => new GraphicsOptions(),
        };

        return new DrawingOptions { GraphicsOptions = graphics };
    }

    /// <summary>
    /// Creates an image with a different color and alpha in every pixel. A quarter of the pixels are transparent with
    /// color channels, and others have the smallest alphas, so that a copy of the wrong pixel shows for every alpha class.
    /// </summary>
    private static Image<TPixel> CreateSource<TPixel>(int width, int height, uint seed)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Image<TPixel> image = new(width, height);
        uint state = seed;
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                uint alpha = (state >> 24) & 0xFF;
                alpha = (state & 0x300) switch
                {
                    0x000 => 0,
                    0x100 => alpha % 3,
                    _ => alpha,
                };

                Vector4 value = new(
                    (state & 0xFF) / 255F,
                    ((state >> 10) & 0xFF) / 255F,
                    ((state >> 16) & 0xFF) / 255F,
                    alpha / 255F);
                image[x, y] = TPixel.FromScaledVector4(value);
            }
        }

        return image;
    }

    /// <summary>
    /// An image brush whose renderer samples every pixel through the wrap modes and blends every coverage row in one
    /// blender call, as the image brush did before it read spans as runs and copied full-coverage runs.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    private sealed class WholeRowBlendImageBrush<TPixel> : Brush
        where TPixel : unmanaged, IPixel<TPixel>
    {
        private readonly ImageBrush<TPixel> brush;

        /// <summary>
        /// Initializes a new instance of the <see cref="WholeRowBlendImageBrush{TPixel}"/> class.
        /// </summary>
        /// <param name="brush">The image brush whose placement and wrap modes it uses.</param>
        public WholeRowBlendImageBrush(ImageBrush<TPixel> brush) => this.brush = brush;

        /// <inheritdoc />
        public override Brush Transform(Matrix4x4 matrix, Rectangle sourceInterest, Rectangle preparedInterest)
            => new WholeRowBlendImageBrush<TPixel>((ImageBrush<TPixel>)this.brush.Transform(matrix, sourceInterest, preparedInterest));

        /// <inheritdoc />
        public override BrushRenderer<TRenderPixel> CreateRenderer<TRenderPixel>(
            Configuration configuration,
            GraphicsOptions options,
            int canvasWidth,
            RectangleF region)
            => new Renderer<TRenderPixel>(configuration, options, canvasWidth, (Image<TRenderPixel>)(Image)this.brush.SourceImage, this.brush, region);

        /// <inheritdoc />
        public override bool Equals(Brush? other) => ReferenceEquals(this, other);

        /// <inheritdoc />
        public override int GetHashCode() => this.brush.GetHashCode();

        /// <summary>
        /// Samples each pixel through the wrap modes and blends each coverage row with one blender call.
        /// </summary>
        /// <typeparam name="TRenderPixel">The pixel format.</typeparam>
        private sealed class Renderer<TRenderPixel> : BrushRenderer<TRenderPixel>
            where TRenderPixel : unmanaged, IPixel<TRenderPixel>
        {
            private readonly Image<TRenderPixel> image;
            private readonly Rectangle source;
            private readonly WrapMode wrapX;
            private readonly WrapMode wrapY;
            private readonly int offsetX;
            private readonly int offsetY;

            /// <summary>
            /// Initializes a new instance of the <see cref="Renderer{TRenderPixel}"/> class.
            /// </summary>
            /// <param name="configuration">The configuration.</param>
            /// <param name="options">The graphics options.</param>
            /// <param name="canvasWidth">The canvas width.</param>
            /// <param name="image">The source image.</param>
            /// <param name="brush">The image brush.</param>
            /// <param name="region">The region of the target that the brush draws to.</param>
            public Renderer(Configuration configuration, GraphicsOptions options, int canvasWidth, Image<TRenderPixel> image, ImageBrush brush, RectangleF region)
                : base(configuration, options, canvasWidth)
            {
                this.image = image;
                this.source = Rectangle.Intersect(image.Bounds, (Rectangle)brush.SourceRegion);
                this.wrapX = brush.WrapX;
                this.wrapY = brush.WrapY;
                this.offsetX = (int)MathF.Floor(region.Left) + brush.Offset.X;
                this.offsetY = (int)MathF.Floor(region.Top) + brush.Offset.Y;
            }

            /// <inheritdoc />
            public override void Apply(
                Span<TRenderPixel> destinationRow,
                ReadOnlySpan<float> scanline,
                int x,
                int y,
                BrushWorkspace<TRenderPixel> workspace)
            {
                Span<float> coverage = workspace.GetAmounts(scanline.Length);
                Span<TRenderPixel> overlay = workspace.GetOverlays(scanline.Length);
                bool rowInRange = Wrap(y - this.offsetY, this.source.Height, this.wrapY, out int sourceY);
                for (int i = 0; i < scanline.Length; i++)
                {
                    if (rowInRange && Wrap(x - this.offsetX + i, this.source.Width, this.wrapX, out int sourceX))
                    {
                        coverage[i] = scanline[i];
                        overlay[i] = this.image[sourceX + this.source.X, sourceY + this.source.Y];
                    }
                    else
                    {
                        coverage[i] = 0;
                        overlay[i] = default;
                    }
                }

                this.Blender.BlendWithCoverage<TRenderPixel>(
                    this.Configuration,
                    destinationRow,
                    destinationRow,
                    overlay,
                    this.Options.BlendPercentage,
                    coverage,
                    workspace.GetBlendScratch(scanline.Length, 3));
            }

            /// <summary>
            /// Maps a coordinate relative to the brush origin into the source by the documented wrap modes.
            /// </summary>
            private static bool Wrap(int coordinate, int size, WrapMode mode, out int result)
            {
                switch (mode)
                {
                    case WrapMode.None:
                        result = coordinate;
                        return coordinate >= 0 && coordinate < size;
                    case WrapMode.Clamp:
                        result = Math.Clamp(coordinate, 0, size - 1);
                        return true;
                    case WrapMode.Mirror:
                        int period = size * 2;
                        int m = ((coordinate % period) + period) % period;
                        result = m >= size ? period - 1 - m : m;
                        return true;
                    default:
                        result = ((coordinate % size) + size) % size;
                        return true;
                }
            }
        }
    }
}
