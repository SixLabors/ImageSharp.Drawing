// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// Stage 5 of the text layout pipeline: shifts each text chunk for <c>text-anchor</c>.
/// </summary>
/// <remarks>
/// A text chunk starts at a cluster with <see cref="SvgTextCluster.StartsChunk"/> and runs to the next such cluster. Its
/// extent is the smallest pen position of its clusters to the largest pen position plus advance, which includes
/// <c>letter-spacing</c> and the shifts inside the chunk. The anchor of the chunk is the <c>text-anchor</c> of its first
/// cluster: <c>middle</c> moves the chunk left by half its extent and <c>end</c> by its whole extent. Clusters that stage
/// 6 leaves out still count, as they keep their space until stage 6 places them. <see cref="ApplyDirection"/> swaps
/// start and end for right-to-left chunks, and vertical chunks shift along y (<c>SvgTextAnchoring.Direction.cs</c>).
/// </remarks>
internal static partial class SvgTextAnchoring
{
    /// <summary>
    /// Adjusts, for the directions of a chunk, the two shares of its extent that decide its shift. Each share is the
    /// part of the extent, from its left edge, that lies left of the start position of the chunk.
    /// </summary>
    /// <param name="layout">The layout, for the direction of the <c>text</c> element.</param>
    /// <param name="style">The computed style of the first cluster of the chunk.</param>
    /// <param name="placed">The share that stage 4 placed left of the start position: 0 on entry, for a chunk that runs
    /// rightward from it; 1 for a chunk that runs leftward.</param>
    /// <param name="aligned">The share that the anchor asks for: on entry 0 for <c>start</c>, 0.5 for <c>middle</c>,
    /// and 1 for <c>end</c>, as in a left-to-right chunk; a right-to-left chunk mirrors it.</param>
    static partial void ApplyDirection(SvgTextLayout layout, in SvgComputedStyle style, ref float placed, ref float aligned);

    /// <summary>
    /// Shifts the chunks of a layout.
    /// </summary>
    /// <param name="layout">The positioned layout.</param>
    public static void Apply(SvgTextLayout layout)
    {
        Span<SvgTextCluster> clusters = layout.Clusters;
        int start = 0;
        while (start < clusters.Length)
        {
            int end = start + 1;
            while (end < clusters.Length && !clusters[end].StartsChunk)
            {
                end++;
            }

            ApplyChunk(layout, clusters[start..end]);
            start = end;
        }
    }

    /// <summary>
    /// Shifts one chunk.
    /// </summary>
    /// <param name="layout">The layout, for the styles of the spans.</param>
    /// <param name="chunk">The clusters of the chunk.</param>
    private static void ApplyChunk(SvgTextLayout layout, Span<SvgTextCluster> chunk)
    {
        SvgComputedStyle style = layout.Content.Spans[chunk[0].Span].Style;
        SvgTextAnchor anchor = style.Text.TextAnchor;
        bool handled = false;
        ApplyVerticalAnchor(layout, chunk, anchor, ref handled);
        if (handled)
        {
            return;
        }

        // The chunk moves by the difference of the two shares of its extent. The direction of the text element decides
        // where stage 4 placed the chunk, and the direction of its first cluster what start and end mean, so a chunk
        // whose first element has another direction than the text element also moves for start.
        float placed = 0F;
        float aligned = anchor switch
        {
            SvgTextAnchor.Start => 0F,
            SvgTextAnchor.Middle => 0.5F,
            _ => 1F
        };

        ApplyDirection(layout, in style, ref placed, ref aligned);
        if (aligned == placed)
        {
            return;
        }

        float min = float.MaxValue;
        float max = float.MinValue;
        foreach (ref readonly SvgTextCluster cluster in chunk)
        {
            min = MathF.Min(min, cluster.X);
            max = MathF.Max(max, cluster.X + (cluster.Width * cluster.ScaleX));
        }

        float shift = (placed - aligned) * (max - min);
        foreach (ref SvgTextCluster cluster in chunk)
        {
            cluster.X += shift;
        }
    }

    /// <summary>
    /// Shifts a chunk of vertical text along y for <c>middle</c> and <c>end</c>, and sets <paramref name="handled"/>,
    /// also for <c>start</c>, which does not move it. A horizontal chunk shifts along x.
    /// </summary>
    /// <param name="layout">The layout.</param>
    /// <param name="chunk">The clusters of the chunk.</param>
    /// <param name="anchor">The anchor of the chunk.</param>
    /// <param name="handled">Whether the hook shifted the chunk; <see langword="false"/> on entry.</param>
    static partial void ApplyVerticalAnchor(SvgTextLayout layout, Span<SvgTextCluster> chunk, SvgTextAnchor anchor, ref bool handled);
}
