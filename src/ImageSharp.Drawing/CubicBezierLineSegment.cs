// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;
using System.Runtime.CompilerServices;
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
    /// Receives the flattened points in order.
    /// </summary>
    private interface IPointSink
    {
        /// <summary>
        /// Receives the next point.
        /// </summary>
        /// <param name="point">The point.</param>
        public void Add(PointF point);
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
    public RectangleF Bounds
    {
        get
        {
            FlattenedCache? hit = Volatile.Read(ref this.flattenedCache);
            if (hit is not null && hit.Scale == Vector2.One)
            {
                return CalculateBounds(hit.Points);
            }

            // The bounds are those of the points that a flattening at scale one gives. They are taken from
            // the points as they are produced, in the same order, so the result is the same as from the
            // retained array, without allocating one or replacing a cached flattening at the render scale.
            BoundsSink sink = new();
            Flatten(this.controlPoints, Vector2.One, ref sink);
            return sink.ToBounds();
        }
    }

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
        BuilderSink output = new(new FlattenedPointBuilder(curveCount * 4));
        Flatten(controlPoints, scale, ref output);
        return output.Builder.Detach();
    }

    /// <summary>
    /// Produces the flattened points of every cubic in <paramref name="controlPoints"/> in order.
    /// </summary>
    /// <typeparam name="TSink">The receiver of the points.</typeparam>
    /// <param name="controlPoints">The bezier control points; the length is a multiple of 3 plus 1.</param>
    /// <param name="scale">The X/Y scale at which the curve is flattened.</param>
    /// <param name="output">The sink that each point is passed to.</param>
    private static void Flatten<TSink>(PointF[] controlPoints, Vector2 scale, ref TSink output)
        where TSink : struct, IPointSink
    {
        int curveCount = (controlPoints.Length - 1) / 3;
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

            // A control point that is not finite, for example after an overflow in the arc conversion or in a
            // transform, gives a curve without a shape. Its flatness test never passes, so the subdivision would
            // run to the depth limit and produce about two million points. Such a curve keeps only its end points.
            if (IsFinite(p0) && IsFinite(p1) && IsFinite(p2) && IsFinite(p3))
            {
                SubdivideAndAppend(0F, 1F, p0, p3, p0, p1, p2, p3, GetFlatnessSqrTolerance(p0, p1, p2, p3), ref output, 0);
            }

            output.Add((PointF)p3);
        }
    }

    /// <summary>
    /// Returns whether both coordinates of a point are finite.
    /// </summary>
    /// <param name="point">The point.</param>
    /// <returns><see langword="true"/> if neither coordinate is infinite or NaN.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsFinite(Vector2 point) => float.IsFinite(point.X) && float.IsFinite(point.Y);

    /// <summary>
    /// Returns the squared flatness tolerance of one cubic: <see cref="FlatnessSqrTolerance"/>, or the rounding error of
    /// the flatness test at the magnitude of the control points when that is larger.
    /// </summary>
    /// <remarks>
    /// The flatness test compares two points computed in single precision: the curve point at the middle of a span (a
    /// sum of four products) and the middle of its chord. Each carries a rounding error of a few units in the last place
    /// of the largest coordinate <c>m</c>, about <c>m × 2^-24</c> per operation, so the measured deviation can be wrong by
    /// up to about <c>8 × m × 2^-24 = m × 2^-21</c>. When that exceeds the tolerance of 1/64, the test can fail at every
    /// depth however flat the span is, and the subdivision runs to its depth limit: about two million points per cubic.
    /// The tolerance therefore never goes below that error. It changes nothing while <c>m</c> is at most 2^15 = 32768
    /// (2^15 × 2^-21 = 2^-6 = 1/64); above that, the polyline is as close to the curve as single precision can place
    /// it. Since the deviation of a span shrinks four times per level and starts at most at the size of the control
    /// polygon (a few times <c>m</c>), a span meets the tolerance within about 11 levels, so a cubic gives at most about
    /// 2^11 points.
    /// </remarks>
    /// <param name="p0">The start point of the cubic.</param>
    /// <param name="p1">The first control point of the cubic.</param>
    /// <param name="p2">The second control point of the cubic.</param>
    /// <param name="p3">The end point of the cubic.</param>
    /// <returns>The squared tolerance.</returns>
    private static float GetFlatnessSqrTolerance(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3)
    {
        Vector2 extent = Vector2.Max(Vector2.Max(Vector2.Abs(p0), Vector2.Abs(p1)), Vector2.Max(Vector2.Abs(p2), Vector2.Abs(p3)));
        float roundingError = MathF.Max(extent.X, extent.Y) * (1F / (1 << 21));
        return MathF.Max(FlatnessSqrTolerance, roundingError * roundingError);
    }

    /// <summary>
    /// Recursively subdivides the scaled cubic segment, appending midpoints in left-to-right order.
    /// </summary>
    /// <typeparam name="TSink">The receiver of the points.</typeparam>
    /// <param name="t0">The curve parameter at the start of the span.</param>
    /// <param name="t1">The curve parameter at the end of the span.</param>
    /// <param name="left">The curve point at <paramref name="t0"/>, carried down so each level evaluates one new point.</param>
    /// <param name="right">The curve point at <paramref name="t1"/>, carried down likewise.</param>
    /// <param name="p0">The start point of the cubic.</param>
    /// <param name="p1">The first control point of the cubic.</param>
    /// <param name="p2">The second control point of the cubic.</param>
    /// <param name="p3">The end point of the cubic.</param>
    /// <param name="flatnessSqrTolerance">The squared flatness tolerance of the cubic (<see cref="GetFlatnessSqrTolerance"/>).</param>
    /// <param name="output">The receiver of the appended points.</param>
    /// <param name="depth">The current recursion depth; used to bound the subdivision.</param>
    private static void SubdivideAndAppend<TSink>(
        float t0,
        float t1,
        Vector2 left,
        Vector2 right,
        Vector2 p0,
        Vector2 p1,
        Vector2 p2,
        Vector2 p3,
        float flatnessSqrTolerance,
        ref TSink output,
        int depth)
        where TSink : struct, IPointSink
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
        // Each end is halved before the sum, so two ends near the largest float do not overflow to infinity,
        // which would fail the flatness test at every depth. Halving is exact, so the midpoint is the same value.
        Vector2 chordMid = (left * 0.5F) + (right * 0.5F);
        if (depth > 0 && (mid - chordMid).LengthSquared() <= flatnessSqrTolerance)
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
    /// Appends the flattened points to a <see cref="FlattenedPointBuilder"/>.
    /// </summary>
    /// <param name="builder">The builder.</param>
    private struct BuilderSink(FlattenedPointBuilder builder) : IPointSink
    {
        /// <summary>
        /// The builder that holds the points.
        /// </summary>
        public FlattenedPointBuilder Builder = builder;

        /// <inheritdoc />
        public void Add(PointF point) => this.Builder.Add(point);
    }

    /// <summary>
    /// Accumulates the bounds of the flattened points with the same operations as <see cref="CalculateBounds"/>.
    /// </summary>
    private struct BoundsSink : IPointSink
    {
        private float minX;
        private float minY;
        private float maxX;
        private float maxY;

        /// <summary>
        /// Initializes a new instance of the <see cref="BoundsSink"/> struct.
        /// </summary>
        public BoundsSink()
        {
            this.minX = float.MaxValue;
            this.minY = float.MaxValue;
            this.maxX = float.MinValue;
            this.maxY = float.MinValue;
        }

        /// <inheritdoc />
        public void Add(PointF point)
        {
            this.minX = MathF.Min(this.minX, point.X);
            this.minY = MathF.Min(this.minY, point.Y);
            this.maxX = MathF.Max(this.maxX, point.X);
            this.maxY = MathF.Max(this.maxY, point.Y);
        }

        /// <summary>
        /// Gets the bounds of the points received.
        /// </summary>
        /// <returns>The axis-aligned bounds.</returns>
        public readonly RectangleF ToBounds() => RectangleF.FromLTRB(this.minX, this.minY, this.maxX, this.maxY);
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
