// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;

namespace SixLabors.ImageSharp.Drawing;

/// <summary>
/// Extensions to <see cref="IPath"/> for splitting paths into dash segments
/// without performing stroke expansion.
/// </summary>
public static class SplitPathExtensions
{
    // Safety limit: if the estimated number of dash segments exceeds this threshold,
    // return the original path unsplit to avoid runaway segmentation from very short
    // patterns applied to very long paths.
    private const int MaxPatternSegments = 10000;

    /// <summary>
    /// Splits the given path into dash segments based on the provided pattern.
    /// Returns a composite path containing only the "on" segments as open sub-paths.
    /// </summary>
    /// <param name="path">The centerline path to split.</param>
    /// <param name="strokeWidth">The stroke width (pattern elements are multiples of this).</param>
    /// <param name="pattern">The dash pattern. Each element is a multiple of <paramref name="strokeWidth"/>.</param>
    /// <returns>A path containing the "on" dash segments.</returns>
    public static IPath GenerateDashes(this IPath path, float strokeWidth, ReadOnlySpan<float> pattern)
        => path.GenerateDashes(strokeWidth, pattern, startOff: false, offset: 0);

    /// <summary>
    /// Splits the given path into dash segments based on the provided pattern.
    /// Returns a composite path containing only the "on" segments as open sub-paths.
    /// </summary>
    /// <param name="path">The centerline path to split.</param>
    /// <param name="strokeWidth">The stroke width (pattern elements are multiples of this).</param>
    /// <param name="pattern">The dash pattern. Each element is a multiple of <paramref name="strokeWidth"/>.</param>
    /// <param name="offset">The distance into the dash pattern, expressed as a multiple of <paramref name="strokeWidth"/>.</param>
    /// <returns>A path containing the "on" dash segments.</returns>
    public static IPath GenerateDashes(this IPath path, float strokeWidth, ReadOnlySpan<float> pattern, float offset)
        => path.GenerateDashes(strokeWidth, pattern, false, offset);

    /// <summary>
    /// Splits the given path into dash segments based on the provided pattern.
    /// Returns a composite path containing only the "on" segments as open sub-paths.
    /// </summary>
    /// <param name="path">The centerline path to split.</param>
    /// <param name="strokeWidth">The stroke width (pattern elements are multiples of this).</param>
    /// <param name="pattern">The dash pattern. Each element is a multiple of <paramref name="strokeWidth"/>.</param>
    /// <param name="startOff">Whether the first item in the pattern is off rather than on.</param>
    /// <returns>A path containing the "on" dash segments.</returns>
    public static IPath GenerateDashes(this IPath path, float strokeWidth, ReadOnlySpan<float> pattern, bool startOff)
        => path.GenerateDashes(strokeWidth, pattern, startOff, offset: 0);

    /// <summary>
    /// Splits the given path into dash segments based on the provided pattern.
    /// Returns a composite path containing only the "on" segments as open sub-paths.
    /// </summary>
    /// <param name="path">The centerline path to split.</param>
    /// <param name="strokeWidth">The stroke width (pattern elements are multiples of this).</param>
    /// <param name="pattern">The dash pattern. Each element is a multiple of <paramref name="strokeWidth"/>.</param>
    /// <param name="startOff">Whether the first item in the pattern is off rather than on.</param>
    /// <param name="offset">The distance into the dash pattern, expressed as a multiple of <paramref name="strokeWidth"/>.</param>
    /// <returns>A path containing the "on" dash segments.</returns>
    public static IPath GenerateDashes(this IPath path, float strokeWidth, ReadOnlySpan<float> pattern, bool startOff, float offset)
    {
        if (pattern.Length < 2)
        {
            return path;
        }

        const float eps = 1e-6f;

        // Compute the absolute pattern length in path units to detect degenerate patterns.
        float patternLength = 0f;
        for (int i = 0; i < pattern.Length; i++)
        {
            patternLength += MathF.Abs(pattern[i]) * strokeWidth;
        }

        // Fallback to the original path when the dash pattern is too small to be meaningful.
        if (patternLength <= eps)
        {
            return path;
        }

        float patternOffset = (offset * strokeWidth) % patternLength;
        if (patternOffset < 0)
        {
            patternOffset += patternLength;
        }

        // A NaN pattern element or stroke width makes the pattern length NaN, and an offset that is not
        // finite makes the phase NaN. The walker below cannot advance with a NaN target length, so return
        // the path unsplit, as for a degenerate pattern. With an infinite pattern element, a finite offset
        // that is not negative keeps a finite phase, and the span of that element runs to the end of the
        // contour. A negative offset gives an infinite phase, so the path is also returned unsplit.
        if (!float.IsFinite(patternOffset))
        {
            return path;
        }

        IEnumerable<ISimplePath> simplePaths = path.Flatten();
        List<IPath> segments = [];
        List<PointF> buffer = new(64);

        foreach (ISimplePath p in simplePaths)
        {
            bool online = !startOff;
            int patternPos = 0;
            float currentOffset = patternOffset;

            // Phase is normalized once per contour so the main walker can keep
            // the existing single-pass split logic.
            while (currentOffset > eps)
            {
                float patternElementLength = MathF.Abs(pattern[patternPos]) * strokeWidth;
                if (currentOffset + eps < patternElementLength)
                {
                    break;
                }

                currentOffset -= patternElementLength;
                online = !online;
                patternPos = (patternPos + 1) % pattern.Length;
            }

            float targetLength = (MathF.Abs(pattern[patternPos]) * strokeWidth) - currentOffset;

            ReadOnlySpan<PointF> pts = p.Points.Span;
            if (pts.Length < 2)
            {
                continue;
            }

            // Number of edges to traverse (closed paths wrap; open paths stop one short).
            int edgeCount = p.IsClosed ? pts.Length : pts.Length - 1;

            // Compute total path length to estimate the number of dash segments.
            // This avoids runaway segmentation when a very short pattern is applied
            // to a very long path.
            float totalLength = 0f;
            for (int j = 0; j < edgeCount; j++)
            {
                int nextIndex = p.IsClosed ? (j + 1) % pts.Length : j + 1;
                totalLength += Vector2.Distance(pts[j], pts[nextIndex]);
            }

            // A point that is not finite, or an edge whose length overflows, gives an edge length that is
            // infinite or NaN. The walker cannot advance along such an edge.
            if (!float.IsFinite(totalLength))
            {
                return path;
            }

            if (totalLength > eps)
            {
                float estimatedSegments = (totalLength / patternLength) * pattern.Length;
                if (estimatedSegments > MaxPatternSegments)
                {
                    return path;
                }
            }

            int ei = 0;
            Vector2 current = pts[0];

            // The number of pattern elements in a row whose split did not move the current point.
            int stalledElements = 0;

            while (ei < edgeCount)
            {
                int nextIndex = p.IsClosed ? (ei + 1) % pts.Length : ei + 1;
                Vector2 next = pts[nextIndex];
                float segLen = Vector2.Distance(current, next);

                // Skip degenerate zero-length segments.
                if (segLen <= eps)
                {
                    current = next;
                    ei++;
                    stalledElements = 0;
                    continue;
                }

                // Accumulate into the current dash span when the segment is shorter
                // than the remaining target length.
                if (segLen + eps < targetLength)
                {
                    if (online)
                    {
                        buffer.Add(current);
                    }

                    current = next;
                    ei++;
                    targetLength -= segLen;
                    stalledElements = 0;
                    continue;
                }

                // Close out a dash span when the segment length matches the target.
                if (MathF.Abs(segLen - targetLength) <= eps)
                {
                    if (online)
                    {
                        buffer.Add(current);
                        buffer.Add(next);
                        FlushBuffer(buffer, segments);
                    }

                    buffer.Clear();
                    online = !online;
                    current = next;
                    ei++;
                    stalledElements = 0;
                    patternPos = (patternPos + 1) % pattern.Length;
                    targetLength = MathF.Abs(pattern[patternPos]) * strokeWidth;
                    continue;
                }

                // Split inside this segment to end the current dash span.
                float t = targetLength / segLen;
                Vector2 split = current + (t * (next - current));

                // Far from the origin, t * (next - current) can be less than half the spacing of float values
                // at the current point, so the split rounds back to the current point. A zero-length element
                // alone does not move the current point either, but the next element does. One whole pattern
                // without movement means that the pattern cannot be resolved at this magnitude, and the walker
                // would toggle between the elements at the same point without end.
                if (split == current)
                {
                    if (++stalledElements > pattern.Length)
                    {
                        return path;
                    }
                }
                else
                {
                    stalledElements = 0;
                }

                if (online)
                {
                    buffer.Add(current);
                    buffer.Add(split);
                    FlushBuffer(buffer, segments);
                }

                buffer.Clear();
                online = !online;
                current = split; // continue along the same geometric segment
                patternPos = (patternPos + 1) % pattern.Length;
                targetLength = MathF.Abs(pattern[patternPos]) * strokeWidth;
            }

            // Flush the tail of the last dash span, if any.
            if (buffer.Count > 0)
            {
                if (online)
                {
                    buffer.Add(current);
                    FlushBuffer(buffer, segments);
                }

                buffer.Clear();
            }
        }

        if (segments.Count == 0)
        {
            return Path.Empty;
        }

        if (segments.Count == 1)
        {
            return segments[0];
        }

        return new ComplexPolygon(segments);
    }

    /// <summary>
    /// Emits the buffered dash span as an open sub-path.
    /// </summary>
    /// <param name="buffer">The accumulated dash span points.</param>
    /// <param name="segments">The list receiving the emitted sub-paths.</param>
    private static void FlushBuffer(List<PointF> buffer, List<IPath> segments)
    {
        if (buffer.Count < 2)
        {
            return;
        }

        // A two-point span whose endpoints coincide is a zero-length dash.
        // Round and square caps can stroke that span as a dot, so it is kept.
        // A longer span whose first and last points coincide is a closed loop
        // and is dropped.
        if (buffer.Count == 2 || buffer[0] != buffer[^1])
        {
            segments.Add(new Path(new LinearLineSegment([.. buffer])));
        }
    }
}
