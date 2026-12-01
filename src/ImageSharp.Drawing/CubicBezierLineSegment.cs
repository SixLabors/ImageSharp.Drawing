// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;
using SixLabors.ImageSharp.Drawing.Helpers;

namespace SixLabors.ImageSharp.Drawing;

/// <summary>
/// Represents a line segment that contains a list of control points that will be rendered as a cubic bezier curve.
/// </summary>
/// <seealso cref="ILineSegment" />
public sealed class CubicBezierLineSegment : ILineSegment
{
    // Code for this taken from <see href="http://devmag.org.za/2011/04/05/bzier-curves-a-tutorial/"/>

    /// <summary>
    /// The squared midpoint-to-chord error accepted by the curve flattener. The linear geometry
    /// must locate pixel-centre crossings to within one sixty-fourth of a device pixel.
    /// </summary>
    private const float FlatnessSqrTolerance = (1F / 64F) * (1F / 64F);

    /// <summary>
    /// The bezier control points; the length is a multiple of 3 plus 1.
    /// </summary>
    private readonly PointF[] controlPoints;

    /// <summary>
    /// The most recently flattened point run, keyed by the scale it was baked at.
    /// </summary>
    private FlattenedCache? flattenedCache;

    /// <summary>
    /// Initializes a new instance of the <see cref="CubicBezierLineSegment"/> class.
    /// </summary>
    /// <param name="points">The control points. The length must be a multiple of 3 plus 1 (4, 7, 10...).</param>
    public CubicBezierLineSegment(PointF[] points)
    {
        Guard.NotNull(points, nameof(points));
        Guard.MustBeGreaterThanOrEqualTo(points.Length, 4, nameof(points));
        Guard.IsTrue((points.Length - 1) % 3 == 0, nameof(points), "points must be a multiple of 3 plus 1 long.");
        this.controlPoints = points;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CubicBezierLineSegment"/> class.
    /// </summary>
    /// <param name="start">The start point of the curve.</param>
    /// <param name="controlPoint1">The first control point.</param>
    /// <param name="controlPoint2">The second control point.</param>
    /// <param name="end">The end point of the curve.</param>
    /// <param name="additionalPoints">
    /// Additional points appended after <paramref name="end"/>; each group of three
    /// (two control points and an end point) defines a further cubic span.
    /// </param>
    public CubicBezierLineSegment(PointF start, PointF controlPoint1, PointF controlPoint2, PointF end, params PointF[] additionalPoints)
        : this(new[] { start, controlPoint1, controlPoint2, end }.Concat(additionalPoints))
    {
    }

    /// <inheritdoc cref="CubicBezierLineSegment(PointF, PointF, PointF, PointF, PointF[])" />
    public CubicBezierLineSegment(PointF start, PointF controlPoint1, PointF controlPoint2, PointF end)
        : this([start, controlPoint1, controlPoint2, end])
    {
    }

    /// <summary>
    /// Gets the control points.
    /// </summary>
    public IReadOnlyList<PointF> ControlPoints => this.controlPoints;

    /// <inheritdoc/>
    public PointF StartPoint => this.controlPoints[0];

    /// <inheritdoc/>
    public PointF EndPoint => this.controlPoints[^1];

    /// <inheritdoc />
    public RectangleF Bounds => CalculateBounds(this.GetFlattenedPoints(Vector2.One));

    /// <inheritdoc />
    public int LinearVertexCount(Vector2 scale) => this.GetFlattenedPoints(scale).Length;

    /// <inheritdoc />
    public void CopyTo(Span<PointF> destination, bool skipFirstPoint, Vector2 scale)
    {
        PointF[] flattened = this.GetFlattenedPoints(scale);
        int startIndex = skipFirstPoint ? 1 : 0;
        flattened.AsSpan(startIndex).CopyTo(destination);
    }

    /// <summary>
    /// Returns the flattened point run for this curve under <paramref name="scale"/>, computing it on first
    /// request and reusing the cached result for subsequent calls at the same scale.
    /// </summary>
    /// <remarks>
    /// Publication uses <see cref="Volatile.Write{T}(ref T, T)"/> so a concurrent reader either observes
    /// <see langword="null"/> or a fully-constructed entry.
    /// </remarks>
    /// <param name="scale">The X/Y scale at which the curve is flattened.</param>
    /// <returns>The flattened points at the requested scale.</returns>
    private PointF[] GetFlattenedPoints(Vector2 scale)
    {
        FlattenedCache? hit = Volatile.Read(ref this.flattenedCache);
        if (hit is not null && hit.Scale == scale)
        {
            return hit.Points;
        }

        PointF[] baked = FlattenCurve(this.controlPoints, scale);
        Volatile.Write(ref this.flattenedCache, new FlattenedCache(scale, baked));
        return baked;
    }

    /// <summary>
    /// Gets the control points of this curve.
    /// </summary>
    /// <returns>The control points of this curve.</returns>
    public ReadOnlyMemory<PointF> GetControlPoints() => this.controlPoints;

    /// <summary>
    /// Transforms this line segment using the specified matrix.
    /// </summary>
    /// <param name="matrix">The matrix.</param>
    /// <returns>A line segment with the matrix applied to it.</returns>
    public CubicBezierLineSegment Transform(Matrix4x4 matrix)
    {
        if (matrix.IsIdentity)
        {
            // no transform to apply skip it
            return this;
        }

        PointF[] transformedPoints = new PointF[this.controlPoints.Length];

        for (int i = 0; i < this.controlPoints.Length; i++)
        {
            transformedPoints[i] = PointF.Transform(this.controlPoints[i], matrix);
        }

        return new CubicBezierLineSegment(transformedPoints);
    }

    /// <inheritdoc/>
    ILineSegment ILineSegment.Transform(Matrix4x4 matrix) => this.Transform(matrix);

    /// <summary>
    /// Flattens every cubic in <paramref name="controlPoints"/> under the supplied device-space
    /// <paramref name="scale"/> into a single contiguous point run. Subdivision density is evaluated
    /// against the scaled control points so the polyline adapts to rendering scale.
    /// </summary>
    /// <param name="controlPoints">The bezier control points; the length is a multiple of 3 plus 1.</param>
    /// <param name="scale">The X/Y scale at which the curve is flattened.</param>
    /// <returns>The flattened points.</returns>
    private static PointF[] FlattenCurve(PointF[] controlPoints, Vector2 scale)
    {
        int curveCount = (controlPoints.Length - 1) / 3;

        // Flattened points are cached as a retained array, so use the builder to avoid
        // the intermediate collection and copy a list would generate.
        FlattenedPointBuilder output = new(curveCount * 4);

        for (int curveIndex = 0; curveIndex < curveCount; curveIndex++)
        {
            int nodeIndex = curveIndex * 3;
            Vector2 p0 = new(controlPoints[nodeIndex].X * scale.X, controlPoints[nodeIndex].Y * scale.Y);
            Vector2 p1 = new(controlPoints[nodeIndex + 1].X * scale.X, controlPoints[nodeIndex + 1].Y * scale.Y);
            Vector2 p2 = new(controlPoints[nodeIndex + 2].X * scale.X, controlPoints[nodeIndex + 2].Y * scale.Y);
            Vector2 p3 = new(controlPoints[nodeIndex + 3].X * scale.X, controlPoints[nodeIndex + 3].Y * scale.Y);

            if (curveIndex == 0)
            {
                output.Add((PointF)p0);
            }

            // The flatness test compares the curve midpoint with the chord midpoint. Both are sums of products of
            // the control points, so in single precision each carries a rounding error of a few units in the last
            // place of the largest coordinate m (one unit is at most m * 2^-23). The measured deviation can then be
            // wrong by about m * 2^-21, which is more than the constant tolerance when m is more than 2^15. With a
            // tolerance less than this error, flat spans fail the test at almost every depth and the subdivision runs
            // to its depth limit, so the tolerance never goes below the error. Up to m = 32768 the constant tolerance
            // applies unchanged. When the squared error overflows to infinity, every span after the root is accepted.
            Vector2 extent = Vector2.Max(Vector2.Max(Vector2.Abs(p0), Vector2.Abs(p1)), Vector2.Max(Vector2.Abs(p2), Vector2.Abs(p3)));
            float roundingError = MathF.Max(extent.X, extent.Y) * (1F / (1 << 21));
            float flatnessSqrTolerance = MathF.Max(FlatnessSqrTolerance, roundingError * roundingError);

            SubdivideAndAppend(0F, 1F, p0, p3, p0, p1, p2, p3, flatnessSqrTolerance, ref output, 0);
            output.Add((PointF)p3);
        }

        return output.Detach();
    }

    /// <summary>
    /// Recursively subdivides the scaled cubic segment, appending midpoints in left-to-right order.
    /// </summary>
    /// <param name="t0">The curve parameter at the start of the span.</param>
    /// <param name="t1">The curve parameter at the end of the span.</param>
    /// <param name="left">The curve point at <paramref name="t0"/>, carried down so each level evaluates one new point.</param>
    /// <param name="right">The curve point at <paramref name="t1"/>, carried down likewise.</param>
    /// <param name="p0">The start point of the cubic.</param>
    /// <param name="p1">The first control point of the cubic.</param>
    /// <param name="p2">The second control point of the cubic.</param>
    /// <param name="p3">The end point of the cubic.</param>
    /// <param name="flatnessSqrTolerance">The squared midpoint-to-chord error accepted for this cubic.</param>
    /// <param name="output">The builder receiving the appended points.</param>
    /// <param name="depth">The current recursion depth; used to bound the subdivision.</param>
    private static void SubdivideAndAppend(
        float t0,
        float t1,
        Vector2 left,
        Vector2 right,
        Vector2 p0,
        Vector2 p1,
        Vector2 p2,
        Vector2 p3,
        float flatnessSqrTolerance,
        ref FlattenedPointBuilder output,
        int depth)
    {
        // Normal finite curves reach the flatness test first. The limit prevents unbounded
        // recursion for extreme input.
        if (depth > 20)
        {
            return;
        }

        float midT = (t0 + t1) / 2;
        Vector2 mid = CalculateBezierPoint(midT, p0, p1, p2, p3);

        // Compare the curve midpoint with the midpoint of the candidate line. An S-shaped cubic
        // can cross its chord at the root midpoint while still bending on both sides. Subdivide the
        // root once before trusting this test so the two bends are tested separately.
        // A point that is not finite gives a NaN deviation or tolerance. Such a span cannot be placed,
        // so the negated comparison accepts it instead of subdividing it to the depth limit.
        Vector2 chordMid = (left + right) * 0.5F;
        if (depth > 0 && !((mid - chordMid).LengthSquared() > flatnessSqrTolerance))
        {
            return;
        }

        SubdivideAndAppend(t0, midT, left, mid, p0, p1, p2, p3, flatnessSqrTolerance, ref output, depth + 1);
        output.Add((PointF)mid);
        SubdivideAndAppend(midT, t1, mid, right, p0, p1, p2, p3, flatnessSqrTolerance, ref output, depth + 1);
    }

    /// <summary>
    /// Calculates the bezier point along the line.
    /// </summary>
    /// <param name="t">The position within the line.</param>
    /// <param name="p0">The start point of the cubic.</param>
    /// <param name="p1">The first control point of the cubic.</param>
    /// <param name="p2">The second control point of the cubic.</param>
    /// <param name="p3">The end point of the cubic.</param>
    /// <returns>
    /// The <see cref="Vector2"/>.
    /// </returns>
    private static Vector2 CalculateBezierPoint(float t, Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3)
    {
        float u = 1 - t;
        float tt = t * t;
        float uu = u * u;
        float uuu = uu * u;
        float ttt = tt * t;

        Vector2 p = uuu * p0; // first term

        p += 3 * uu * t * p1; // second term
        p += 3 * u * tt * p2; // third term
        p += ttt * p3; // fourth term

        return p;
    }

    /// <summary>
    /// Computes the bounds for the cached linearized bezier points.
    /// </summary>
    /// <param name="points">The linearized bezier points.</param>
    /// <returns>The axis-aligned bounds enclosing the points.</returns>
    private static RectangleF CalculateBounds(ReadOnlySpan<PointF> points)
    {
        float minX = float.MaxValue;
        float minY = float.MaxValue;
        float maxX = float.MinValue;
        float maxY = float.MinValue;

        for (int i = 0; i < points.Length; i++)
        {
            PointF point = points[i];
            minX = MathF.Min(minX, point.X);
            minY = MathF.Min(minY, point.Y);
            maxX = MathF.Max(maxX, point.X);
            maxY = MathF.Max(maxY, point.Y);
        }

        return RectangleF.FromLTRB(minX, minY, maxX, maxY);
    }

    /// <summary>
    /// An immutable pairing of a flatten scale with the point run baked at that scale.
    /// </summary>
    /// <param name="scale">The scale the points were baked at.</param>
    /// <param name="points">The baked points.</param>
    private sealed class FlattenedCache(Vector2 scale, PointF[] points)
    {
        /// <summary>
        /// Gets the scale the points were baked at.
        /// </summary>
        public Vector2 Scale { get; } = scale;

        /// <summary>
        /// Gets the baked points.
        /// </summary>
        public PointF[] Points { get; } = points;
    }
}
