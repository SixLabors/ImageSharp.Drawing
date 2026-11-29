// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using SixLabors.ImageSharp.PixelFormats;

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// The <c>feComposite</c> filter primitive: combines <c>in</c> (A) and <c>in2</c> (B) with a Porter-Duff operator or
/// the <c>arithmetic</c> operator.
/// </summary>
/// <remarks>
/// <para>
/// On premultiplied channels, with <c>a</c> and <c>b</c> the alphas: <c>over</c> is <c>A + B(1 - a)</c>, <c>in</c> is
/// <c>A b</c>, <c>out</c> is <c>A (1 - b)</c>, <c>atop</c> is <c>A b + B (1 - a)</c>, <c>xor</c> is
/// <c>A (1 - b) + B (1 - a)</c>, and <c>lighter</c> is <c>A + B</c> clamped to 1. <c>arithmetic</c> is
/// <c>k1 A B + k2 A + k3 B + k4</c> per channel, alpha included, clamped to the range 0 to 1 and then each color channel
/// to at most the alpha, so the result is a valid premultiplied color. <c>over</c> is the default, also for an invalid
/// operator; <c>k1</c> to <c>k4</c> default to 0.
/// </para>
/// <para>
/// The Porter-Duff operators run in integers with exact rounded division by 255; <c>arithmetic</c> runs in floating point.
/// </para>
/// </remarks>
internal sealed class SvgFeComposite : SvgFilterPrimitive
{
    private readonly Operator op;
    private readonly Vector4 k;

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgFeComposite"/> class.
    /// </summary>
    /// <param name="input">The index of <c>in</c>.</param>
    /// <param name="input2">The index of <c>in2</c>.</param>
    /// <param name="op">The operator.</param>
    /// <param name="k">The coefficients <c>k1</c> to <c>k4</c> of <c>arithmetic</c>.</param>
    private SvgFeComposite(int input, int input2, Operator op, Vector4 k)
        : base([input, input2])
    {
        this.op = op;
        this.k = k;
    }

    /// <summary>
    /// The compositing operators.
    /// </summary>
    private enum Operator
    {
        /// <summary><c>over</c>.</summary>
        Over,

        /// <summary><c>in</c>.</summary>
        In,

        /// <summary><c>out</c>.</summary>
        Out,

        /// <summary><c>atop</c>.</summary>
        Atop,

        /// <summary><c>xor</c>.</summary>
        Xor,

        /// <summary><c>lighter</c>.</summary>
        Lighter,

        /// <summary><c>arithmetic</c>.</summary>
        Arithmetic
    }

    /// <summary>
    /// Creates the primitive of an <c>feComposite</c> element.
    /// </summary>
    /// <param name="context">The build context, moved to the element.</param>
    /// <param name="primitive">When this method returns <see cref="SvgFilterBuildResult.Created"/>, contains the primitive.</param>
    /// <returns><see cref="SvgFilterBuildResult.Created"/>.</returns>
    public static SvgFilterBuildResult Create(SvgFilterBuildContext context, out SvgFilterPrimitive? primitive)
    {
        string? name = context.TryGetValue(SvgAttributeId.Operator, out SvgFilterAttributeValue value) ? value.Text : null;
        Operator op = name switch
        {
            "in" => Operator.In,
            "out" => Operator.Out,
            "atop" => Operator.Atop,
            "xor" => Operator.Xor,
            "lighter" => Operator.Lighter,
            "arithmetic" => Operator.Arithmetic,
            _ => Operator.Over
        };

        Vector4 k = new(
            context.GetNumber(SvgAttributeId.K1, 0F),
            context.GetNumber(SvgAttributeId.K2, 0F),
            context.GetNumber(SvgAttributeId.K3, 0F),
            context.GetNumber(SvgAttributeId.K4, 0F));

        ref readonly SvgFilterPrimitiveAttributes attributes = ref context.Attributes;
        primitive = new SvgFeComposite(context.GetInput(attributes.In), context.GetInput(attributes.In2), op, k);
        return SvgFilterBuildResult.Created;
    }

    /// <inheritdoc/>
    public override void Render(in SvgFilterRenderContext context, ReadOnlySpan<SvgFilterImage> inputs, SvgFilterImage output)
    {
        Rectangle area = output.Area;
        using IMemoryOwner<Rgba32> scratch = context.Allocator.Allocate<Rgba32>(area.Width);
        Span<Rgba32> backdrop = scratch.Memory.Span[..area.Width];
        for (int y = area.Top; y < area.Bottom; y++)
        {
            // The output row first holds A, then the result.
            Span<Rgba32> row = output.GetRow(y);
            inputs[0].CopyRow(y, area.Left, row);
            inputs[1].CopyRow(y, area.Left, backdrop);
            if (this.op == Operator.Arithmetic)
            {
                this.Arithmetic(row, backdrop);
            }
            else
            {
                this.PorterDuff(row, backdrop);
            }
        }
    }

    /// <summary>
    /// Applies a Porter-Duff operator to one row.
    /// </summary>
    /// <remarks>
    /// The weights of A and B in 8-bit units give result = A * wa / 255 + B * wb / 255, each product rounded with
    /// <see cref="SvgFilterColor.Multiply"/> and the sum clamped to 255: over (255, 255 - A.a), in (B.a, 0), out
    /// (255 - B.a, 0), atop (B.a, 255 - A.a), xor (255 - B.a, 255 - A.a). The operator is chosen once per row. For in and
    /// out the product of B is Multiply(b, 0) = (128 + 0) >> 8 = 0, and a product of two bytes is at most 255
    /// ((65025 + 128 + 254) >> 8), so the result is the product of A alone and the clamp does nothing: those rows skip
    /// both.
    /// </remarks>
    /// <param name="row">The pixels of A, which receive the result.</param>
    /// <param name="backdrop">The pixels of B.</param>
    private void PorterDuff(Span<Rgba32> row, ReadOnlySpan<Rgba32> backdrop)
    {
        switch (this.op)
        {
            case Operator.In:
                for (int x = 0; x < row.Length; x++)
                {
                    row[x] = Scale(row[x], backdrop[x].A);
                }

                break;
            case Operator.Out:
                for (int x = 0; x < row.Length; x++)
                {
                    row[x] = Scale(row[x], 255 - backdrop[x].A);
                }

                break;
            case Operator.Atop:
                for (int x = 0; x < row.Length; x++)
                {
                    Rgba32 a = row[x];
                    Rgba32 b = backdrop[x];
                    row[x] = Weigh(a, b.A, b, 255 - a.A);
                }

                break;
            case Operator.Xor:
                for (int x = 0; x < row.Length; x++)
                {
                    Rgba32 a = row[x];
                    Rgba32 b = backdrop[x];
                    row[x] = Weigh(a, 255 - b.A, b, 255 - a.A);
                }

                break;
            case Operator.Lighter:
                for (int x = 0; x < row.Length; x++)
                {
                    Rgba32 a = row[x];
                    Rgba32 b = backdrop[x];
                    row[x] = new Rgba32(
                        (byte)Math.Min(255, a.R + b.R),
                        (byte)Math.Min(255, a.G + b.G),
                        (byte)Math.Min(255, a.B + b.B),
                        (byte)Math.Min(255, a.A + b.A));
                }

                break;
            default:
                for (int x = 0; x < row.Length; x++)
                {
                    Rgba32 a = row[x];
                    row[x] = Weigh(a, 255, backdrop[x], 255 - a.A);
                }

                break;
        }
    }

    /// <summary>
    /// Returns A * wa / 255 + B * wb / 255 per channel, each product rounded, the sum clamped to 255.
    /// </summary>
    /// <param name="a">The pixel of A.</param>
    /// <param name="wa">The weight of A in 8-bit units.</param>
    /// <param name="b">The pixel of B.</param>
    /// <param name="wb">The weight of B in 8-bit units.</param>
    /// <returns>The result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Rgba32 Weigh(Rgba32 a, int wa, Rgba32 b, int wb)
        => new(
            (byte)Math.Min(255, SvgFilterColor.Multiply(a.R, wa) + SvgFilterColor.Multiply(b.R, wb)),
            (byte)Math.Min(255, SvgFilterColor.Multiply(a.G, wa) + SvgFilterColor.Multiply(b.G, wb)),
            (byte)Math.Min(255, SvgFilterColor.Multiply(a.B, wa) + SvgFilterColor.Multiply(b.B, wb)),
            (byte)Math.Min(255, SvgFilterColor.Multiply(a.A, wa) + SvgFilterColor.Multiply(b.A, wb)));

    /// <summary>
    /// Returns A * w / 255 per channel, each product rounded.
    /// </summary>
    /// <param name="a">The pixel.</param>
    /// <param name="weight">The weight in 8-bit units.</param>
    /// <returns>The result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Rgba32 Scale(Rgba32 a, int weight)
        => new(
            SvgFilterColor.Multiply(a.R, weight),
            SvgFilterColor.Multiply(a.G, weight),
            SvgFilterColor.Multiply(a.B, weight),
            SvgFilterColor.Multiply(a.A, weight));

    /// <summary>
    /// Applies the <c>arithmetic</c> operator to one row.
    /// </summary>
    /// <param name="row">The pixels of A, which receive the result.</param>
    /// <param name="backdrop">The pixels of B.</param>
    private void Arithmetic(Span<Rgba32> row, ReadOnlySpan<Rgba32> backdrop)
    {
        const float scale = 1F / 255F;
        Vector4 k = this.k;
        for (int x = 0; x < row.Length; x++)
        {
            Rgba32 pa = row[x];
            Rgba32 pb = backdrop[x];
            Vector4 a = new Vector4(pa.R, pa.G, pa.B, pa.A) * scale;
            Vector4 b = new Vector4(pb.R, pb.G, pb.B, pb.A) * scale;
            Vector4 result = (k.X * a * b) + (k.Y * a) + (k.Z * b) + new Vector4(k.W);
            row[x] = SvgFilterColor.FromPremultiplied(result);
        }
    }
}
