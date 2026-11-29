// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace SixLabors.ImageSharp.Drawing.Processing;

/// <summary>
/// Provides an implementation of a solid brush for painting solid color areas.
/// </summary>
public sealed class SolidBrush : Brush
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SolidBrush"/> class.
    /// </summary>
    /// <param name="color">The color.</param>
    public SolidBrush(Color color) => this.Color = color;

    /// <summary>
    /// Gets the color.
    /// </summary>
    public Color Color { get; }

    /// <inheritdoc />
    public override BrushRenderer<TPixel> CreateRenderer<TPixel>(
        Configuration configuration,
        GraphicsOptions options,
        int canvasWidth,
        RectangleF region)
    {
        TPixel color = this.Color.ToPixel<TPixel>();
        if (FullCoverageSolidBrushRenderer<TPixel>.TryGetFullCoveragePixel(options, color, out TPixel fullCoveragePixel))
        {
            return new FullCoverageSolidBrushRenderer<TPixel>(configuration, options, canvasWidth, color, fullCoveragePixel);
        }

        return new SolidBrushRenderer<TPixel>(configuration, options, canvasWidth, color);
    }

    /// <inheritdoc/>
    public override bool Equals(Brush? other)
    {
        if (other is SolidBrush sb)
        {
            return sb.Color.Equals(this.Color);
        }

        return false;
    }

    /// <inheritdoc/>
    public override int GetHashCode() => this.Color.GetHashCode();

    /// <summary>
    /// The solid brush applicator.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    private class SolidBrushRenderer<TPixel> : BrushRenderer<TPixel>
        where TPixel : unmanaged, IPixel<TPixel>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SolidBrushRenderer{TPixel}"/> class.
        /// </summary>
        /// <param name="configuration">The configuration instance to use when performing operations.</param>
        /// <param name="options">The graphics options.</param>
        /// <param name="canvasWidth">The canvas width for the current render pass.</param>
        /// <param name="color">The color.</param>
        public SolidBrushRenderer(
            Configuration configuration,
            GraphicsOptions options,
            int canvasWidth,
            TPixel color)
            : base(configuration, options, canvasWidth)
            => this.Color = color;

        /// <summary>
        /// Gets the color.
        /// </summary>
        protected TPixel Color { get; }

        /// <inheritdoc />
        public override void Apply(
            Span<TPixel> destinationRow,
            ReadOnlySpan<float> scanline,
            int x,
            int y,
            BrushWorkspace<TPixel> workspace)
        {
            // Constrain the spans to each other
            if (destinationRow.Length > scanline.Length)
            {
                destinationRow = destinationRow[..scanline.Length];
            }
            else
            {
                scanline = scanline[..destinationRow.Length];
            }

            this.Blend(destinationRow, scanline, workspace);
        }

        /// <summary>
        /// Blends the color into a row slice with the coverage of each pixel.
        /// </summary>
        /// <param name="destinationRow">The destination row slice to shade.</param>
        /// <param name="scanline">The coverage values, of the same length as <paramref name="destinationRow"/>.</param>
        /// <param name="workspace">The worker-local scratch workspace for temporary blending buffers.</param>
        protected void Blend(Span<TPixel> destinationRow, ReadOnlySpan<float> scanline, BrushWorkspace<TPixel> workspace)

            // The single-color overlay overload only needs two Vector4 scratch rows,
            // unlike the per-pixel overlay path which needs three.
            => this.Blender.BlendWithCoverage(
                this.Configuration,
                destinationRow,
                destinationRow,
                this.Color,
                this.Options.BlendPercentage,
                scanline,
                workspace.GetBlendScratch(scanline.Length, 2));
    }

    /// <summary>
    /// The solid brush applicator for a color whose blend at full coverage gives one known pixel: an opaque color
    /// drawn with normal source-over blending, or any color drawn with normal source composition (the composition of a
    /// clear), at full opacity. It writes that pixel into runs of full coverage and blends only the other pixels.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    private sealed class FullCoverageSolidBrushRenderer<TPixel> : SolidBrushRenderer<TPixel>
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
        /// The shortest run of full coverage that the renderer writes directly.
        /// </summary>
        private const int MinimumFillLength = 16;

        /// <summary>
        /// The number of pixels that the vector loops of <see cref="PixelBlender{TPixel}"/> process together.
        /// See <see cref="ApplySplit"/> for why the renderer must split rows at multiples of it.
        /// </summary>
        private static readonly int BlendGroup = Vector512.IsHardwareAccelerated ? 4 : Vector256.IsHardwareAccelerated ? 2 : 1;

        /// <summary>
        /// Whether <typeparamref name="TPixel"/> stores each color channel as an unsigned integer of 8 bits
        /// with straight alpha or no alpha, which the proof for translucent colors in <see cref="TryGetFullCoveragePixel"/> needs.
        /// </summary>
        private static readonly bool Is8BitStraightAlphaFormat =
            typeof(TPixel) == typeof(Rgba32)
            || typeof(TPixel) == typeof(Bgra32)
            || typeof(TPixel) == typeof(Argb32)
            || typeof(TPixel) == typeof(Abgr32)
            || typeof(TPixel) == typeof(Rgb24)
            || typeof(TPixel) == typeof(Bgr24);

        /// <summary>
        /// Whether <typeparamref name="TPixel"/> stores each color channel as an unsigned integer of 8 or 16 bits
        /// with straight alpha or no alpha, which the proof in <see cref="ApplySplit"/> needs.
        /// </summary>
        private static readonly bool IsQuantizedStraightAlphaFormat =
            Is8BitStraightAlphaFormat
            || typeof(TPixel) == typeof(Rgba64)
            || typeof(TPixel) == typeof(Rgb48);

        /// <summary>
        /// The smallest coverage over a transparent backdrop that <see cref="TryBlendOpaqueRgba32"/> blends itself. Above
        /// it, the product of a color channel of at least 1/255 and the coverage is a normal float, which the error bound
        /// of that method needs; a smaller positive coverage sends the row to the blender.
        /// </summary>
        private const float MinimumTransparentBackdropCoverage = 1E-30F;

        /// <summary>
        /// Whether <see cref="TryBlendOpaqueRgba32"/> can apply to <typeparamref name="TPixel"/> on this machine: the pixel
        /// format is <see cref="Rgba32"/>, and the processor fuses multiply-adds, so that the fused multiply-add of that
        /// method is the operation that the coverage mix of the blender performs in every loop
        /// (<c>MultiplyAddEstimate</c> fuses when the hardware supports it).
        /// </summary>
        private static readonly bool CanBlendOpaqueRgba32 = typeof(TPixel) == typeof(Rgba32) && Fma.IsSupported;

        /// <summary>
        /// The pixel that a full-coverage pixel takes; see <see cref="TryGetFullCoveragePixel"/>.
        /// </summary>
        private readonly TPixel fullCoveragePixel;

        /// <summary>
        /// Whether the renderer blends partly covered pixels with <see cref="TryBlendOpaqueRgba32"/>: an opaque color under
        /// normal source-over blending into <see cref="Rgba32"/> (the amount is 1, see <see cref="TryGetFullCoveragePixel"/>).
        /// </summary>
        private readonly bool blendsOpaqueRgba32;

        /// <summary>
        /// Initializes a new instance of the <see cref="FullCoverageSolidBrushRenderer{TPixel}"/> class.
        /// </summary>
        /// <param name="configuration">The configuration instance to use when performing operations.</param>
        /// <param name="options">The graphics options, for which <see cref="TryGetFullCoveragePixel"/> is true.</param>
        /// <param name="canvasWidth">The canvas width for the current render pass.</param>
        /// <param name="color">The color.</param>
        /// <param name="fullCoveragePixel">The pixel that <see cref="TryGetFullCoveragePixel"/> returned for the color.</param>
        public FullCoverageSolidBrushRenderer(
            Configuration configuration,
            GraphicsOptions options,
            int canvasWidth,
            TPixel color,
            TPixel fullCoveragePixel)
            : base(configuration, options, canvasWidth, color)
        {
            this.fullCoveragePixel = fullCoveragePixel;

            // The blender converts the color with this call; its alpha must be exactly 1.
            this.blendsOpaqueRgba32 = CanBlendOpaqueRgba32
                && ReferenceEquals(this.Blender, PixelBlenders<TPixel>.NormalSrcOver)
                && color.ToUnassociatedScaledVector4().W == 1F;
        }

        /// <summary>
        /// Gets the pixel that the blender gives a full-coverage pixel under these options for every backdrop, when
        /// the proof below holds, so that this renderer gives the same pixels as <see cref="SolidBrushRenderer{TPixel}"/>.
        /// </summary>
        /// <param name="options">The graphics options.</param>
        /// <param name="color">The color.</param>
        /// <param name="pixel">The pixel of full coverage: the color itself, or for a transparent color under source composition, the transparent pixel of zeros.</param>
        /// <returns><see langword="true"/> when the proof holds.</returns>
        /// <remarks>
        /// <para>
        /// The blender is compared with the shared instances that <see cref="PixelBlenders{TPixel}"/> returns for normal
        /// source-over and normal source composition. For the admitted formats, which store straight alpha, these are the
        /// straight-alpha blenders of ImageSharp 5.0.0-alpha.0.38 (<c>DefaultPixelBlenders</c>); a format with associated
        /// alpha gets other instances and is not admitted. Both compose the straight (unassociated) color <c>s</c> with alpha <c>sA</c> over the backdrop
        /// <c>b</c> with alpha <c>bA</c>, then mix the result <c>r</c> with the backdrop by the coverage in associated form:
        /// <c>(rA * r - bA * b) * coverage + bA * b</c> for the color and <c>(rA - bA) * coverage + bA</c> for the alpha,
        /// and divide the color by the alpha unless the alpha is 0. With coverage exactly 1 the mix returns
        /// <c>rA * r</c> and <c>rA</c> in exact arithmetic.
        /// </para>
        /// <para>
        /// Source-over with an opaque color: <c>r</c> is the color with alpha 1; see <see cref="ApplySplit"/>.
        /// </para>
        /// <para>
        /// Source composition at amount 1 returns the source unchanged (its alpha times 1), so <c>r = s</c>. In single
        /// precision, with unit roundoff <c>u = 2^-24</c> and all values in 0 to 1, the associated color <c>sA * s</c>
        /// rounds once (error at most <c>u</c>), the difference with the associated backdrop rounds once (at most
        /// <c>u</c>), and adding the backdrop back rounds once (at most <c>u</c> again), so the mixed alpha is within
        /// <c>2u</c> of <c>sA</c> and the mixed color within <c>3u</c> of <c>sA * s</c>. This holds with and without
        /// fused multiply-add, because the multiply by coverage 1 is exact.
        /// </para>
        /// <list type="bullet">
        /// <item><description>
        /// <c>sA = 0</c>: the associated color is 0 exactly, the difference is <c>-bA * b</c> exactly, and adding
        /// <c>bA * b</c> back gives +0 exactly. The alpha is 0, so the color is not divided and stays 0. The blender
        /// writes the pixel of zeros for every backdrop and every color channel of the brush.
        /// </description></item>
        /// <item><description>
        /// <c>sA &gt; 0</c>: the division gives a color within <c>5u / sA + u</c> of <c>s</c>. For <c>sA = 1</c> that is
        /// below 4e-7; for an 8-bit format <c>sA</c> is at least 1/255 and the bound is below 7.7e-5. Half a level
        /// is 7.6e-6 for 16 bits and 2e-3 for 8 bits, so the conversion back rounds each channel to the channel of
        /// the color, and the alpha (within <c>2u</c>) to the alpha of the color. A translucent color in a 16-bit
        /// format is not admitted: for a small alpha the bound exceeds half a level.
        /// </description></item>
        /// </list>
        /// </remarks>
        public static bool TryGetFullCoveragePixel(GraphicsOptions options, TPixel color, out TPixel pixel)
        {
            pixel = color;
            if (!IsQuantizedStraightAlphaFormat || options.BlendPercentage != 1F)
            {
                return false;
            }

            PixelBlender<TPixel> blender = PixelBlenders<TPixel>.GetPixelBlender(options);

            // The blender converts the brush color with this call, so the alpha tests see its value.
            float alpha = color.ToUnassociatedScaledVector4().W;
            if (ReferenceEquals(blender, PixelBlenders<TPixel>.NormalSrcOver))
            {
                return alpha == 1F;
            }

            if (!ReferenceEquals(blender, PixelBlenders<TPixel>.NormalSrc))
            {
                return false;
            }

            if (alpha == 0F)
            {
                // Every channel of the admitted formats stores 0 for a zero vector.
                pixel = TPixel.FromScaledVector4(Vector4.Zero);
                return true;
            }

            return alpha == 1F || Is8BitStraightAlphaFormat;
        }

        /// <inheritdoc />
        public override void Apply(
            Span<TPixel> destinationRow,
            ReadOnlySpan<float> scanline,
            int x,
            int y,
            BrushWorkspace<TPixel> workspace)
        {
            // Constrain the spans to each other
            if (destinationRow.Length > scanline.Length)
            {
                destinationRow = destinationRow[..scanline.Length];
            }
            else
            {
                scanline = scanline[..destinationRow.Length];
            }

            if (scanline.Length >= MinimumSplitLength)
            {
                this.ApplySplit(destinationRow, scanline, workspace);
                return;
            }

            this.BlendPartial(destinationRow, scanline, workspace);
        }

        /// <summary>
        /// Blends the color into a row slice: with <see cref="TryBlendOpaqueRgba32"/> when the renderer and the row allow
        /// it, otherwise with the blender.
        /// </summary>
        /// <param name="destinationRow">The destination row slice to shade.</param>
        /// <param name="scanline">The coverage values, of the same length as <paramref name="destinationRow"/>.</param>
        /// <param name="workspace">The worker-local scratch workspace for temporary blending buffers.</param>
        private void BlendPartial(Span<TPixel> destinationRow, ReadOnlySpan<float> scanline, BrushWorkspace<TPixel> workspace)
        {
            if (this.blendsOpaqueRgba32
                && TryBlendOpaqueRgba32(
                    MemoryMarshal.Cast<TPixel, Rgba32>(destinationRow),
                    scanline,
                    Unsafe.As<TPixel, Rgba32>(ref Unsafe.AsRef(in this.fullCoveragePixel))))
            {
                return;
            }

            this.Blend(destinationRow, scanline, workspace);
        }

        /// <summary>
        /// Blends an opaque color into a row of <see cref="Rgba32"/> pixels with the coverage of each pixel, when every
        /// pixel of the row is opaque or transparent, and gives the bytes of the blender of normal source-over at amount 1.
        /// </summary>
        /// <param name="destination">The destination row.</param>
        /// <param name="coverage">The coverage values, of the same length as <paramref name="destination"/>.</param>
        /// <param name="color">The opaque color; for this renderer the full-coverage pixel is the color.</param>
        /// <returns>
        /// <see langword="true"/> when the row was blended; <see langword="false"/>, with the row unchanged, when a pixel
        /// has an alpha other than 0 and 255, or a transparent pixel has a positive coverage below
        /// <see cref="MinimumTransparentBackdropCoverage"/>.
        /// </returns>
        /// <remarks>
        /// <para>
        /// The blender (<c>PixelBlenders.BlendWithCoverage</c> with the straight-alpha <c>NormalSrcOver</c> operator of
        /// ImageSharp 5.0.0-alpha.0.38) converts each channel to <c>byte / 255</c>, composes the color <c>s</c> with alpha
        /// 1 over the backdrop <c>b</c> with alpha <c>bA</c> (<c>PorterDuffFunctions.Over</c>), mixes the result <c>r</c>
        /// with the backdrop by the coverage <c>c</c> (clamped to [0, 1], NaN to 0) in associated form
        /// (<c>fma(rA * r - bA * b, c, bA * b)</c> per lane, fused in every loop on a processor with fused multiply-add),
        /// divides the color lanes by the mixed alpha unless it is 0, and writes each lane as
        /// <c>(byte)(clamp(x, 0, 1) * 255 + 0.5)</c>. Each pixel uses only its own four lanes, so a row can be blended
        /// pixel by pixel. The two backdrops that this method admits reduce the equations without rounding, the same way
        /// in the vector loops and the scalar loop, so the loop that a pixel would take in the blender does not matter.
        /// </para>
        /// <para>
        /// Opaque backdrop (<c>bA = 1</c>): the weights of <c>Over</c> are <c>sA * bA = 1</c>, <c>bA - 1 = 0</c>, and
        /// <c>sA - 1 = 0</c>, its color is <c>b * 0 + s * 0 + s * 1 = s</c> exactly (with or without fusing), and its alpha
        /// <c>0 + 1 = 1</c>, so the division by alpha is a division by 1. The associated forms are <c>s * 1 = s</c> and
        /// <c>b * 1 = b</c>, the mixed alpha is <c>fma(1 - 1, c, 1) = 1</c>, and the mixed color lane is
        /// <c>fma(s - b, c, b)</c>, the expression below, divided by 1. The alpha lane computes the same expression with
        /// <c>s = b = 1</c>, which gives 1 and the byte 255.
        /// </para>
        /// <para>
        /// Transparent backdrop (<c>bA = 0</c>, any color channels): the weights are 0, 0, and 1, so <c>r = s</c> with
        /// alpha 1; the associated backdrop is the zero vector, the mixed alpha is <c>fma(1, c, 0) = c</c>, and the mixed
        /// color lane is <c>round(s * c)</c>. For <c>c = 0</c> the color is not divided and every lane is 0, which gives
        /// the pixel of zeros. For <c>c &gt; 0</c> the alpha byte is the conversion of <c>c</c>, and the color lane is
        /// <c>q = round(round(s * c) / c)</c>. With <c>s = round(k / 255)</c> for the byte <c>k</c> of the color and
        /// <c>s * c</c> a normal float (<see cref="MinimumTransparentBackdropCoverage"/>), each rounding has a relative
        /// error of at most <c>2^-24</c>, so <c>|q - k / 255| &lt; 2^-22</c> and <c>255 * q</c> is within <c>1e-4</c> of
        /// <c>k</c>; the conversion gives <c>k</c>. For <c>k = 0</c>, <c>q = 0</c> exactly.
        /// </para>
        /// <para>
        /// The conversions are the same operations: <c>byte / 255</c> is a correctly rounded division in the blender and
        /// here, and the conversion back clamps, scales by 255, adds one half, and truncates, which the scalar conversion of
        /// the blender gives for every float as well.
        /// </para>
        /// </remarks>
        private static bool TryBlendOpaqueRgba32(Span<Rgba32> destination, ReadOnlySpan<float> coverage, Rgba32 color)
        {
            // Check the whole row first, so that a row that the blender must take stays unchanged.
            for (int i = 0; i < destination.Length; i++)
            {
                byte alpha = destination[i].A;
                if (alpha == byte.MaxValue)
                {
                    continue;
                }

                if (alpha != 0)
                {
                    return false;
                }

                float c = coverage[i];
                if (c > 0F && c < MinimumTransparentBackdropCoverage)
                {
                    return false;
                }
            }

            // The color as the blender converts it: (R, G, B, A) / 255 in lanes 0 to 3, the memory order of Rgba32.
            Vector128<float> source = color.ToUnassociatedScaledVector4().AsVector128();
            Vector128<float> maximum = Vector128.Create(255F);
            Vector128<float> half = Vector128.Create(.5F);
            for (int i = 0; i < destination.Length; i++)
            {
                // The clamp of the blender: NaN to 0, values in [0, 1] keep their bits.
                float c = coverage[i];
                c = c >= 0F ? c : 0F;
                c = c > 1F ? 1F : c;

                ref Rgba32 pixel = ref destination[i];
                if (pixel.A == 0)
                {
                    pixel = c > 0F ? new Rgba32(color.R, color.G, color.B, (byte)(int)((c * 255F) + .5F)) : default;
                    continue;
                }

                // The four bytes widen to four int lanes, which convert exactly to float and divide by 255.
                Vector128<byte> bytes = Vector128.CreateScalarUnsafe(Unsafe.As<Rgba32, uint>(ref pixel)).AsByte();
                Vector128<float> backdrop = Vector128.ConvertToSingle(Vector128.WidenLower(Vector128.WidenLower(bytes)).AsInt32()) / maximum;
                Vector128<float> mixed = Fma.MultiplyAdd(source - backdrop, Vector128.Create(c), backdrop);
                mixed = Vector128.Min(Vector128.Max(mixed, Vector128<float>.Zero), Vector128<float>.One);
                Vector128<uint> levels = Vector128.ConvertToInt32((mixed * maximum) + half).AsUInt32();
                Vector128<ushort> narrow = Vector128.Narrow(levels, levels);
                Unsafe.As<Rgba32, uint>(ref pixel) = Vector128.Narrow(narrow, narrow).AsUInt32().ToScalar();
            }

            return true;
        }

        /// <summary>
        /// Writes the full-coverage pixel into the runs of full coverage and blends the rest of the row.
        /// </summary>
        /// <param name="destinationRow">The destination row slice to shade.</param>
        /// <param name="scanline">The coverage values, of the same length as <paramref name="destinationRow"/>.</param>
        /// <param name="workspace">The worker-local scratch workspace for temporary blending buffers.</param>
        /// <remarks>
        /// <para>
        /// The result is the same as one blend of the whole row, for two reasons.
        /// </para>
        /// <para>
        /// A full-coverage pixel gets the pixel that <see cref="TryGetFullCoveragePixel"/> returned; that method
        /// proves the case of source composition. With an opaque source (alpha exactly 1), an amount of 1,
        /// and coverage 1, the straight source-over equation of the blender reduces in exact arithmetic to the
        /// source color: the backdrop weight is <c>dA - 1 * dA = 0</c>, the result alpha is 1, and the coverage
        /// mix <c>b + (s - b) * 1</c> returns the composed value. In single precision each step rounds once, on
        /// values of at most 1 in magnitude, and the divisions are by alphas within a few units in the last place
        /// of 1, so every channel stays within 1e-6 of <c>c / (2^n - 1)</c>, where <c>c</c> is the channel of the
        /// color. The conversion back rounds each channel to the nearest of the <c>2^n</c> levels, with <c>n</c>
        /// 8 or 16, and half a level is at least 7.6e-6, so it returns <c>c</c>. This holds in the vector loop and
        /// in the scalar loop of the blender, with or without fused multiply-add.
        /// </para>
        /// <para>
        /// Every other pixel goes through the same blender loop as in a blend of the whole row. The blender of
        /// ImageSharp 5.0.0-alpha.0.38 (as of 4.1.2) runs its vector loop over the first <c>BlendGroup * floor(length / BlendGroup)</c>
        /// pixels of each call (four pixels per 512-bit register, two per 256-bit register) and a scalar loop over
        /// the rest. The two loops can differ in the last bit, because only the vector loop fuses its
        /// multiply-adds, and a call of 2 or 3 pixels on a machine with 512-bit vectors takes the 256-bit loop.
        /// The conversions to and from <see cref="System.Numerics.Vector4"/> give the same value in their vector
        /// and scalar parts, and in the per-pixel path that a short row of a three-channel format takes: an 8-bit
        /// channel reads as <c>byte / 255</c> and writes as <c>(byte)clamp(255 * x + 0.5)</c>, and a 16-bit channel
        /// writes with rounding half to even, in every path. So every piece that this method blends starts at a multiple of <c>BlendGroup</c>,
        /// each piece but the last has a length that is a multiple of it, and the last piece, which ends at the
        /// end of the row, is at least <c>BlendGroup</c> pixels long or exactly one pixel long.
        /// </para>
        /// </remarks>
        private void ApplySplit(Span<TPixel> destinationRow, ReadOnlySpan<float> scanline, BrushWorkspace<TPixel> workspace)
        {
            int length = scanline.Length;
            int group = BlendGroup;

            // In a blend of the whole row, the pixels before vectorEnd take the vector loop and the rest the scalar loop.
            int remainder = length % group;
            int vectorEnd = length - remainder;

            // A last piece of 2 or 3 pixels would take the 256-bit loop instead of the scalar loop, so then the
            // fills stop one group before vectorEnd and leave that group to the last piece.
            int fillLimit = remainder >= 2 ? vectorEnd - group : vectorEnd;

            ReadOnlySpan<int> coverageBits = MemoryMarshal.Cast<float, int>(scanline);
            TPixel pixel = this.fullCoveragePixel;
            int blendStart = 0;
            int position = 0;
            while (position < fillLimit)
            {
                int runStart = coverageBits[position..fillLimit].IndexOf(FullCoverageBits);
                if (runStart < 0)
                {
                    break;
                }

                runStart += position;
                int runLength = coverageBits[runStart..fillLimit].IndexOfAnyExcept(FullCoverageBits);
                int runEnd = runLength < 0 ? fillLimit : runStart + runLength;
                position = runEnd;

                // Only whole groups are written, so every blended piece starts at a multiple of the group.
                int fillStart = runStart + ((group - (runStart % group)) % group);
                int fillEnd = runEnd - (runEnd % group);
                if (fillEnd - fillStart < MinimumFillLength)
                {
                    continue;
                }

                if (fillStart > blendStart)
                {
                    this.BlendPartial(destinationRow[blendStart..fillStart], scanline[blendStart..fillStart], workspace);
                }

                destinationRow[fillStart..fillEnd].Fill(pixel);
                blendStart = fillEnd;
            }

            if (blendStart < length)
            {
                this.BlendPartial(destinationRow[blendStart..], scanline[blendStart..], workspace);
            }
        }
    }
}
