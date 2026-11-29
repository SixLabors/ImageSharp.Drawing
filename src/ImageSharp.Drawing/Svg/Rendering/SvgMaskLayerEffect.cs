// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;
using SixLabors.ImageSharp.Advanced;
using SixLabors.ImageSharp.ColorProfiles.Companding;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Memory;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// The layer effect of a luminance mask: it writes the luminance of each pixel, times its alpha, into the alpha channel.
/// The mask layer then composites with <see cref="PixelAlphaCompositionMode.DestIn"/>, which keeps the layer below only
/// where the mask has coverage.
/// </summary>
/// <remarks>
/// <para>
/// CSS Masking defines the coverage of a luminance mask as <c>(0.2125 R + 0.7154 G + 0.0721 B) × A</c> on straight
/// (not premultiplied) color values. The product with alpha is not linear in straight values, so a
/// <see cref="ColorMatrixLayerEffect"/>, which transforms straight values, cannot express it.
/// </para>
/// <para>
/// The canvas runs the effect on a copy of the layer region when the layer closes, before the layer composites, and
/// writes the result back in place. The effect changes only alpha; DestIn ignores the color channels. The effects are
/// immutable and shared, so a render allocates no effect.
/// </para>
/// </remarks>
internal sealed class SvgMaskLayerEffect : LayerEffect
{
    /// <summary>
    /// The luminance coefficient of red.
    /// </summary>
    private const float RedCoefficient = 0.2125F;

    /// <summary>
    /// The luminance coefficient of green.
    /// </summary>
    private const float GreenCoefficient = 0.7154F;

    /// <summary>
    /// The luminance coefficient of blue.
    /// </summary>
    private const float BlueCoefficient = 0.0721F;

    /// <summary>
    /// Whether the effect works on linear-light values.
    /// </summary>
    private readonly bool linear;

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgMaskLayerEffect"/> class.
    /// </summary>
    /// <param name="operation">The operation that implements the effect.</param>
    /// <param name="linear">Whether the operation expands the sRGB transfer function before it computes the luminance.</param>
    private SvgMaskLayerEffect(Action<IImageProcessingContext> operation, bool linear)
        : base(operation)
        => this.linear = linear;

    /// <summary>
    /// Gets the effect for luminance on sRGB values, the default of <c>mask-type: luminance</c>.
    /// </summary>
    /// <remarks>
    /// The rows convert with unassociated alpha, which <see cref="LuminanceToAlpha"/> needs. For a pixel format that stores
    /// straight alpha this is its native representation, so the modifier changes nothing for such a format.
    /// </remarks>
    public static SvgMaskLayerEffect Luminance { get; }
        = new(static context => context.ProcessPixelRowsAsVector4(LuminanceToAlpha, PixelConversionModifiers.UnPremultiply), false);

    /// <summary>
    /// Gets the effect for luminance on linear-light values, for <c>color-interpolation: linearRGB</c> on the mask. The
    /// conversion expands the sRGB transfer function before the operation sees the values.
    /// </summary>
    public static SvgMaskLayerEffect LinearLuminance { get; }
        = new(
            static context => context.ProcessPixelRowsAsVector4(
                LuminanceToAlpha,
                PixelConversionModifiers.SRgbCompand | PixelConversionModifiers.UnPremultiply),
            true);

    /// <inheritdoc/>
    internal override bool ProcessesRows => true;

    /// <inheritdoc/>
    public override int Reach => 0;

    /// <inheritdoc/>
    public override GraphicsOptions? WriteBackOptions => null;

    /// <inheritdoc/>
    public override Point WriteBackOffset => default;

    /// <inheritdoc/>
    public override bool IsPassThrough => false;

    /// <summary>
    /// Returns the effect for a mask mode.
    /// </summary>
    /// <param name="mode">The mask mode.</param>
    /// <returns>The effect, or <see langword="null"/> for <see cref="SvgMaskMode.Alpha"/>, which uses the alpha as it is.</returns>
    public static SvgMaskLayerEffect? Get(SvgMaskMode mode)
        => mode switch
        {
            SvgMaskMode.Luminance => Luminance,
            SvgMaskMode.LinearLuminance => LinearLuminance,
            _ => null
        };

    /// <summary>
    /// Runs the effect on the pixels of a layer snapshot in place, with the arithmetic of the operation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The operation runs <c>ProcessPixelRowsAsVector4</c> over the whole image of the snapshot. Its processor in ImageSharp
    /// 5.0.0-alpha.0.38 (<c>PixelRowDelegateProcessor</c>) iterates the rows with <see cref="ParallelRowIterator"/> and
    /// a <see cref="Vector4"/> buffer of the image width per task, and for each row, with the modifiers of this effect
    /// (<see cref="PixelConversionModifiers.UnPremultiply"/>, and <see cref="PixelConversionModifiers.SRgbCompand"/> for
    /// <see cref="LinearLuminance"/>, without <see cref="PixelConversionModifiers.Scale"/>), calls
    /// <see cref="PixelOperations{TPixel}.ToUnassociatedVector4(Configuration, ReadOnlySpan{TPixel}, Span{Vector4})"/>
    /// on the whole row, then <see cref="SRgbCompanding.Expand(Span{Vector4})"/> when companding, the row operation,
    /// then <see cref="SRgbCompanding.Compress(Span{Vector4})"/> when companding, and
    /// <see cref="PixelOperations{TPixel}.FromUnassociatedVector4Destructive(Configuration, Span{Vector4}, Span{TPixel})"/>
    /// on the whole row. With the unpremultiply modifier the vectors are never associated, so it premultiplies nothing.
    /// </para>
    /// <para>
    /// This method makes the same calls on the same rows of the same width, from the same first column, with the same
    /// row iterator, so every pixel gets the same value. The rows are independent of each other, so the order of the rows
    /// and their split over threads do not change a pixel.
    /// </para>
    /// </remarks>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The configuration of the render.</param>
    /// <param name="pixels">The snapshot.</param>
    internal override void ProcessRows<TPixel>(Configuration configuration, Buffer2D<TPixel> pixels)
    {
        RowOperation<TPixel> operation = new(configuration, pixels, this.linear);
        ParallelRowIterator.IterateRows<RowOperation<TPixel>, Vector4>(
            configuration,
            new Rectangle(0, 0, pixels.Width, pixels.Height),
            in operation);
    }

    /// <summary>
    /// Replaces the alpha of each pixel of a row with its luminance times its alpha.
    /// </summary>
    /// <param name="row">The pixels as straight RGBA values in the range 0 to 1.</param>
    private static void LuminanceToAlpha(Span<Vector4> row)
    {
        for (int i = 0; i < row.Length; i++)
        {
            ref Vector4 pixel = ref row[i];
            pixel.W *= (RedCoefficient * pixel.X) + (GreenCoefficient * pixel.Y) + (BlueCoefficient * pixel.Z);
        }
    }

    /// <summary>
    /// The row operation of <see cref="ProcessRows{TPixel}"/>.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    private readonly struct RowOperation<TPixel> : IRowOperation<Vector4>
        where TPixel : unmanaged, IPixel<TPixel>
    {
        private readonly Configuration configuration;
        private readonly Buffer2D<TPixel> pixels;
        private readonly bool linear;

        /// <summary>
        /// Initializes a new instance of the <see cref="RowOperation{TPixel}"/> struct.
        /// </summary>
        /// <param name="configuration">The configuration of the render.</param>
        /// <param name="pixels">The snapshot.</param>
        /// <param name="linear">Whether the luminance is computed on linear-light values.</param>
        public RowOperation(Configuration configuration, Buffer2D<TPixel> pixels, bool linear)
        {
            this.configuration = configuration;
            this.pixels = pixels;
            this.linear = linear;
        }

        /// <inheritdoc/>
        public int GetRequiredBufferLength(Rectangle bounds) => bounds.Width;

        /// <inheritdoc/>
        public void Invoke(int y, Span<Vector4> span)
        {
            Span<TPixel> row = this.pixels.DangerousGetRowSpan(y)[..span.Length];
            PixelOperations<TPixel>.Instance.ToUnassociatedVector4(this.configuration, row, span);
            if (this.linear)
            {
                SRgbCompanding.Expand(span);
            }

            LuminanceToAlpha(span);
            if (this.linear)
            {
                SRgbCompanding.Compress(span);
            }

            PixelOperations<TPixel>.Instance.FromUnassociatedVector4Destructive(this.configuration, span, row);
        }
    }
}
