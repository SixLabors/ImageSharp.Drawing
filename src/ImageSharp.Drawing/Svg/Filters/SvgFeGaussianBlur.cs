// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using SixLabors.ImageSharp.Memory;
using SixLabors.ImageSharp.PixelFormats;

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// The <c>feGaussianBlur</c> filter primitive: blurs its input with a Gaussian of a standard deviation per axis.
/// </summary>
/// <remarks>
/// <para>
/// <c>stdDeviation</c> holds one number for both axes or two for x and y, in user units (scaled from
/// <c>primitiveUnits</c>). Filter Effects: a zero or negative value disables the primitive, whose result is then its
/// input; zero on one axis blurs only along the other. A missing value is the initial 0, and a list of another length is
/// invalid and takes the initial value too. <c>edgeMode</c> is not applied: the input extends with transparent black, the
/// initial <c>none</c>.
/// </para>
/// <para>
/// The blur is separable and runs on premultiplied channels, horizontally into an intermediate image and then
/// vertically. For a standard deviation <c>s</c> of 2 filter pixels or more, each pass is the three box blurs of size
/// <c>d = floor(s * 3 * sqrt(2 * pi) / 4 + 0.5)</c> that Filter Effects describes (for an even <c>d</c>, two boxes of
/// size <c>d</c> centered half a pixel left and right of the output pixel and one of size <c>d + 1</c>); each box is a
/// running sum, so the cost per pixel does not grow with <c>s</c>. Below 2 pixels a true Gaussian kernel of radius
/// <c>ceil(3 s)</c> runs instead. Every pass rounds to 8 bits, as the reference renderers store their intermediate images.
/// </para>
/// <para>
/// A standard deviation is limited to <see cref="MaxDeviation"/> filter pixels, which bounds the reach and the scratch
/// memory: at that size a Gaussian spreads an image of the largest allowed side to almost nothing. The image between
/// the two passes has at most as many pixels as the larger of the input and the output (see <see cref="Blur"/>).
/// </para>
/// </remarks>
internal sealed class SvgFeGaussianBlur : SvgFilterPrimitive
{
    /// <summary>
    /// The largest standard deviation in filter pixels.
    /// </summary>
    internal const float MaxDeviation = SvgFilterEngine.MaxSide / 2F;

    /// <summary>
    /// The number of columns that the vertical pass blurs together: 16 pixels of 4 bytes are one 64-byte cache line of
    /// a row.
    /// </summary>
    private const int StripWidth = 16;

    private readonly Vector2 deviation;

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgFeGaussianBlur"/> class.
    /// </summary>
    /// <param name="input">The input index.</param>
    /// <param name="deviation">The standard deviation along x and y in user units; neither is negative and one is positive.</param>
    internal SvgFeGaussianBlur(int input, Vector2 deviation)
        : base([input])
        => this.deviation = deviation;

    /// <inheritdoc/>
    /// <remarks>The blur splits its own passes over threads.</remarks>
    public override bool CanRenderInBands => false;

    /// <inheritdoc/>
    /// <remarks>Each color channel of the output is a rounded weighted mean of the same channel of the input.</remarks>
    public override bool PreservesAlphaOnly => true;

    /// <summary>
    /// Creates the primitive of an <c>feGaussianBlur</c> element.
    /// </summary>
    /// <param name="context">The build context, moved to the element.</param>
    /// <param name="primitive">When this method returns <see cref="SvgFilterBuildResult.Created"/>, contains the primitive.</param>
    /// <returns><see cref="SvgFilterBuildResult.Created"/>, or <see cref="SvgFilterBuildResult.PassThrough"/> when the blur is disabled.</returns>
    public static SvgFilterBuildResult Create(SvgFilterBuildContext context, out SvgFilterPrimitive? primitive)
    {
        primitive = null;
        if (!context.TryGetValue(SvgAttributeId.StdDeviation, out SvgFilterAttributeValue value)
            || value.NumberCount is not (1 or 2))
        {
            return SvgFilterBuildResult.PassThrough;
        }

        ReadOnlySpan<float> numbers = context.GetNumbers(in value);
        float x = numbers[0];
        float y = numbers.Length == 2 ? numbers[1] : numbers[0];
        if (x < 0F || y < 0F || (x == 0F && y == 0F))
        {
            return SvgFilterBuildResult.PassThrough;
        }

        primitive = new SvgFeGaussianBlur(context.GetInput(context.Attributes.In), new Vector2(context.ToUserX(x), context.ToUserY(y)));
        return SvgFilterBuildResult.Created;
    }

    /// <inheritdoc/>
    public override Rectangle GetInputArea(int input, Rectangle area, in SvgFilterRenderContext context)
    {
        Size reach = GetReach(this.deviation * context.Scale);
        return Rectangle.Inflate(area, reach.Width, reach.Height);
    }

    /// <inheritdoc/>
    public override void Render(in SvgFilterRenderContext context, ReadOnlySpan<SvgFilterImage> inputs, SvgFilterImage output)
        => Blur(inputs[0], output, this.deviation * context.Scale, context.Configuration);

    /// <summary>
    /// Returns how far a blur reaches: the distance in pixels from an output pixel to the farthest input pixel it reads.
    /// </summary>
    /// <param name="deviation">The standard deviation along x and y in filter pixels; neither is negative.</param>
    /// <returns>The reach along x and y.</returns>
    internal static Size GetReach(Vector2 deviation)
        => new(GetPasses(deviation.X).Reach, GetPasses(deviation.Y).Reach);

    /// <summary>
    /// Blurs an image into the area of another. The output must be transparent; the input can have any area.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The rows of the horizontal pass and the column strips of the vertical pass are independent, so each pass runs
    /// in bands on up to the configured number of threads (<see cref="SvgFilterEngine.ForEachBand"/>); every band
    /// has its own scratch lines. The result does not depend on the number of threads.
    /// </para>
    /// <para>
    /// When the color channels of the input are all 0 (<see cref="SvgFilterImage.IsAlphaOnly"/>, such as
    /// <c>SourceAlpha</c>), the passes compute the alpha channel only and write 0 to the color channels. That is what the
    /// passes give for those channels anyway: a box sum of zeros is 0 and the rounded division of 0 + half the box size
    /// by the box size is 0, and a kernel sum of zeros is 0, plus one half truncates to 0. The alpha channel is
    /// computed with the same operations in the same order as in the four-channel passes, so the bytes are equal.
    /// </para>
    /// </remarks>
    /// <param name="input">The input image.</param>
    /// <param name="output">The output image, transparent, not empty.</param>
    /// <param name="deviation">The standard deviation along x and y in filter pixels; neither is negative.</param>
    /// <param name="configuration">The configuration that provides the scratch memory and the degree of parallelism.</param>
    internal static void Blur(SvgFilterImage input, SvgFilterImage output, Vector2 deviation, Configuration configuration)
    {
        if (input.IsEmpty)
        {
            return;
        }

        Rectangle area = output.Area;
        Rectangle source = input.Area;
        Passes horizontal = GetPasses(deviation.X);
        Passes vertical = GetPasses(deviation.Y);
        int reachX = horizontal.Reach;
        int reachY = vertical.Reach;
        bool alphaOnly = input.IsAlphaOnly;

        // Rows of the intermediate image: the output rows widened by the vertical reach, limited to the input rows,
        // because the horizontal pass does not spread across rows.
        int top = Math.Max(area.Top - reachY, source.Top);
        int bottom = Math.Min(area.Bottom + reachY, source.Bottom);
        if (bottom <= top)
        {
            return;
        }

        // The vertical line spans the output rows widened by the reach, limited to where data can be: the intermediate
        // rows widened by the reach, because each pass spreads data by at most its own reach. It always holds the output
        // rows, which can lie beyond the data.
        int rows = bottom - top;
        int columnTop = Math.Min(area.Top, Math.Max(area.Top - reachY, top - reachY));
        int columnBottom = Math.Max(area.Bottom, Math.Min(area.Bottom + reachY, bottom + reachY));
        int columnLength = columnBottom - columnTop;
        MemoryAllocator allocator = configuration.MemoryAllocator;

        // The output is blurred in chunks of columns of whole strips (SvgFilterEngine.GetChunkWidth). A pixel of a chunk
        // has the value it has in one pass over all columns, because the line of the chunk holds every input pixel within
        // its reach. Every blur of a result with the same subregion is one chunk.
        int chunkWidth = SvgFilterEngine.GetChunkWidth(area, source, rows, StripWidth);
        for (int chunkLeft = area.Left; chunkLeft < area.Right; chunkLeft += chunkWidth)
        {
            // The horizontal line spans the columns of the chunk widened by the reach, limited to where data can be:
            // the input columns widened by the reach. It always holds the columns of the chunk.
            int chunkRight = Math.Min(chunkLeft + chunkWidth, area.Right);
            int lineLeft = Math.Min(chunkLeft, Math.Max(chunkLeft - reachX, source.Left - reachX));
            int lineRight = Math.Max(chunkRight, Math.Min(chunkRight + reachX, source.Right + reachX));
            int lineLength = lineRight - lineLeft;
            using SvgFilterImage intermediate = new(allocator, Rectangle.FromLTRB(chunkLeft, top, chunkRight, bottom), output.ColorSpace);

            // Horizontal pass: input rows into the intermediate image. A band holds one line and its scratch line.
            SvgFilterEngine.ForEachBand(configuration, rows, lineLength, (first, last) =>
            {
                using IMemoryOwner<Rgba32> lines = allocator.Allocate<Rgba32>(lineLength * 2);
                Span<Rgba32> line = lines.Memory.Span[..lineLength];
                Span<Rgba32> scratch = lines.Memory.Span.Slice(lineLength, lineLength);
                int offset = chunkLeft - lineLeft;
                for (int y = top + first; y < top + last; y++)
                {
                    input.CopyRow(y, lineLeft, line);
                    Span<Rgba32> blurred = horizontal.Apply(line, scratch, alphaOnly);
                    blurred.Slice(offset, chunkRight - chunkLeft).CopyTo(intermediate.GetRow(y));
                }
            });

            // Vertical pass: intermediate columns into the output image. Reading one column at a time would touch one
            // pixel per row, a cache line each. A strip of 16 columns reads 64 contiguous bytes per row instead: the
            // strip is copied into one line per column (a blocked transpose), each line is blurred as a row is, and the
            // results are copied back a row of the strip at a time. The rows above and below the intermediate image are
            // transparent.
            int strips = (chunkRight - chunkLeft + StripWidth - 1) / StripWidth;
            SvgFilterEngine.ForEachBand(configuration, strips, (long)columnLength * StripWidth, (first, last) =>
            {
                using IMemoryOwner<Rgba32> lines = allocator.Allocate<Rgba32>(columnLength * 2 * StripWidth);
                VerticalStrips(intermediate, output, vertical, alphaOnly, lines.Memory.Span, columnTop, columnLength, first, last);
            });
        }
    }

    /// <summary>
    /// Runs the vertical pass of a blur over a range of column strips.
    /// </summary>
    /// <param name="intermediate">The result of the horizontal pass for a chunk of the columns of the output.</param>
    /// <param name="output">The output image.</param>
    /// <param name="vertical">The vertical passes.</param>
    /// <param name="alphaOnly">Whether the color channels of the input are all 0, so the passes compute the alpha channel only.</param>
    /// <param name="buffer">Scratch memory of <c>2 * StripWidth</c> lines of <paramref name="length"/> pixels: each column of a strip uses a line and its scratch line.</param>
    /// <param name="columnTop">The first row of the lines in filter space.</param>
    /// <param name="length">The length of the lines.</param>
    /// <param name="first">The first strip of the chunk.</param>
    /// <param name="last">The strip after the last one.</param>
    private static void VerticalStrips(
        SvgFilterImage intermediate,
        SvgFilterImage output,
        in Passes vertical,
        bool alphaOnly,
        Span<Rgba32> buffer,
        int columnTop,
        int length,
        int first,
        int last)
    {
        Rectangle area = output.Area;
        Rectangle chunk = intermediate.Area;
        int top = chunk.Top;
        int bottom = chunk.Bottom;
        int width = area.Width;
        int chunkWidth = chunk.Width;

        // The column of the output that holds the first column of the chunk.
        int chunkOffset = chunk.Left - area.Left;
        ReadOnlySpan<Rgba32> rows = intermediate.Pixels;
        Span<Rgba32> target = output.Pixels;
        Span<int> results = stackalloc int[StripWidth];
        for (int strip = first; strip < last; strip++)
        {
            int x0 = strip * StripWidth;
            int count = Math.Min(StripWidth, chunkWidth - x0);
            for (int k = 0; k < count; k++)
            {
                Span<Rgba32> column = buffer.Slice(2 * k * length, length);
                column[..(top - columnTop)].Clear();
                column[(bottom - columnTop)..].Clear();
            }

            for (int y = top; y < bottom; y++)
            {
                ReadOnlySpan<Rgba32> row = rows.Slice(((y - top) * chunkWidth) + x0, count);
                int index = y - columnTop;
                for (int k = 0; k < count; k++)
                {
                    buffer[(2 * k * length) + index] = row[k];
                }
            }

            // Apply returns the line or its scratch line; keep the offset of the result of each column.
            for (int k = 0; k < count; k++)
            {
                int offset = 2 * k * length;
                Span<Rgba32> column = buffer.Slice(offset, length);
                Span<Rgba32> blurred = vertical.Apply(column, buffer.Slice(offset + length, length), alphaOnly);
                results[k] = blurred == column ? offset : offset + length;
            }

            for (int y = area.Top; y < area.Bottom; y++)
            {
                Span<Rgba32> row = target.Slice(((y - area.Top) * width) + chunkOffset + x0, count);
                int index = y - columnTop;
                for (int k = 0; k < count; k++)
                {
                    row[k] = buffer[results[k] + index];
                }
            }
        }
    }

    /// <summary>
    /// Returns the passes of a blur along one axis.
    /// </summary>
    /// <param name="deviation">The standard deviation in filter pixels; not negative.</param>
    /// <returns>The passes.</returns>
    private static Passes GetPasses(float deviation)
    {
        deviation = MathF.Min(deviation, MaxDeviation);
        if (!(deviation > 0F))
        {
            return default;
        }

        if (deviation >= 2F)
        {
            // d = floor(s * 3 * sqrt(2 * pi) / 4 + 0.5).
            int d = (int)MathF.Floor((deviation * 3F * MathF.Sqrt(2F * MathF.PI) / 4F) + 0.5F);
            return new Passes(d, null);
        }

        int radius = (int)MathF.Ceiling(deviation * 3F);
        float[] kernel = new float[(radius * 2) + 1];
        float sum = 0F;
        for (int i = -radius; i <= radius; i++)
        {
            // The center weight is exp(0) = 1. It is not computed: the square of a deviation below about 1e-23
            // underflows to 0, and 0 / 0 would make the weight, and with it every weight, not a number, which blurs
            // the image to nothing. The other weights are then exp of negative infinity, 0: the kernel is the identity.
            float weight = i == 0 ? 1F : MathF.Exp(-(i * i) / (2F * deviation * deviation));
            kernel[i + radius] = weight;
            sum += weight;
        }

        for (int i = 0; i < kernel.Length; i++)
        {
            kernel[i] /= sum;
        }

        return new Passes(0, kernel);
    }

    /// <summary>
    /// One box blur pass over a line: <c>destination[i]</c> is the rounded mean of <c>source[i - left]</c> to
    /// <c>source[i + right]</c>, where pixels outside the line are transparent black.
    /// </summary>
    /// <param name="source">The line.</param>
    /// <param name="destination">The result, of the same length.</param>
    /// <param name="left">The number of pixels the window reaches to the left.</param>
    /// <param name="right">The number of pixels the window reaches to the right.</param>
    /// <param name="alphaOnly">Whether the color channels of the line are all 0; then only the alpha channel is summed and the color channels of the result are 0.</param>
    private static void Box(ReadOnlySpan<Rgba32> source, Span<Rgba32> destination, int left, int right, bool alphaOnly)
    {
        if (alphaOnly)
        {
            BoxAlpha(source, destination, left, right);
            return;
        }

        int size = left + right + 1;
        int half = size / 2;
        ulong multiplier = GetDivisionMultiplier(size);
        int n = source.Length;
        int r = 0;
        int g = 0;
        int b = 0;
        int a = 0;

        // The window of the first pixel, [-left, right].
        for (int i = 0; i <= Math.Min(right, n - 1); i++)
        {
            Rgba32 p = source[i];
            r += p.R;
            g += p.G;
            b += p.B;
            a += p.A;
        }

        for (int i = 0; i < n; i++)
        {
            destination[i] = new Rgba32(Divide(r + half, multiplier), Divide(g + half, multiplier), Divide(b + half, multiplier), Divide(a + half, multiplier));

            // Slide the window one pixel: add the pixel entering on the right, remove the one leaving on the left.
            int enter = i + right + 1;
            if (enter < n)
            {
                Rgba32 p = source[enter];
                r += p.R;
                g += p.G;
                b += p.B;
                a += p.A;
            }

            int leave = i - left;
            if (leave >= 0)
            {
                Rgba32 p = source[leave];
                r -= p.R;
                g -= p.G;
                b -= p.B;
                a -= p.A;
            }
        }
    }

    /// <summary>
    /// The pass of <see cref="Box"/> for a line whose color channels are all 0: the alpha channel of the result is the
    /// value that <see cref="Box"/> computes for it, with the same window and the same division, and the color channels
    /// are 0, as <see cref="Box"/> gives them for zero sums.
    /// </summary>
    /// <param name="source">The line.</param>
    /// <param name="destination">The result, of the same length.</param>
    /// <param name="left">The number of pixels the window reaches to the left.</param>
    /// <param name="right">The number of pixels the window reaches to the right.</param>
    private static void BoxAlpha(ReadOnlySpan<Rgba32> source, Span<Rgba32> destination, int left, int right)
    {
        int size = left + right + 1;
        int half = size / 2;
        ulong multiplier = GetDivisionMultiplier(size);
        int n = source.Length;
        int a = 0;
        for (int i = 0; i <= Math.Min(right, n - 1); i++)
        {
            a += source[i].A;
        }

        for (int i = 0; i < n; i++)
        {
            destination[i] = new Rgba32(0, 0, 0, Divide(a + half, multiplier));

            int enter = i + right + 1;
            if (enter < n)
            {
                a += source[enter].A;
            }

            int leave = i - left;
            if (leave >= 0)
            {
                a -= source[leave].A;
            }
        }
    }

    /// <summary>
    /// Returns the multiplier that <see cref="Divide"/> uses to divide by a box size: <c>ceil(2^40 / size)</c>.
    /// </summary>
    /// <remarks>
    /// With <c>m = ceil(2^40 / d)</c> and <c>e = m * d - 2^40</c>, which is below <c>d</c>,
    /// <c>x * m / 2^40 = x / d + x * e / (d * 2^40)</c>. The second term is below <c>1 / d</c> when <c>x * e &lt; 2^40</c>,
    /// and then the floor equals <c>floor(x / d)</c> exactly, because the fraction of <c>x / d</c> is at most
    /// <c>(d - 1) / d</c>. A box sum with its rounding term is below <c>256 * d</c>, so the condition holds for every
    /// <c>d</c> up to 65536; the largest box of <see cref="MaxDeviation"/> has about 15400 pixels. One 64-bit multiply
    /// and shift replaces an integer division, which costs several times more in the inner loop.
    /// </remarks>
    /// <param name="size">The box size, from 1 to 65536.</param>
    /// <returns>The multiplier.</returns>
    private static ulong GetDivisionMultiplier(int size) => ((1UL << 40) + (ulong)size - 1) / (ulong)size;

    /// <summary>
    /// Divides a box sum by the box size with the multiplier of <see cref="GetDivisionMultiplier"/>.
    /// </summary>
    /// <param name="sum">The sum with its rounding term, not negative and below 256 times the box size.</param>
    /// <param name="multiplier">The multiplier of the box size.</param>
    /// <returns><c>floor(sum / size)</c>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte Divide(int sum, ulong multiplier) => (byte)(((ulong)(uint)sum * multiplier) >> 40);

    /// <summary>
    /// One convolution pass over a line with a symmetric kernel, where pixels outside the line are transparent black.
    /// </summary>
    /// <param name="source">The line.</param>
    /// <param name="destination">The result, of the same length.</param>
    /// <param name="kernel">The normalized kernel, of odd length.</param>
    /// <param name="alphaOnly">Whether the color channels of the line are all 0; then only the alpha channel is summed and the color channels of the result are 0.</param>
    private static void Convolve(ReadOnlySpan<Rgba32> source, Span<Rgba32> destination, float[] kernel, bool alphaOnly)
    {
        if (alphaOnly)
        {
            ConvolveAlpha(source, destination, kernel);
            return;
        }

        int radius = kernel.Length / 2;
        int n = source.Length;
        for (int i = 0; i < n; i++)
        {
            Vector4 sum = Vector4.Zero;
            int start = Math.Max(0, i - radius);
            int end = Math.Min(n - 1, i + radius);
            for (int j = start; j <= end; j++)
            {
                Rgba32 p = source[j];
                sum += new Vector4(p.R, p.G, p.B, p.A) * kernel[j - i + radius];
            }

            sum += new Vector4(0.5F);
            destination[i] = new Rgba32((byte)MathF.Min(sum.X, 255F), (byte)MathF.Min(sum.Y, 255F), (byte)MathF.Min(sum.Z, 255F), (byte)MathF.Min(sum.W, 255F));
        }
    }

    /// <summary>
    /// The pass of <see cref="Convolve"/> for a line whose color channels are all 0. The alpha lane of the vector sum of
    /// <see cref="Convolve"/> is a float sum of the products of the alpha and the kernel weight, in the order of the taps,
    /// and the runtime evaluates each vector product and sum lane by lane with the same rounding as the scalar product and
    /// sum (it does not fuse a multiply and an add that the code writes separately), so the scalar sum here has the same
    /// value. The color lanes of <see cref="Convolve"/> sum zeros; 0 + 0.5 truncates to 0.
    /// </summary>
    /// <param name="source">The line.</param>
    /// <param name="destination">The result, of the same length.</param>
    /// <param name="kernel">The normalized kernel, of odd length.</param>
    private static void ConvolveAlpha(ReadOnlySpan<Rgba32> source, Span<Rgba32> destination, float[] kernel)
    {
        int radius = kernel.Length / 2;
        int n = source.Length;
        for (int i = 0; i < n; i++)
        {
            float sum = 0F;
            int start = Math.Max(0, i - radius);
            int end = Math.Min(n - 1, i + radius);
            for (int j = start; j <= end; j++)
            {
                sum += source[j].A * kernel[j - i + radius];
            }

            sum += 0.5F;
            destination[i] = new Rgba32(0, 0, 0, (byte)MathF.Min(sum, 255F));
        }
    }

    /// <summary>
    /// The passes of a blur along one axis: three box blurs of size <see cref="BoxSize"/>, a convolution with
    /// <see cref="Kernel"/>, or nothing.
    /// </summary>
    private readonly struct Passes
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="Passes"/> struct.
        /// </summary>
        /// <param name="boxSize">The box size <c>d</c>, or 0 for no box blur.</param>
        /// <param name="kernel">The Gaussian kernel, or <see langword="null"/>.</param>
        public Passes(int boxSize, float[]? kernel)
        {
            this.BoxSize = boxSize;
            this.Kernel = kernel;
        }

        /// <summary>
        /// Gets the box size <c>d</c> of the three box blurs, or 0.
        /// </summary>
        public int BoxSize { get; }

        /// <summary>
        /// Gets the Gaussian kernel, or <see langword="null"/>.
        /// </summary>
        public float[]? Kernel { get; }

        /// <summary>
        /// Gets the distance from an output pixel to the farthest input pixel that the passes read.
        /// </summary>
        public int Reach
        {
            get
            {
                if (this.Kernel is not null)
                {
                    return this.Kernel.Length / 2;
                }

                int d = this.BoxSize;
                return d == 0 ? 0 : (d % 2 == 1 ? 3 * ((d - 1) / 2) : (3 * d / 2));
            }
        }

        /// <summary>
        /// Applies the passes to a line.
        /// </summary>
        /// <param name="line">The line; it is overwritten.</param>
        /// <param name="scratch">A scratch line of the same length.</param>
        /// <param name="alphaOnly">Whether the color channels of the line are all 0, so the passes compute the alpha channel only.</param>
        /// <returns>The span that holds the result: <paramref name="line"/> or <paramref name="scratch"/>.</returns>
        public Span<Rgba32> Apply(Span<Rgba32> line, Span<Rgba32> scratch, bool alphaOnly)
        {
            if (this.Kernel is not null)
            {
                Convolve(line, scratch, this.Kernel, alphaOnly);
                return scratch;
            }

            int d = this.BoxSize;
            if (d == 0)
            {
                return line;
            }

            if (d % 2 == 1)
            {
                int half = (d - 1) / 2;
                Box(line, scratch, half, half, alphaOnly);
                Box(scratch, line, half, half, alphaOnly);
                Box(line, scratch, half, half, alphaOnly);
                return scratch;
            }

            // Two boxes of size d centered on the pixel boundary to the left and to the right, then one of size d + 1
            // centered on the pixel.
            Box(line, scratch, d / 2, (d / 2) - 1, alphaOnly);
            Box(scratch, line, (d / 2) - 1, d / 2, alphaOnly);
            Box(line, scratch, d / 2, d / 2, alphaOnly);
            return scratch;
        }
    }
}
