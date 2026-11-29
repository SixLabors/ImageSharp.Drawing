// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using SixLabors.ImageSharp.Memory;

namespace SixLabors.ImageSharp.Drawing.Processing;

/// <summary>
/// Provides an implementation of an image brush for painting images within areas.
/// </summary>
/// <typeparam name="TPixel">The pixel format of the source image.</typeparam>
public sealed class ImageBrush<TPixel> : ImageBrush
    where TPixel : unmanaged, IPixel<TPixel>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush{TPixel}"/> class.
    /// </summary>
    /// <param name="image">The source image to draw.</param>
    public ImageBrush(Image<TPixel> image)
        : base(image)
        => this.SourceImage = image;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush{TPixel}"/> class.
    /// </summary>
    /// <param name="image">The source image to draw.</param>
    /// <param name="offset">An offset to apply to the image while drawing the texture.</param>
    public ImageBrush(Image<TPixel> image, Point offset)
        : base(image, offset)
        => this.SourceImage = image;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush{TPixel}"/> class.
    /// </summary>
    /// <param name="image">The source image to draw.</param>
    /// <param name="region">The region of interest within the source image.</param>
    public ImageBrush(Image<TPixel> image, RectangleF region)
        : base(image, region)
        => this.SourceImage = image;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush{TPixel}"/> class.
    /// </summary>
    /// <param name="image">The source image to draw.</param>
    /// <param name="region">The region of interest within the source image.</param>
    /// <param name="offset">An offset to apply to the image while drawing the texture.</param>
    public ImageBrush(Image<TPixel> image, RectangleF region, Point offset)
        : base(image, region, offset)
        => this.SourceImage = image;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush{TPixel}"/> class.
    /// </summary>
    /// <param name="image">The source image to draw.</param>
    /// <param name="wrapX">The wrap mode used when sampling horizontally beyond the source region.</param>
    /// <param name="wrapY">The wrap mode used when sampling vertically beyond the source region.</param>
    public ImageBrush(Image<TPixel> image, WrapMode wrapX, WrapMode wrapY)
        : base(image, wrapX, wrapY)
        => this.SourceImage = image;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush{TPixel}"/> class.
    /// </summary>
    /// <param name="image">The source image to draw.</param>
    /// <param name="offset">An offset to apply to the image while drawing the texture.</param>
    /// <param name="wrapX">The wrap mode used when sampling horizontally beyond the source region.</param>
    /// <param name="wrapY">The wrap mode used when sampling vertically beyond the source region.</param>
    public ImageBrush(Image<TPixel> image, Point offset, WrapMode wrapX, WrapMode wrapY)
        : base(image, offset, wrapX, wrapY)
        => this.SourceImage = image;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush{TPixel}"/> class.
    /// </summary>
    /// <param name="image">The source image to draw.</param>
    /// <param name="region">The region of interest within the source image.</param>
    /// <param name="wrapX">The wrap mode used when sampling horizontally beyond the source region.</param>
    /// <param name="wrapY">The wrap mode used when sampling vertically beyond the source region.</param>
    public ImageBrush(Image<TPixel> image, RectangleF region, WrapMode wrapX, WrapMode wrapY)
        : base(image, region, wrapX, wrapY)
        => this.SourceImage = image;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush{TPixel}"/> class.
    /// </summary>
    /// <param name="image">The source image to draw.</param>
    /// <param name="region">The region of interest within the source image.</param>
    /// <param name="offset">An offset to apply to the image while drawing the texture.</param>
    /// <param name="wrapX">The wrap mode used when sampling horizontally beyond the source region.</param>
    /// <param name="wrapY">The wrap mode used when sampling vertically beyond the source region.</param>
    public ImageBrush(Image<TPixel> image, RectangleF region, Point offset, WrapMode wrapX, WrapMode wrapY)
        : base(image, region, offset, wrapX, wrapY)
        => this.SourceImage = image;

    /// <summary>
    /// Gets the typed source image used by this brush.
    /// </summary>
    public Image<TPixel> SourceImage { get; }

    /// <inheritdoc />
    public override Brush Transform(Matrix4x4 matrix, Rectangle sourceInterest, Rectangle preparedInterest)
    {
        // The texture pixels are not transformed by the matrix; the brush anchors to the
        // interest region origin, so when preparation moves that origin the offset must
        // shift by the same delta to stop the texture visually sliding.
        int offsetX = sourceInterest.X - preparedInterest.X;
        int offsetY = sourceInterest.Y - preparedInterest.Y;
        if (offsetX == 0 && offsetY == 0)
        {
            return this;
        }

        return new ImageBrush<TPixel>(
            this.SourceImage,
            this.SourceRegion,
            new Point(this.Offset.X + offsetX, this.Offset.Y + offsetY),
            this.WrapX,
            this.WrapY);
    }
}

/// <summary>
/// The untyped base class for image brushes, used to support non-generic brush references in drawing contexts.
/// </summary>
public abstract class ImageBrush : Brush
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush"/> class.
    /// </summary>
    /// <param name="image">The source image to draw.</param>
    protected ImageBrush(Image image)
        : this(image, image.Bounds)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush"/> class.
    /// </summary>
    /// <param name="image">The image.</param>
    /// <param name="offset">
    /// An offset to apply to the image while drawing the texture.
    /// </param>
    protected ImageBrush(Image image, Point offset)
        : this(image, image.Bounds, offset)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush"/> class.
    /// </summary>
    /// <param name="image">The image.</param>
    /// <param name="region">
    /// The region of interest.
    /// This overrides any region used to initialize the brush applicator.
    /// </param>
    protected ImageBrush(Image image, RectangleF region)
        : this(image, region, Point.Empty)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush"/> class.
    /// </summary>
    /// <param name="image">The image.</param>
    /// <param name="region">
    /// The region of interest.
    /// This overrides any region used to initialize the brush applicator.
    /// </param>
    /// <param name="offset">
    /// An offset to apply to the image while drawing the texture.
    /// </param>
    protected ImageBrush(Image image, RectangleF region, Point offset)
        : this(image, region, offset, WrapMode.Repeat, WrapMode.Repeat)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush"/> class.
    /// </summary>
    /// <param name="image">The image.</param>
    /// <param name="wrapX">The wrap mode used when sampling horizontally beyond the source region.</param>
    /// <param name="wrapY">The wrap mode used when sampling vertically beyond the source region.</param>
    protected ImageBrush(Image image, WrapMode wrapX, WrapMode wrapY)
        : this(image, image.Bounds, Point.Empty, wrapX, wrapY)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush"/> class.
    /// </summary>
    /// <param name="image">The image.</param>
    /// <param name="offset">An offset to apply to the image while drawing the texture.</param>
    /// <param name="wrapX">The wrap mode used when sampling horizontally beyond the source region.</param>
    /// <param name="wrapY">The wrap mode used when sampling vertically beyond the source region.</param>
    protected ImageBrush(Image image, Point offset, WrapMode wrapX, WrapMode wrapY)
        : this(image, image.Bounds, offset, wrapX, wrapY)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush"/> class.
    /// </summary>
    /// <param name="image">The image.</param>
    /// <param name="region">
    /// The region of interest.
    /// This overrides any region used to initialize the brush applicator.
    /// </param>
    /// <param name="wrapX">The wrap mode used when sampling horizontally beyond the source region.</param>
    /// <param name="wrapY">The wrap mode used when sampling vertically beyond the source region.</param>
    protected ImageBrush(Image image, RectangleF region, WrapMode wrapX, WrapMode wrapY)
        : this(image, region, Point.Empty, wrapX, wrapY)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageBrush"/> class.
    /// </summary>
    /// <param name="image">The image.</param>
    /// <param name="region">
    /// The region of interest.
    /// This overrides any region used to initialize the brush applicator.
    /// </param>
    /// <param name="offset">
    /// An offset to apply to the image while drawing the texture.
    /// </param>
    /// <param name="wrapX">The wrap mode used when sampling horizontally beyond the source region.</param>
    /// <param name="wrapY">The wrap mode used when sampling vertically beyond the source region.</param>
    protected ImageBrush(Image image, RectangleF region, Point offset, WrapMode wrapX, WrapMode wrapY)
    {
        this.UntypedImage = image;
        this.SourceRegion = RectangleF.Intersect(image.Bounds, region);
        this.Offset = offset;
        this.WrapX = wrapX;
        this.WrapY = wrapY;
    }

    /// <summary>
    /// Gets the source image used by this brush.
    /// </summary>
    public Image UntypedImage { get; }

    /// <summary>
    /// Gets the source region within the image.
    /// </summary>
    public RectangleF SourceRegion { get; }

    /// <summary>
    /// Gets the offset applied to the brush origin.
    /// </summary>
    public Point Offset { get; }

    /// <summary>
    /// Gets the wrap mode used when sampling horizontally beyond the <see cref="SourceRegion"/>.
    /// </summary>
    public WrapMode WrapX { get; }

    /// <summary>
    /// Gets the wrap mode used when sampling vertically beyond the <see cref="SourceRegion"/>.
    /// </summary>
    public WrapMode WrapY { get; }

    /// <inheritdoc />
    public override bool Equals(Brush? other)
    {
        if (other is ImageBrush ib)
        {
            return ib.UntypedImage == this.UntypedImage
                && ib.SourceRegion == this.SourceRegion
                && ib.WrapX == this.WrapX
                && ib.WrapY == this.WrapY;
        }

        return false;
    }

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(this.UntypedImage, this.SourceRegion, this.WrapX, this.WrapY);

    /// <inheritdoc />
    public override BrushRenderer<TPixel> CreateRenderer<TPixel>(
        Configuration configuration,
        GraphicsOptions options,
        int canvasWidth,
        RectangleF region)
    {
        if (this.UntypedImage is Image<TPixel> image)
        {
            return new ImageBrushRenderer<TPixel>(
                configuration,
                options,
                canvasWidth,
                image.Frames.RootFrame.PixelBuffer,
                image.Bounds,
                region,
                this.SourceRegion,
                this.Offset,
                this.WrapX,
                this.WrapY);
        }

        // This will never be hit as the brush is always normalized by the drawing canvas
        // but we do it to satisfy the type system.
        ThrowIfInvalidImagePixelFormat();
        return null;
    }

    /// <summary>
    /// Creates the renderer that an <see cref="ImageBrush{TPixel}"/> of an image with the pixels of a buffer, its whole
    /// bounds as the source region, an offset, and <see cref="WrapMode.Repeat"/> on both axes would create, without the
    /// image. The backend writes the processed pixels of an apply barrier back with it.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The configuration instance to use when performing operations.</param>
    /// <param name="options">The graphics options.</param>
    /// <param name="canvasWidth">The canvas width for the current render pass.</param>
    /// <param name="pixels">The source pixels. The buffer must stay alive while the renderer is used.</param>
    /// <param name="region">The region of the target that the brush draws to.</param>
    /// <param name="offset">An offset to apply to the texture while drawing.</param>
    /// <returns>The renderer.</returns>
    internal static BrushRenderer<TPixel> CreateRenderer<TPixel>(
        Configuration configuration,
        GraphicsOptions options,
        int canvasWidth,
        Buffer2D<TPixel> pixels,
        RectangleF region,
        Point offset)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Rectangle bounds = new(0, 0, pixels.Width, pixels.Height);
        return new ImageBrushRenderer<TPixel>(
            configuration,
            options,
            canvasWidth,
            pixels,
            bounds,
            region,
            bounds,
            offset,
            WrapMode.Repeat,
            WrapMode.Repeat);
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowIfInvalidImagePixelFormat()
        => throw new UnreachableException("The pixel format of the image is not supported by this brush renderer");

    /// <summary>
    /// The image brush applicator.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    private sealed class ImageBrushRenderer<TPixel> : BrushRenderer<TPixel>
        where TPixel : unmanaged, IPixel<TPixel>
    {
        /// <summary>
        /// The bit pattern of a coverage value of exactly one. Comparing the bits finds full coverage
        /// with the vectorized integer search of the runtime.
        /// </summary>
        private const int FullCoverageBits = 0x3F800000;

        /// <summary>
        /// The shortest row for which the renderer looks for full-coverage runs. Shorter rows go to the
        /// blender whole, because the search and the extra blender calls would cost more than they save.
        /// </summary>
        private const int MinimumSplitLength = 32;

        /// <summary>
        /// The shortest run of full coverage that the renderer copies directly.
        /// </summary>
        private const int MinimumCopyLength = 16;

        /// <summary>
        /// The number of pixels that the vector loops of <see cref="PixelBlender{TPixel}"/> process together.
        /// See <see cref="ApplySplit"/> for why the renderer must split rows at multiples of it.
        /// </summary>
        private static readonly int BlendGroup = Vector512.IsHardwareAccelerated ? 4 : Vector256.IsHardwareAccelerated ? 2 : 1;

        /// <summary>
        /// Whether <typeparamref name="TPixel"/> stores each color channel as an unsigned integer of 8 bits with straight
        /// alpha or no alpha, which the proof in <see cref="ApplySplit"/> needs.
        /// </summary>
        private static readonly bool Is8BitStraightAlphaFormat =
            typeof(TPixel) == typeof(Rgba32)
            || typeof(TPixel) == typeof(Bgra32)
            || typeof(TPixel) == typeof(Argb32)
            || typeof(TPixel) == typeof(Abgr32)
            || typeof(TPixel) == typeof(Rgb24)
            || typeof(TPixel) == typeof(Bgr24);

        /// <summary>
        /// The pixel of zeros, which source composition at full coverage writes for a transparent source pixel.
        /// </summary>
        private static readonly TPixel TransparentPixel = TPixel.FromScaledVector4(Vector4.Zero);

        /// <summary>
        /// The pixels of the source image.
        /// </summary>
        private readonly Buffer2D<TPixel> sourcePixels;

        /// <summary>
        /// Whether the renderer copies the source pixels of full-coverage runs instead of blending them; see
        /// <see cref="ApplySplit"/>.
        /// </summary>
        private readonly bool copyFullCoverage;

        /// <summary>
        /// The region of the source image we will be using to draw from.
        /// </summary>
        private readonly Rectangle sourceRegion;

        /// <summary>
        /// The wrap mode applied horizontally when sampling beyond the source region.
        /// </summary>
        private readonly WrapMode wrapX;

        /// <summary>
        /// The wrap mode applied vertically when sampling beyond the source region.
        /// </summary>
        private readonly WrapMode wrapY;

        /// <summary>
        /// The Y offset.
        /// </summary>
        private readonly int offsetY;

        /// <summary>
        /// The X offset.
        /// </summary>
        private readonly int offsetX;

        /// <summary>
        /// Initializes a new instance of the <see cref="ImageBrushRenderer{TPixel}"/> class.
        /// </summary>
        /// <param name="configuration">The configuration instance to use when performing operations.</param>
        /// <param name="options">The graphics options.</param>
        /// <param name="canvasWidth">The canvas width for the current render pass.</param>
        /// <param name="sourcePixels">The pixels of the source image.</param>
        /// <param name="sourceBounds">The bounds of the source image.</param>
        /// <param name="targetRegion">The region of the target image we will be drawing to.</param>
        /// <param name="sourceRegion">The region of the source image we will be using to source pixels to draw from.</param>
        /// <param name="offset">An offset to apply to the texture while drawing.</param>
        /// <param name="wrapX">The horizontal wrap mode.</param>
        /// <param name="wrapY">The vertical wrap mode.</param>
        public ImageBrushRenderer(
            Configuration configuration,
            GraphicsOptions options,
            int canvasWidth,
            Buffer2D<TPixel> sourcePixels,
            Rectangle sourceBounds,
            RectangleF targetRegion,
            RectangleF sourceRegion,
            Point offset,
            WrapMode wrapX,
            WrapMode wrapY)
            : base(configuration, options, canvasWidth)
        {
            this.sourcePixels = sourcePixels;
            this.sourceRegion = Rectangle.Intersect(sourceBounds, (Rectangle)sourceRegion);
            this.wrapX = wrapX;
            this.wrapY = wrapY;

            this.offsetY = (int)MathF.Floor(targetRegion.Top) + offset.Y;
            this.offsetX = (int)MathF.Floor(targetRegion.Left) + offset.X;

            // Normal source composition at full opacity is the write-back of an apply barrier, and of any image drawn
            // with Src. The blender is compared with the shared instance, as the solid brush does.
            this.copyFullCoverage = Is8BitStraightAlphaFormat
                && options.BlendPercentage == 1F
                && ReferenceEquals(this.Blender, PixelBlenders<TPixel>.NormalSrc);
        }

        /// <summary>
        /// Gets the texture pixel for the given device coordinate after applying the
        /// brush origin offset and the per-axis wrap modes.
        /// </summary>
        /// <param name="x">The x-coordinate of the pixel in device space.</param>
        /// <param name="y">The y-coordinate of the pixel in device space.</param>
        /// <returns>The sampled pixel, or transparent when outside an unwrapped region.</returns>
        internal TPixel this[int x, int y]
        {
            get
            {
                if (TryWrap(x - this.offsetX, this.sourceRegion.Width, this.sourceRegion.X, this.wrapX, out int srcX)
                    && TryWrap(y - this.offsetY, this.sourceRegion.Height, this.sourceRegion.Y, this.wrapY, out int srcY))
                {
                    return this.sourcePixels[srcX, srcY];
                }

                // None wrap mode outside the source region samples as transparent.
                return default;
            }
        }

        /// <inheritdoc />
        public override void Apply(
            Span<TPixel> destinationRow,
            ReadOnlySpan<float> scanline,
            int x,
            int y,
            BrushWorkspace<TPixel> workspace)
        {
            Span<float> coverageSpan = workspace.GetAmounts(scanline.Length);
            Span<TPixel> overlaySpan = workspace.GetOverlays(scanline.Length);

            int baseX = x - this.offsetX;
            bool rowInRange = TryWrap(y - this.offsetY, this.sourceRegion.Height, this.sourceRegion.Y, this.wrapY, out int sourceY);
            Span<TPixel> sourceRow = rowInRange
                ? this.sourcePixels.DangerousGetRowSpan(sourceY)
                : default;

            if (rowInRange && baseX >= 0 && baseX <= this.sourceRegion.Width - scanline.Length)
            {
                // Every coordinate of the span lies inside the region, where each wrap mode maps a coordinate c to
                // c + regionStart (TryWrap), so the span reads one run of the source row.
                scanline.CopyTo(coverageSpan);
                sourceRow.Slice(baseX + this.sourceRegion.X, scanline.Length).CopyTo(overlaySpan);
            }
            else
            {
                this.GatherWrapped(sourceRow, rowInRange, baseX, scanline, coverageSpan, overlaySpan);
            }

            if (this.copyFullCoverage && destinationRow.Length >= MinimumSplitLength)
            {
                this.ApplySplit(destinationRow, overlaySpan, coverageSpan, workspace);
                return;
            }

            this.Blender.BlendWithCoverage<TPixel>(
                this.Configuration,
                destinationRow,
                destinationRow,
                overlaySpan,
                this.Options.BlendPercentage,
                coverageSpan,
                workspace.GetBlendScratch(scanline.Length, 3));
        }

        /// <summary>
        /// Fills the coverage and the source pixels of a span pixel by pixel, through the wrap modes.
        /// </summary>
        /// <param name="sourceRow">The source row, or an empty span when the row is outside the region.</param>
        /// <param name="rowInRange">Whether the row maps into the source region.</param>
        /// <param name="baseX">The first coordinate of the span relative to the brush origin.</param>
        /// <param name="scanline">The coverage of the span.</param>
        /// <param name="coverageSpan">Receives the coverage, 0 where nothing is sampled.</param>
        /// <param name="overlaySpan">Receives the source pixels.</param>
        private void GatherWrapped(
            Span<TPixel> sourceRow,
            bool rowInRange,
            int baseX,
            ReadOnlySpan<float> scanline,
            Span<float> coverageSpan,
            Span<TPixel> overlaySpan)
        {
            for (int i = 0; i < scanline.Length; i++)
            {
                if (rowInRange && TryWrap(baseX + i, this.sourceRegion.Width, this.sourceRegion.X, this.wrapX, out int sourceX))
                {
                    coverageSpan[i] = scanline[i];
                    overlaySpan[i] = sourceRow[sourceX];
                }
                else
                {
                    // None wrap mode outside the source region: contribute nothing.
                    coverageSpan[i] = 0;
                    overlaySpan[i] = default;
                }
            }
        }

        /// <summary>
        /// Copies the source pixels into the runs of full coverage and blends the rest of the row.
        /// </summary>
        /// <param name="destinationRow">The destination row slice to shade. A blend of the whole row covers this many pixels.</param>
        /// <param name="overlay">The source pixel of each destination pixel, at least as long as <paramref name="destinationRow"/>.</param>
        /// <param name="coverage">The coverage of each destination pixel, at least as long as <paramref name="destinationRow"/>.</param>
        /// <param name="workspace">The worker-local scratch workspace for temporary blending buffers.</param>
        /// <remarks>
        /// <para>
        /// The result is the same as one blend of the whole row, which <see cref="Apply"/> does otherwise, for two
        /// reasons. The renderer takes this path only for normal source composition at amount 1 into a format with 8-bit
        /// channels and straight alpha or no alpha.
        /// </para>
        /// <para>
        /// A pixel of coverage exactly 1 gets the source pixel <c>s</c> when its alpha <c>sA</c> is above 0, and the
        /// pixel of zeros when it is 0, for every backdrop. This is the proof of the solid brush for a clear
        /// (<c>SolidBrush.FullCoverageSolidBrushRenderer.TryGetFullCoveragePixel</c>), applied to each pixel: the overload
        /// of <c>PixelBlender.BlendWithCoverage</c> with a row of source pixels runs the operator and the coverage mix of
        /// the overload with one color, pixel by pixel, in the same loops (ImageSharp 5.0.0-alpha.0.38,
        /// <c>PixelBlenders.BlendWithCoverage</c>), and converts the source row with the same call
        /// (<c>ToUnassociatedScaledVector4</c>). Source composition at amount 1 returns the source; the coverage mix at
        /// coverage 1 gives an alpha within <c>2u</c> of <c>sA</c> and an associated color within <c>3u</c> of
        /// <c>sA * s</c> (<c>u = 2^-24</c>), exactly +0 for <c>sA = 0</c>, and the division gives a color within
        /// <c>5u / sA + u</c> of <c>s</c>, below 7.7e-5 for <c>sA</c> of at least 1/255. Half a level of an 8-bit
        /// channel is 2e-3, so the conversion back returns the channels of <c>s</c>. A three-channel format reads every
        /// pixel as opaque.
        /// </para>
        /// <para>
        /// Every other pixel goes through the same blender loop as in a blend of the whole row: every piece that this
        /// method blends starts at a multiple of <see cref="BlendGroup"/>, each piece but the last has a length that is a
        /// multiple of it, and the last piece, which ends at the end of the row, is at least <see cref="BlendGroup"/>
        /// pixels long or exactly one pixel long. The reasons are those of the split of the solid brush: the vector loop
        /// of the blender covers the first <c>BlendGroup * floor(length / BlendGroup)</c> pixels of a call and can differ
        /// from the scalar loop in the last bit, and a call of 2 or 3 pixels on a machine with 512-bit vectors takes the
        /// 256-bit loop.
        /// </para>
        /// </remarks>
        private void ApplySplit(
            Span<TPixel> destinationRow,
            ReadOnlySpan<TPixel> overlay,
            ReadOnlySpan<float> coverage,
            BrushWorkspace<TPixel> workspace)
        {
            int length = destinationRow.Length;
            int group = BlendGroup;

            // In a blend of the whole row, the pixels before vectorEnd take the vector loop and the rest the scalar loop.
            int remainder = length % group;
            int vectorEnd = length - remainder;

            // A last piece of 2 or 3 pixels would take the 256-bit loop instead of the scalar loop, so then the
            // copies stop one group before vectorEnd and leave that group to the last piece.
            int copyLimit = remainder >= 2 ? vectorEnd - group : vectorEnd;

            ReadOnlySpan<int> coverageBits = MemoryMarshal.Cast<float, int>(coverage[..length]);
            int blendStart = 0;
            int position = 0;
            while (position < copyLimit)
            {
                int runStart = coverageBits[position..copyLimit].IndexOf(FullCoverageBits);
                if (runStart < 0)
                {
                    break;
                }

                runStart += position;
                int runLength = coverageBits[runStart..copyLimit].IndexOfAnyExcept(FullCoverageBits);
                int runEnd = runLength < 0 ? copyLimit : runStart + runLength;
                position = runEnd;

                // Only whole groups are copied, so every blended piece starts at a multiple of the group.
                int copyStart = runStart + ((group - (runStart % group)) % group);
                int copyEnd = runEnd - (runEnd % group);
                if (copyEnd - copyStart < MinimumCopyLength)
                {
                    continue;
                }

                if (copyStart > blendStart)
                {
                    this.BlendPiece(destinationRow, overlay, coverage, blendStart, copyStart, workspace);
                }

                for (int i = copyStart; i < copyEnd; i++)
                {
                    TPixel pixel = overlay[i];
                    destinationRow[i] = IsTransparent(pixel) ? TransparentPixel : pixel;
                }

                blendStart = copyEnd;
            }

            if (blendStart < length)
            {
                this.BlendPiece(destinationRow, overlay, coverage, blendStart, length, workspace);
            }
        }

        /// <summary>
        /// Blends the pixels of a piece of the row with their coverage, as a blend of the whole row does.
        /// </summary>
        /// <param name="destinationRow">The destination row slice.</param>
        /// <param name="overlay">The source pixels of the row.</param>
        /// <param name="coverage">The coverage of the row.</param>
        /// <param name="start">The first pixel of the piece.</param>
        /// <param name="end">The pixel after the last pixel of the piece.</param>
        /// <param name="workspace">The worker-local scratch workspace for temporary blending buffers.</param>
        private void BlendPiece(
            Span<TPixel> destinationRow,
            ReadOnlySpan<TPixel> overlay,
            ReadOnlySpan<float> coverage,
            int start,
            int end,
            BrushWorkspace<TPixel> workspace)
        {
            Span<TPixel> destination = destinationRow[start..end];
            this.Blender.BlendWithCoverage(
                this.Configuration,
                destination,
                destination,
                overlay[start..end],
                this.Options.BlendPercentage,
                coverage[start..end],
                workspace.GetBlendScratch(end - start, 3));
        }

        /// <summary>
        /// Returns whether a pixel of an admitted format has an alpha of 0. The formats without alpha are opaque.
        /// </summary>
        /// <param name="pixel">The pixel.</param>
        /// <returns><see langword="true"/> if the alpha channel is 0.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsTransparent(TPixel pixel)
        {
            if (typeof(TPixel) == typeof(Rgba32))
            {
                return Unsafe.As<TPixel, Rgba32>(ref pixel).A == 0;
            }

            if (typeof(TPixel) == typeof(Bgra32))
            {
                return Unsafe.As<TPixel, Bgra32>(ref pixel).A == 0;
            }

            if (typeof(TPixel) == typeof(Argb32))
            {
                return Unsafe.As<TPixel, Argb32>(ref pixel).A == 0;
            }

            if (typeof(TPixel) == typeof(Abgr32))
            {
                return Unsafe.As<TPixel, Abgr32>(ref pixel).A == 0;
            }

            return false;
        }

        /// <summary>
        /// Maps a target coordinate (relative to the brush origin) to a source coordinate within the
        /// region, applying the per-axis wrap mode. Returns <see langword="false"/> for
        /// <see cref="WrapMode.None"/> when the coordinate falls outside the region.
        /// </summary>
        /// <param name="coordinate">The brush-origin-relative coordinate to map.</param>
        /// <param name="size">The size of the source region along this axis.</param>
        /// <param name="regionStart">The start of the source region along this axis, in source image space.</param>
        /// <param name="mode">The wrap mode to apply along this axis.</param>
        /// <param name="source">Receives the mapped coordinate in source image space.</param>
        /// <returns><see langword="true"/> if the coordinate maps to a source pixel; otherwise <see langword="false"/>.</returns>
        private static bool TryWrap(int coordinate, int size, int regionStart, WrapMode mode, out int source)
        {
            if (size <= 0)
            {
                source = regionStart;
                return false;
            }

            switch (mode)
            {
                case WrapMode.None:
                    if (coordinate < 0 || coordinate >= size)
                    {
                        source = regionStart;
                        return false;
                    }

                    source = coordinate + regionStart;
                    return true;

                case WrapMode.Mirror:
                    // Wrap into a double period using a true (non-negative) modulo, then
                    // reflect the second half so adjacent tiles are mirror images.
                    int period = size * 2;
                    int mirrored = ((coordinate % period) + period) % period;
                    if (mirrored >= size)
                    {
                        mirrored = period - 1 - mirrored;
                    }

                    source = mirrored + regionStart;
                    return true;

                case WrapMode.Clamp:
                    source = Math.Clamp(coordinate, 0, size - 1) + regionStart;
                    return true;

                default: // Repeat
                    // True modulo so negative coordinates tile correctly.
                    source = (((coordinate % size) + size) % size) + regionStart;
                    return true;
            }
        }
    }
}
