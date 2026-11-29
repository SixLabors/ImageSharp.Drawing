// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// Stage 5: <c>text-anchor</c> for right-to-left and vertical chunks.
/// </summary>
/// <remarks>
/// A chunk of a right-to-left <c>text</c> element runs leftward from its start position
/// (<see cref="SvgTextPositioner"/>), so <c>start</c> keeps it there and <c>end</c> moves it right by its extent. The
/// direction that swaps <c>start</c> and <c>end</c> is the one of the element of the first character of the chunk, as
/// SVG 2 defines (11.5.1, "apply anchoring"), which can differ from the direction of the <c>text</c> element. A
/// vertical chunk runs downward, or upward for <c>sideways-lr</c>, and shifts along y by the extent of its clusters
/// along y.
/// </remarks>
internal static partial class SvgTextAnchoring
{
    /// <inheritdoc cref="ApplyDirection"/>
    static partial void ApplyDirection(SvgTextLayout layout, in SvgComputedStyle style, ref float placed, ref float aligned)
    {
        // Stage 4 ends the chunks of a right-to-left text element at their start position, whatever the direction of
        // the element of their first character.
        if (layout.Content.Spans[0].Style.Text.Direction == SvgDirection.Rtl)
        {
            placed = 1F;
        }

        if (style.Text.Direction == SvgDirection.Rtl)
        {
            aligned = 1F - aligned;
        }
    }

    /// <inheritdoc cref="ApplyVerticalAnchor"/>
    static partial void ApplyVerticalAnchor(SvgTextLayout layout, Span<SvgTextCluster> chunk, SvgTextAnchor anchor, ref bool handled)
    {
        SvgTextDirections? directions = layout.Content.Directions;
        if (directions is null || !directions.IsVertical)
        {
            return;
        }

        handled = true;
        if (anchor == SvgTextAnchor.Start)
        {
            return;
        }

        float min = float.MaxValue;
        float max = float.MinValue;
        foreach (ref readonly SvgTextCluster cluster in chunk)
        {
            // The advance of sideways-lr text is negative, so a cluster spans from its pen position upward. The scale
            // of lengthAdjust="spacingAndGlyphs" is along y here, for upright and for sideways clusters.
            float end = cluster.Y + (cluster.Width * cluster.ScaleX);
            min = MathF.Min(min, MathF.Min(cluster.Y, end));
            max = MathF.Max(max, MathF.Max(cluster.Y, end));
        }

        float extent = max - min;
        float shift = anchor == SvgTextAnchor.Middle ? -extent / 2F : -extent;
        if (directions.WritingMode == SvgWritingMode.SidewaysLr)
        {
            shift = -shift;
        }

        foreach (ref SvgTextCluster cluster in chunk)
        {
            cluster.Y += shift;
        }
    }
}
