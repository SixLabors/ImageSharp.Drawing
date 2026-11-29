// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Drawing.Processing.Backends;
using SixLabors.ImageSharp.Memory;
using SixLabors.ImageSharp.PixelFormats;

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// Runs the filter of one element for one draw: it renders the content of the element off-screen, executes the primitives
/// on buffers that it owns, and returns the result as a texture to draw. A filter list is a chain of filters, each run on
/// the result of the one before.
/// </summary>
/// <remarks>
/// <para>
/// Filter space. The transform from the user space of the element to device space splits into a scale along the user
/// axes and a remainder. Filter primitives work along the user axes, so the filter runs on a pixel grid of the user space
/// scaled by that scale (see <see cref="SvgFilterRenderContext"/>), and the result draws through the remainder. For a
/// transform that only scales by positive factors and translates, the remainder is the identity: filter pixels are
/// device pixels and the result draws without resampling. For a rotation, a skew, or a reflection, the scale is the
/// length of each mapped user axis and the result draws with bilinear sampling.
/// </para>
/// <para>
/// Working area. The filter region, rounded outward to whole pixels, bounds every result: Filter Effects makes it a hard clip
/// on the inputs and the outputs of every primitive. Starting from the visible part of the region (the canvas area
/// mapped into filter space), the engine walks the graph backward and gives each result the smallest rectangle that the
/// output can depend on, through <see cref="SvgFilterPrimitive.GetInputArea"/>, clipped to the subregion of the
/// primitive. A result that nothing visible depends on is never computed, so an element far outside the canvas costs no
/// pixels.
/// </para>
/// <para>
/// Limits. When a rectangle would hold more than the pixel limit (<see cref="SvgLimits.MaxFilterPixels"/>) or have a
/// side longer than <see cref="MaxSide"/>, the filter runs at a lower scale and the result is drawn scaled up, as
/// pattern tiles do. The images alive at the same time are <c>SourceGraphic</c>, <c>SourceAlpha</c>, the results that
/// later primitives still read, the output being computed, and a converted copy of each of its inputs; a document chooses
/// how many results one primitive reads, so the plan also sums these images along the run
/// (<see cref="ComputeLivePixels"/>) and lowers the scale the same way when the sum exceeds
/// <see cref="SvgLimits.MaxFilterTotalPixels"/>. The memory of a run is then at most 4 bytes per pixel times that limit.
/// </para>
/// <para>
/// Buffers come from the memory allocator of the configuration of the canvas and return to it when their last consumer
/// has run. The buffer of the final result becomes the texture without a copy. The canvas defers its commands and a
/// retained scene keeps them, so the texture must outlive the draw call: the emitter hands it to the canvas, which
/// disposes it after the commands have rendered or moves it to the retained scene (see <see cref="SvgTexture"/>).
/// </para>
/// <para>
/// Threads. The primitives run one after another; within one primitive the rows of the output split into bands on up
/// to the degree of parallelism of the configuration (<see cref="RenderPrimitive"/>, <see cref="ForEachBand"/>), and
/// the blur splits its own passes. The images of small elements stay on the calling thread. Measured on 4 cores: the
/// bands take the chain document of the benchmark corpus at 1000 pixels from 49.4 ms to 33.5 ms, and a 16 by 16
/// convolution at 4000 pixels from about 4.7 s to about 1.7 s. The filters of small elements of one draw run at the same
/// time, each on one thread, before the emitter records them (<see cref="SvgFilterPrefetch"/>); a plan
/// (<see cref="CreatePlan"/>) gives the size of a run before it executes.
/// </para>
/// </remarks>
internal sealed class SvgFilterEngine
{
    /// <summary>
    /// The longest side of one result in pixels.
    /// </summary>
    internal const int MaxSide = 16384;

    /// <summary>
    /// The smallest amount of work, in pixels, that <see cref="ForEachBand"/> gives one band. Scheduling a band on the
    /// thread pool costs about as much as a simple pass over a few thousand pixels.
    /// </summary>
    private const int MinPixelsPerBand = 32 * 1024;

    // The filter of the chain that the engine works on.
    private SvgFilterGraph graph;

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgFilterEngine"/> class.
    /// </summary>
    /// <param name="graph">The first filter of the chain.</param>
    /// <param name="configuration">The configuration of the canvas that draws the result.</param>
    private SvgFilterEngine(SvgFilterGraph graph, Configuration configuration)
    {
        this.graph = graph;
        this.Configuration = configuration;
    }

    /// <summary>
    /// Gets the number of filter pixels per user unit along the x and the y axis.
    /// </summary>
    public Vector2 Scale { get; private set; }

    /// <summary>
    /// Gets the position of the user space origin in filter space.
    /// </summary>
    public Vector2 Translation { get; private set; }

    /// <summary>
    /// Gets the configuration of the canvas that draws the result: its memory allocator provides the buffers, its degree
    /// of parallelism bounds the threads of the primitives, and the source renders into nested canvases with it.
    /// </summary>
    public Configuration Configuration { get; }

    /// <summary>
    /// Gets the allocator of the buffers.
    /// </summary>
    public MemoryAllocator Allocator => this.Configuration.MemoryAllocator;

    /// <summary>
    /// Runs a filter for one draw.
    /// </summary>
    /// <param name="node">The filter node data.</param>
    /// <param name="userToDevice">The transform from the user space of the filtered element to device space.</param>
    /// <param name="visible">The device rectangle that can show the result.</param>
    /// <param name="maxPixels">The largest number of pixels of one result.</param>
    /// <param name="configuration">The configuration of the canvas that draws the result.</param>
    /// <param name="texture">When this method returns <see langword="true"/>, contains the result, premultiplied sRGB, in a pooled buffer of the allocator of <paramref name="configuration"/>. The caller owns it and disposes it once nothing samples it.</param>
    /// <param name="textureToDevice">When this method returns <see langword="true"/>, contains the transform from the texels of the result to device space.</param>
    /// <returns><see langword="true"/> if the result has pixels to draw; otherwise, <see langword="false"/>.</returns>
    public static bool TryRender(
        SvgFilterNode node,
        Matrix3x2 userToDevice,
        RectangleF visible,
        int maxPixels,
        Configuration configuration,
        out SvgTexture? texture,
        out Matrix3x2 textureToDevice)
    {
        Plan? plan = CreatePlan(node, userToDevice, visible, maxPixels);
        if (plan is null)
        {
            texture = null;
            textureToDevice = default;
            return false;
        }

        return plan.TryRun(configuration, out texture, out textureToDevice);
    }

    /// <summary>
    /// Plans a filter for one draw: the scale of filter space and the area of every result, lowered until every result
    /// fits the limits. Planning reads only the filter and the arguments, so it can run before the filter does, and
    /// the run of the plan gives what <see cref="TryRender"/> gives with the same arguments.
    /// </summary>
    /// <param name="node">The filter node data.</param>
    /// <param name="userToDevice">The transform from the user space of the filtered element to device space.</param>
    /// <param name="visible">The device rectangle that can show the result.</param>
    /// <param name="maxPixels">The largest number of pixels of one result.</param>
    /// <returns>The plan, or <see langword="null"/> when the filter has nothing to draw.</returns>
    internal static Plan? CreatePlan(
        SvgFilterNode node,
        Matrix3x2 userToDevice,
        RectangleF visible,
        int maxPixels)
    {
        // Split the transform into the scale along the user axes and the remainder. With row vectors, the user x axis
        // maps to (M11, M12) and the user y axis to (M21, M22).
        Matrix3x2 m = userToDevice;
        Vector2 scale;
        Vector2 translation;
        Matrix3x2 filterToDevice;
        if (m.M12 == 0F && m.M21 == 0F && m.M11 > 0F && m.M22 > 0F)
        {
            scale = new Vector2(m.M11, m.M22);
            translation = new Vector2(m.M31, m.M32);
            filterToDevice = Matrix3x2.Identity;
        }
        else
        {
            scale = new Vector2(MathF.Sqrt((m.M11 * m.M11) + (m.M12 * m.M12)), MathF.Sqrt((m.M21 * m.M21) + (m.M22 * m.M22)));
            translation = Vector2.Zero;
            filterToDevice = Matrix3x2.CreateScale(1F / scale.X, 1F / scale.Y) * m;
        }

        // A transform that is not invertible collapses the element, which then draws nothing.
        if (!(scale.X > 0F) || !(scale.Y > 0F) || !float.IsFinite(scale.X) || !float.IsFinite(scale.Y)
            || !Matrix3x2.Invert(filterToDevice, out Matrix3x2 deviceToFilter))
        {
            return null;
        }

        SvgFilterGraph[] graphs = node.Graphs;
        int count = graphs.Length;

        // The planning engine has no configuration: the areas depend only on the scale and the filter.
        SvgFilterEngine engine = new(graphs[0], null!);
        RectangleF visibleFilter = TransformBounds(visible, deviceToFilter);
        Rectangle[][] areas = new Rectangle[count][];
        Rectangle[][] subregions = new Rectangle[count][];
        Rectangle[] regions = new Rectangle[count];
        Rectangle[] sourceAreas = new Rectangle[count];
        int maxPrimitives = 0;
        for (int g = 0; g < count; g++)
        {
            areas[g] = new Rectangle[graphs[g].Primitives.Length];
            subregions[g] = new Rectangle[graphs[g].Primitives.Length];
            maxPrimitives = Math.Max(maxPrimitives, graphs[g].Primitives.Length);
        }

        // The scratch space of the live pixel count, sized for the largest graph and shared by every graph and round.
        long[] pixelScratch = new long[maxPrimitives];
        int[] copiedScratch = new int[maxPrimitives];

        // Lower the scale until every result fits the limits. The reach of the primitives scales with the scale, so the
        // areas shrink about in proportion; a few rounds settle it.
        long maxTotalPixels = node.MaxTotalPixels;
        int first;
        for (int round = 0; ; round++)
        {
            engine.Scale = scale;
            engine.Translation = translation;

            // Walk the chain backward: the source area that a filter reads is the output area that the filter before it
            // must produce. A filter whose output nothing needs, and the filters before it, do not run.
            RectangleF needed = visibleFilter;
            long largest = 0;
            int longestSide = 0;
            first = count;
            for (int g = count - 1; g >= 0; g--)
            {
                engine.graph = graphs[g];
                regions[g] = engine.GetFilterRegion();
                long size = engine.ComputeAreas(regions[g], needed, areas[g], subregions[g], out sourceAreas[g], out int side);
                if (size == 0)
                {
                    break;
                }

                first = g;
                largest = Math.Max(largest, size);
                longestSide = Math.Max(longestSide, side);
                if (sourceAreas[g].IsEmpty)
                {
                    break;
                }

                needed = sourceAreas[g];
            }

            if (first == count)
            {
                return null;
            }

            // The images that each filter keeps alive at the same time, with the result of the filter before it, which
            // is its source and stays alive while it runs.
            long total = 0;
            long previous = 0;
            for (int g = first; g < count; g++)
            {
                engine.graph = graphs[g];
                total = Math.Max(total, engine.ComputeLivePixels(areas[g], sourceAreas[g], previous, pixelScratch, copiedScratch));
                previous = (long)areas[g][^1].Width * areas[g][^1].Height;
            }

            if ((largest <= maxPixels && total <= maxTotalPixels && longestSide <= MaxSide) || round == 4)
            {
                if (largest > maxPixels || total > maxTotalPixels || longestSide > MaxSide)
                {
                    // The rounds did not settle, which needs a reach that grows faster than the scale shrinks. The
                    // result is not computed rather than exceeding the limit.
                    return null;
                }

                return new Plan(node, first, regions, areas, subregions, sourceAreas, scale, translation, filterToDevice, largest);
            }

            // The areas, and with them the sums of areas, shrink with the square of the scale.
            float factor = MathF.Min(
                MathF.Min(MathF.Sqrt(maxPixels / (float)largest), MathF.Sqrt(maxTotalPixels / (float)total)),
                MaxSide / (float)longestSide) * 0.99F;
            scale *= factor;
            translation *= factor;
            visibleFilter = new RectangleF(visibleFilter.X * factor, visibleFilter.Y * factor, visibleFilter.Width * factor, visibleFilter.Height * factor);
            filterToDevice = Matrix3x2.CreateScale(1F / factor) * filterToDevice;
        }
    }

    /// <summary>
    /// Runs an action over the items of a range in bands, on up to the degree of parallelism of a configuration. A band
    /// is a contiguous range of items; the bands cover the range once.
    /// </summary>
    /// <remarks>
    /// A band gets at least <see cref="MinPixelsPerBand"/> pixels of work, so the small images of small elements, such as
    /// the shadows of a diagram, run inline on the calling thread without the cost of scheduling. The action must only
    /// write data of its own items and allocate its own scratch memory.
    /// </remarks>
    /// <param name="configuration">The configuration whose degree of parallelism applies.</param>
    /// <param name="count">The number of items, such as rows or column strips.</param>
    /// <param name="pixelsPerItem">The number of pixels that one item processes, which sizes the bands.</param>
    /// <param name="action">The action, called with the first item of a band and the item after its last one.</param>
    internal static void ForEachBand(Configuration configuration, int count, long pixelsPerItem, Action<int, int> action)
    {
        long work = count * Math.Max(pixelsPerItem, 1);
        int bands = ParallelExecutionHelper.GetPartitionCount(
            configuration.MaxDegreeOfParallelism,
            count,
            (int)Math.Min(work / MinPixelsPerBand, int.MaxValue));

        if (bands <= 1)
        {
            action(0, count);
            return;
        }

        _ = Parallel.For(0, bands, ParallelExecutionHelper.CreateParallelOptions(configuration.MaxDegreeOfParallelism, bands), band =>
        {
            int first = (int)((long)count * band / bands);
            int last = (int)((long)count * (band + 1) / bands);
            action(first, last);
        });
    }

    /// <summary>
    /// Returns the width of the column chunks of a separable primitive whose horizontal pass writes an intermediate image
    /// of the output columns over the input rows that the vertical pass reads.
    /// </summary>
    /// <remarks>
    /// A wide and low output that reads a narrow and tall input would need an intermediate image of the width of the one
    /// times the height of the other, far more pixels than either image, which the pixel limit of the engine bounds. So
    /// the primitive computes the output in chunks of columns whose intermediate image has at most as many pixels as the
    /// larger of the two images, rounded down to a multiple of <paramref name="step"/> and at least
    /// <paramref name="step"/> columns. An output that is not wider than its input is one chunk.
    /// </remarks>
    /// <param name="area">The output area.</param>
    /// <param name="source">The input area.</param>
    /// <param name="rows">The number of rows of the intermediate image; greater than 0.</param>
    /// <param name="step">The column count that a chunk is a multiple of, such as the strip width of a vertical pass.</param>
    /// <returns>The chunk width; the width of <paramref name="area"/> when the output is one chunk.</returns>
    internal static int GetChunkWidth(Rectangle area, Rectangle source, int rows, int step)
    {
        long budget = Math.Max((long)area.Width * area.Height, (long)source.Width * source.Height);
        long columns = budget / rows;
        return columns >= area.Width ? area.Width : (int)Math.Max(columns / step * step, step);
    }

    /// <summary>
    /// Renders a document into a transparent image of filter space and premultiplies the result. See
    /// <see cref="SvgFilterRenderContext.RenderDocument"/>.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="documentToUser">The transform from the user space of the document to the user space of the filtered element; it only scales and translates.</param>
    /// <param name="target">The transparent image that receives the pixels.</param>
    public void RenderDocument(SvgDocument document, Matrix3x2 documentToUser, SvgFilterImage target)
    {
        if (target.IsEmpty)
        {
            return;
        }

        Rectangle area = target.Area;
        Matrix3x2 viewport = documentToUser
            * new Matrix3x2(this.Scale.X, 0F, 0F, this.Scale.Y, this.Translation.X - area.X, this.Translation.Y - area.Y);

        // The canvas draws straight alpha into the pooled pixels of the image through an image that wraps them; the
        // wrapper does not own the memory, so disposing it leaves the pixels to the target.
        using (Image<Rgba32> image = Image.WrapMemory<Rgba32>(this.Configuration, target.Memory, area.Width, area.Height))
        {
            using DrawingCanvas canvas = image.Frames.RootFrame.CreateCanvas(this.Configuration, new DrawingOptions());
            SvgEmitter.Draw(canvas, document, viewport, new RectangleF(0F, 0F, area.Width, area.Height));
        }

        Span<Rgba32> pixels = target.Pixels;
        for (int i = 0; i < pixels.Length; i++)
        {
            ref Rgba32 pixel = ref pixels[i];
            byte a = pixel.A;
            if (a == 255)
            {
                continue;
            }

            pixel.R = SvgFilterColor.Multiply(pixel.R, a);
            pixel.G = SvgFilterColor.Multiply(pixel.G, a);
            pixel.B = SvgFilterColor.Multiply(pixel.B, a);
        }
    }

    /// <summary>
    /// Returns the axis-aligned bounding box of a transformed rectangle.
    /// </summary>
    /// <param name="rectangle">The rectangle.</param>
    /// <param name="transform">The transform.</param>
    /// <returns>The bounding box.</returns>
    private static RectangleF TransformBounds(RectangleF rectangle, Matrix3x2 transform)
    {
        Vector2 a = Vector2.Transform(new Vector2(rectangle.Left, rectangle.Top), transform);
        Vector2 b = Vector2.Transform(new Vector2(rectangle.Right, rectangle.Top), transform);
        Vector2 c = Vector2.Transform(new Vector2(rectangle.Left, rectangle.Bottom), transform);
        Vector2 d = Vector2.Transform(new Vector2(rectangle.Right, rectangle.Bottom), transform);
        Vector2 min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
        Vector2 max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        return RectangleF.FromLTRB(min.X, min.Y, max.X, max.Y);
    }

    /// <summary>
    /// Rounds a rectangle of filter space outward to whole pixels: a pixel belongs to the rectangle when any part of it
    /// does. Chromium rounds the filter region and the primitive subregions this way. An edge within 1/256 of a pixel
    /// boundary counts as on it, so that float rounding does not add a row or column: the default region of a 100 unit
    /// box ends at 40 + 1.2F * 100 = 160.0000048, which at scale 2.5 would reach into pixel 400.
    /// </summary>
    /// <param name="rectangle">The rectangle.</param>
    /// <returns>The pixel rectangle, empty for an empty or non-finite rectangle.</returns>
    private static Rectangle ToPixelsOutward(RectangleF rectangle)
    {
        // The clamp keeps the edges and the width (at most 2^30) in the range of int, so a region far larger than any
        // image, such as a user space region of 2e9 units, stays a valid rectangle and the working area is cut from it.
        const float limit = 1 << 29;
        const float tolerance = 1F / 256F;
        float left = MathF.Floor(Math.Clamp(rectangle.Left + tolerance, -limit, limit));
        float top = MathF.Floor(Math.Clamp(rectangle.Top + tolerance, -limit, limit));
        float right = MathF.Ceiling(Math.Clamp(rectangle.Right - tolerance, -limit, limit));
        float bottom = MathF.Ceiling(Math.Clamp(rectangle.Bottom - tolerance, -limit, limit));
        if (!(right > left) || !(bottom > top))
        {
            return Rectangle.Empty;
        }

        return Rectangle.FromLTRB((int)left, (int)top, (int)right, (int)bottom);
    }

    /// <summary>
    /// Returns the intersection of two pixel rectangles, or an empty rectangle.
    /// </summary>
    /// <param name="a">The first rectangle.</param>
    /// <param name="b">The second rectangle.</param>
    /// <returns>The intersection.</returns>
    private static Rectangle Intersect(Rectangle a, Rectangle b)
    {
        Rectangle result = Rectangle.Intersect(a, b);
        return result.Width > 0 && result.Height > 0 ? result : Rectangle.Empty;
    }

    /// <summary>
    /// Returns the union of two pixel rectangles, either of which can be empty.
    /// </summary>
    /// <param name="a">The first rectangle.</param>
    /// <param name="b">The second rectangle.</param>
    /// <returns>The union.</returns>
    private static Rectangle Union(Rectangle a, Rectangle b)
        => a.IsEmpty ? b : b.IsEmpty ? a : Rectangle.Union(a, b);

    /// <summary>
    /// Returns the filter region in filter space at the current scale.
    /// </summary>
    /// <returns>The region in whole pixels.</returns>
    private Rectangle GetFilterRegion()
        => ToPixelsOutward(new SvgFilterRenderContext(this, default, default, default, default).ToFilter(this.graph.Region));

    /// <summary>
    /// Walks the graph backward from the visible output and computes the area of every result.
    /// </summary>
    /// <param name="region">The filter region in filter space.</param>
    /// <param name="visible">The visible rectangle in filter space.</param>
    /// <param name="areas">Receives the area of each result; empty for a result that is not needed.</param>
    /// <param name="subregions">Receives the subregion of each primitive in filter space, clipped to the filter region.</param>
    /// <param name="sourceArea">Receives the area of <c>SourceGraphic</c> that the primitives read.</param>
    /// <param name="longestSide">Receives the longest side of all areas.</param>
    /// <returns>The pixel count of the largest area, or 0 when the output is empty.</returns>
    private long ComputeAreas(Rectangle region, RectangleF visible, Rectangle[] areas, Rectangle[] subregions, out Rectangle sourceArea, out int longestSide)
    {
        SvgFilterPrimitive[] primitives = this.graph.Primitives;
        sourceArea = Rectangle.Empty;
        longestSide = 0;
        long largest = 0;
        Array.Clear(areas);
        areas[^1] = Intersect(ToPixelsOutward(visible), region);

        for (int i = primitives.Length - 1; i >= 0; i--)
        {
            SvgFilterPrimitive primitive = primitives[i];
            SvgFilterRenderContext context = new(this, region, default, primitive.ColorSpace, primitive.ColorSpace);
            subregions[i] = Intersect(ToPixelsOutward(context.ToFilter(primitive.Subregion)), region);
            Rectangle area = Intersect(areas[i], subregions[i]);
            areas[i] = area;
            if (area.IsEmpty)
            {
                continue;
            }

            largest = Math.Max(largest, (long)area.Width * area.Height);
            longestSide = Math.Max(longestSide, Math.Max(area.Width, area.Height));
            context = new SvgFilterRenderContext(this, region, subregions[i], primitive.ColorSpace, primitive.ColorSpace);
            ReadOnlySpan<int> inputs = primitive.Inputs;
            for (int k = 0; k < inputs.Length; k++)
            {
                // The filter region clips every input, the standard inputs included.
                Rectangle inputArea = Intersect(primitive.GetInputArea(k, area, in context), region);
                if (inputs[k] >= 0)
                {
                    areas[inputs[k]] = Union(areas[inputs[k]], inputArea);
                }
                else
                {
                    sourceArea = Union(sourceArea, inputArea);
                }
            }
        }

        if (!sourceArea.IsEmpty)
        {
            largest = Math.Max(largest, (long)sourceArea.Width * sourceArea.Height);
            longestSide = Math.Max(longestSide, Math.Max(sourceArea.Width, sourceArea.Height));
        }

        return areas[^1].IsEmpty ? 0 : largest;
    }

    /// <summary>
    /// Returns the largest number of pixels of the images that <see cref="Execute"/> keeps alive at the same time for the
    /// current graph and the areas of a plan.
    /// </summary>
    /// <remarks>
    /// The walk follows the allocations and releases of <see cref="Execute"/>: <c>SourceGraphic</c> from its first reader
    /// to its last one (or the first reader of <c>SourceAlpha</c>, which derives from it), <c>SourceAlpha</c> from its first
    /// reader to its last one, each result from its primitive to its last consumer, and, while a primitive runs, its output
    /// and a converted copy of each distinct input other than <c>SourceAlpha</c> (a primitive that handles color spaces
    /// converts as it reads and makes no copies). The copies are an upper bound: an input that is already in the color
    /// space of the primitive, or that has only alpha, is not copied.
    /// </remarks>
    /// <param name="areas">The area of each result; empty for a result that is not computed.</param>
    /// <param name="sourceArea">The area of <c>SourceGraphic</c> and <c>SourceAlpha</c>.</param>
    /// <param name="previousPixels">The pixels of the result of the previous filter of a chain, which stays alive during the run.</param>
    /// <param name="pixelScratch">
    /// Scratch space with at least one entry per primitive of the graph. The method overwrites the entries it uses, so the
    /// caller can pass the same space for every graph and round of a plan.
    /// </param>
    /// <param name="copiedScratch">Scratch space with at least one entry per primitive of the graph, used as <paramref name="pixelScratch"/>.</param>
    /// <returns>The pixel count.</returns>
    private long ComputeLivePixels(Rectangle[] areas, Rectangle sourceArea, long previousPixels, Span<long> pixelScratch, Span<int> copiedScratch)
    {
        SvgFilterPrimitive[] primitives = this.graph.Primitives;
        int[] lastUse = this.graph.LastUse;

        // The pixels of each result until it is released, and the last primitive that counted it as a copy, so an input
        // that a primitive names several times counts once.
        Span<long> pixels = pixelScratch[..primitives.Length];
        Span<int> copiedBy = copiedScratch[..primitives.Length];
        for (int i = 0; i < primitives.Length; i++)
        {
            pixels[i] = (long)areas[i].Width * areas[i].Height;
            copiedBy[i] = -1;
        }

        // The same release points of the standard inputs as in Execute.
        GetSourceReleases(primitives, areas, out int lastGraphic, out int lastAlpha);

        long sourcePixels = (long)sourceArea.Width * sourceArea.Height;
        bool graphicAlive = false;
        bool alphaAlive = false;
        long live = previousPixels;
        long peak = live;
        for (int i = 0; i < primitives.Length; i++)
        {
            SvgFilterPrimitive primitive = primitives[i];
            ReadOnlySpan<int> inputs = primitive.Inputs;
            if (!areas[i].IsEmpty)
            {
                long copies = 0;
                bool graphicCopied = false;
                foreach (int input in inputs)
                {
                    if (input == SvgFilterPrimitive.SourceGraphic || input == SvgFilterPrimitive.SourceAlpha)
                    {
                        if (!graphicAlive)
                        {
                            graphicAlive = true;
                            live += sourcePixels;
                        }

                        if (input == SvgFilterPrimitive.SourceAlpha && !alphaAlive)
                        {
                            alphaAlive = true;
                            live += sourcePixels;
                        }

                        if (input == SvgFilterPrimitive.SourceGraphic && !graphicCopied && !primitive.HandlesColorSpaces)
                        {
                            graphicCopied = true;
                            copies += sourcePixels;
                        }
                    }
                    else if (copiedBy[input] != i && !primitive.HandlesColorSpaces)
                    {
                        copiedBy[input] = i;
                        copies += pixels[input];
                    }
                }

                peak = Math.Max(peak, live + pixels[i] + copies);
                live += pixels[i];
            }

            // Release the results whose last consumer has run. A released result has no pixels left, so an input that
            // the primitive names again releases nothing.
            foreach (int input in inputs)
            {
                if (input >= 0 && lastUse[input] == i)
                {
                    live -= pixels[input];
                    pixels[input] = 0;
                }
            }

            if (i == lastGraphic && graphicAlive)
            {
                live -= sourcePixels;
                graphicAlive = false;
            }

            if (i == lastAlpha && alphaAlive)
            {
                live -= sourcePixels;
                alphaAlive = false;
            }
        }

        return peak;
    }

    /// <summary>
    /// Returns the last primitive that reads each standard input, so its image can be released after it.
    /// </summary>
    /// <remarks>
    /// <see cref="Execute"/> releases the images at these points and <see cref="ComputeLivePixels"/> counts them the same
    /// way. <c>SourceAlpha</c> derives from <c>SourceGraphic</c>, so <c>SourceGraphic</c> stays until the first reader of
    /// <c>SourceAlpha</c> has run. A primitive whose area is empty does not run and reads nothing, so it does not count:
    /// otherwise <c>SourceGraphic</c> could be released at such a primitive and rendered a second time for a later reader
    /// of <c>SourceAlpha</c>.
    /// </remarks>
    /// <param name="primitives">The primitives of the graph.</param>
    /// <param name="areas">The area of each result; empty for a primitive that does not run.</param>
    /// <param name="lastGraphic">When this method returns, contains the primitive after which <c>SourceGraphic</c> is released, or -1.</param>
    /// <param name="lastAlpha">When this method returns, contains the last reader of <c>SourceAlpha</c>, or -1.</param>
    private static void GetSourceReleases(SvgFilterPrimitive[] primitives, Rectangle[] areas, out int lastGraphic, out int lastAlpha)
    {
        lastGraphic = -1;
        lastAlpha = -1;
        int firstAlpha = -1;
        for (int i = 0; i < primitives.Length; i++)
        {
            if (areas[i].IsEmpty)
            {
                continue;
            }

            foreach (int input in primitives[i].Inputs)
            {
                lastGraphic = input == SvgFilterPrimitive.SourceGraphic ? i : lastGraphic;
                lastAlpha = input == SvgFilterPrimitive.SourceAlpha ? i : lastAlpha;
                firstAlpha = input == SvgFilterPrimitive.SourceAlpha && firstAlpha < 0 ? i : firstAlpha;
            }
        }

        lastGraphic = Math.Max(lastGraphic, firstAlpha);
    }

    /// <summary>
    /// Renders the source and executes the primitives in order.
    /// </summary>
    /// <param name="content">The content of the filtered element for the first filter of a chain, or <see langword="null"/>.</param>
    /// <param name="previous">The result of the previous filter of a chain, which is the source of this one, or <see langword="null"/>.</param>
    /// <param name="region">The filter region in filter space.</param>
    /// <param name="areas">The area of each result.</param>
    /// <param name="subregions">The subregion of each primitive in filter space.</param>
    /// <param name="sourceArea">The area of <c>SourceGraphic</c> that the primitives read.</param>
    /// <returns>The result of the last primitive, which the caller disposes, or <see langword="null"/> when it is empty.</returns>
    private SvgFilterImage? Execute(
        SvgDocument? content,
        SvgFilterImage? previous,
        Rectangle region,
        Rectangle[] areas,
        Rectangle[] subregions,
        Rectangle sourceArea)
    {
        SvgFilterPrimitive[] primitives = this.graph.Primitives;
        int[] lastUse = this.graph.LastUse;
        SvgFilterImage?[] results = new SvgFilterImage?[primitives.Length];
        SvgFilterImage? sourceGraphic = null;
        SvgFilterImage? sourceAlpha = null;
        SvgFilterImage?[] inputImages = new SvgFilterImage?[4];
        List<SvgFilterImage> temporaries = [];
        GetSourceReleases(primitives, areas, out int lastGraphic, out int lastAlpha);

        try
        {
            for (int i = 0; i < primitives.Length; i++)
            {
                SvgFilterPrimitive primitive = primitives[i];
                Rectangle area = areas[i];
                ReadOnlySpan<int> inputs = primitive.Inputs;
                if (!area.IsEmpty)
                {
                    if (inputImages.Length < inputs.Length)
                    {
                        inputImages = new SvgFilterImage?[inputs.Length];
                    }

                    for (int k = 0; k < inputs.Length; k++)
                    {
                        int input = inputs[k];
                        if (input == SvgFilterPrimitive.SourceGraphic || input == SvgFilterPrimitive.SourceAlpha)
                        {
                            sourceGraphic ??= this.RenderSource(content, previous, sourceArea);
                            if (input == SvgFilterPrimitive.SourceAlpha)
                            {
                                sourceAlpha ??= this.CreateSourceAlpha(sourceGraphic);
                            }

                            inputImages[k] = input == SvgFilterPrimitive.SourceGraphic ? sourceGraphic : sourceAlpha;
                        }
                        else
                        {
                            inputImages[k] = results[input] ??= new SvgFilterImage(this.Allocator, Rectangle.Empty, primitives[input].ColorSpace);
                        }
                    }

                    // A primitive that handles color spaces converts on its own, in floating point, and the result of the
                    // last primitive is then written in sRGB directly, so it needs no final conversion.
                    SvgColorInterpolation space = primitive.HandlesColorSpaces
                        ? (i == primitives.Length - 1 ? SvgColorInterpolation.SRgb : primitive.ColorSpace)
                        : this.PrepareInputs(primitive, inputImages.AsSpan(0, inputs.Length), temporaries);
                    SvgFilterImage output = new(this.Allocator, area, space);
                    results[i] = output;
                    SvgFilterRenderContext context = new(this, region, subregions[i], primitive.ColorSpace, space);
                    this.RenderPrimitive(primitive, in context, inputImages.AsSpan(0, inputs.Length)!, output);
                    output.IsAlphaOnly = primitive.PreservesAlphaOnly && AreAlphaOnly(inputImages.AsSpan(0, inputs.Length));

                    foreach (SvgFilterImage temporary in temporaries)
                    {
                        temporary.Dispose();
                    }

                    temporaries.Clear();

                    // Only the entries of this primitive are set. The array keeps the length of the longest input list,
                    // so clearing all of it for every primitive would cost that length times the number of primitives.
                    inputImages.AsSpan(0, inputs.Length).Clear();
                }

                // Release the results whose last consumer has run.
                foreach (int input in inputs)
                {
                    if (input >= 0 && lastUse[input] == i)
                    {
                        results[input]?.Dispose();
                        results[input] = null;
                    }
                }

                if (i == lastGraphic && sourceGraphic is not null)
                {
                    sourceGraphic.Dispose();
                    sourceGraphic = null;
                }

                if (i == lastAlpha && sourceAlpha is not null)
                {
                    sourceAlpha.Dispose();
                    sourceAlpha = null;
                }
            }

            SvgFilterImage? result = results[^1];
            results[^1] = null;
            if (result is null || result.IsEmpty)
            {
                result?.Dispose();
                return null;
            }

            return result;
        }
        finally
        {
            foreach (SvgFilterImage? image in results)
            {
                image?.Dispose();
            }

            foreach (SvgFilterImage temporary in temporaries)
            {
                temporary.Dispose();
            }

            sourceGraphic?.Dispose();
            sourceAlpha?.Dispose();
        }
    }

    /// <summary>
    /// Runs a primitive over its output: in bands of rows on up to the configured number of threads when the primitive
    /// allows it (<see cref="SvgFilterPrimitive.CanRenderInBands"/>) and the output is large enough, otherwise in one
    /// call. Each band writes only its own rows, so the result does not depend on the number of threads.
    /// </summary>
    /// <param name="primitive">The primitive.</param>
    /// <param name="context">The context of the primitive.</param>
    /// <param name="inputs">The input images.</param>
    /// <param name="output">The output image.</param>
    private void RenderPrimitive(SvgFilterPrimitive primitive, in SvgFilterRenderContext context, ReadOnlySpan<SvgFilterImage> inputs, SvgFilterImage output)
    {
        Rectangle area = output.Area;
        if (!primitive.CanRenderInBands)
        {
            primitive.Render(in context, inputs, output);
            return;
        }

        // The lambda cannot capture spans or an in parameter: it gets copies.
        SvgFilterImage[] images = inputs.ToArray();
        SvgFilterRenderContext copy = context;
        ForEachBand(this.Configuration, area.Height, area.Width, (first, last) =>
        {
            if (first == 0 && last == area.Height)
            {
                primitive.Render(in copy, images, output);
                return;
            }

            using SvgFilterImage band = output.GetBand(area.Top + first, area.Top + last);
            primitive.Render(in copy, images, band);
        });
    }

    /// <summary>
    /// Returns whether every input image has only zero color channels. An empty image is transparent black, so it counts.
    /// </summary>
    /// <param name="inputs">The input images.</param>
    /// <returns><see langword="true"/> if every input is alpha-only or empty.</returns>
    private static bool AreAlphaOnly(ReadOnlySpan<SvgFilterImage?> inputs)
    {
        foreach (SvgFilterImage? input in inputs)
        {
            if (!input!.IsAlphaOnly && !input.IsEmpty)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Brings the inputs of a primitive into the color space it computes in, and returns the color space of its output.
    /// An input that needs another color space is converted into a copy, because other primitives can still read it.
    /// </summary>
    /// <param name="primitive">The primitive.</param>
    /// <param name="inputs">The input images; converted copies replace entries.</param>
    /// <param name="temporaries">Receives the copies, which the caller disposes after the primitive has run.</param>
    /// <returns>The color space of the output.</returns>
    private SvgColorInterpolation PrepareInputs(SvgFilterPrimitive primitive, Span<SvgFilterImage?> inputs, List<SvgFilterImage> temporaries)
    {
        SvgColorInterpolation target = primitive.ColorSpace;
        if (primitive.PreservesColorSpace)
        {
            // A primitive that only moves or stacks pixels works in the space of its inputs, when they agree. Empty
            // inputs have no pixels, so their tag does not matter.
            SvgColorInterpolation? common = null;
            bool mixed = false;
            foreach (SvgFilterImage? input in inputs)
            {
                if (!input!.IsEmpty)
                {
                    mixed |= common is not null && common != input.ColorSpace;
                    common ??= input.ColorSpace;
                }
            }

            if (!mixed)
            {
                return common ?? target;
            }
        }

        // An image that several inputs name (the same result in two feMergeNode elements, or in and in2) is converted
        // once: every such input takes the same copy, so the copies of one primitive are at most its distinct inputs
        // and not its input count, which a document chooses freely. The first pair is held in locals; a table is
        // created only for a primitive with a second distinct image to convert.
        SvgFilterImage? firstSource = null;
        SvgFilterImage? firstCopy = null;
        Dictionary<SvgFilterImage, SvgFilterImage>? copies = null;
        for (int k = 0; k < inputs.Length; k++)
        {
            SvgFilterImage input = inputs[k]!;
            if (input.IsEmpty || input.ColorSpace == target)
            {
                continue;
            }

            if (input.IsAlphaOnly)
            {
                // The conversion would not change a pixel of an image whose color channels are all 0, so a view with
                // the tag of the target stands for the converted copy, without the copy.
                SvgFilterImage view = input.ViewAs(target);
                temporaries.Add(view);
                inputs[k] = view;
                continue;
            }

            if (ReferenceEquals(input, firstSource))
            {
                inputs[k] = firstCopy;
                continue;
            }

            if (copies is not null && copies.TryGetValue(input, out SvgFilterImage? converted))
            {
                inputs[k] = converted;
                continue;
            }

            SvgFilterImage copy = new(this.Allocator, input.Area, input.ColorSpace);
            temporaries.Add(copy);
            input.Pixels.CopyTo(copy.Pixels);
            SvgFilterColor.Convert(copy, target);
            inputs[k] = copy;
            if (firstSource is null)
            {
                firstSource = input;
                firstCopy = copy;
            }
            else
            {
                (copies ??= new Dictionary<SvgFilterImage, SvgFilterImage>(ReferenceEqualityComparer.Instance)).Add(input, copy);
            }
        }

        return target;
    }

    /// <summary>
    /// Renders <c>SourceGraphic</c>: the content of the element, or the result of the previous filter of a chain, clipped
    /// to the area that the primitives read, which lies inside the filter region.
    /// </summary>
    /// <param name="content">The content, or <see langword="null"/> when the element has nothing to draw or the filter is not the first of a chain.</param>
    /// <param name="previous">The sRGB result of the previous filter of a chain, or <see langword="null"/>.</param>
    /// <param name="area">The area in filter space.</param>
    /// <returns>The image, premultiplied sRGB.</returns>
    private SvgFilterImage RenderSource(SvgDocument? content, SvgFilterImage? previous, Rectangle area)
    {
        if (content is null && previous is null)
        {
            return new SvgFilterImage(this.Allocator, Rectangle.Empty, SvgColorInterpolation.SRgb);
        }

        SvgFilterImage image = new(this.Allocator, area, SvgColorInterpolation.SRgb);
        if (content is not null)
        {
            this.RenderDocument(content, Matrix3x2.Identity, image);
            return image;
        }

        // The copy clips the previous result to the area, so no primitive reads it outside the filter region.
        for (int y = area.Top; y < area.Bottom; y++)
        {
            previous!.CopyRow(y, area.Left, image.GetRow(y));
        }

        return image;
    }

    /// <summary>
    /// Derives <c>SourceAlpha</c> from <c>SourceGraphic</c>: the same alpha with black color channels.
    /// </summary>
    /// <param name="source">The <c>SourceGraphic</c> image.</param>
    /// <returns>The image.</returns>
    private SvgFilterImage CreateSourceAlpha(SvgFilterImage source)
    {
        SvgFilterImage image = new(this.Allocator, source.Area, SvgColorInterpolation.SRgb) { IsAlphaOnly = true };
        Span<Rgba32> target = image.Pixels;
        ReadOnlySpan<Rgba32> pixels = source.Pixels;
        for (int i = 0; i < pixels.Length; i++)
        {
            target[i] = new Rgba32(0, 0, 0, pixels[i].A);
        }

        return image;
    }

    /// <summary>
    /// The plan of a filter for one draw (<see cref="CreatePlan"/>): the scale of filter space, the first filter of the
    /// chain that runs, and the areas of its results.
    /// </summary>
    internal sealed class Plan
    {
        private readonly SvgFilterNode node;
        private readonly int first;
        private readonly Rectangle[] regions;
        private readonly Rectangle[][] areas;
        private readonly Rectangle[][] subregions;
        private readonly Rectangle[] sourceAreas;
        private readonly Vector2 scale;
        private readonly Vector2 translation;
        private readonly Matrix3x2 filterToDevice;

        /// <summary>
        /// Initializes a new instance of the <see cref="Plan"/> class.
        /// </summary>
        /// <param name="node">The filter node data.</param>
        /// <param name="first">The first filter of the chain that runs.</param>
        /// <param name="regions">The filter region of each filter of the chain in filter space.</param>
        /// <param name="areas">The area of each result of each filter.</param>
        /// <param name="subregions">The subregion of each primitive of each filter.</param>
        /// <param name="sourceAreas">The area of <c>SourceGraphic</c> that each filter reads.</param>
        /// <param name="scale">The number of filter pixels per user unit.</param>
        /// <param name="translation">The position of the user space origin in filter space.</param>
        /// <param name="filterToDevice">The transform from filter space to device space.</param>
        /// <param name="largestPixels">The pixel count of the largest result of the run.</param>
        public Plan(
            SvgFilterNode node,
            int first,
            Rectangle[] regions,
            Rectangle[][] areas,
            Rectangle[][] subregions,
            Rectangle[] sourceAreas,
            Vector2 scale,
            Vector2 translation,
            Matrix3x2 filterToDevice,
            long largestPixels)
        {
            this.node = node;
            this.first = first;
            this.regions = regions;
            this.areas = areas;
            this.subregions = subregions;
            this.sourceAreas = sourceAreas;
            this.scale = scale;
            this.translation = translation;
            this.filterToDevice = filterToDevice;
            this.LargestPixels = largestPixels;
        }

        /// <summary>
        /// Gets the pixel count of the largest result of the run: of the first filter that runs and of every later
        /// one. It is at most the pixel limit of the plan.
        /// </summary>
        public long LargestPixels { get; }

        /// <summary>
        /// Runs the plan.
        /// </summary>
        /// <param name="configuration">The configuration: its allocator provides the buffers, its degree of parallelism bounds the threads of the primitives, and the source renders into nested canvases with it.</param>
        /// <param name="texture">When this method returns <see langword="true"/>, contains the result, premultiplied sRGB, in a pooled buffer of the allocator of <paramref name="configuration"/>. The caller owns it and disposes it once nothing samples it.</param>
        /// <param name="textureToDevice">When this method returns <see langword="true"/>, contains the transform from the texels of the result to device space.</param>
        /// <returns><see langword="true"/> if the result has pixels to draw; otherwise, <see langword="false"/>.</returns>
        public bool TryRun(Configuration configuration, out SvgTexture? texture, out Matrix3x2 textureToDevice)
        {
            texture = null;
            textureToDevice = default;
            SvgFilterGraph[] graphs = this.node.Graphs;
            SvgFilterEngine engine = new(graphs[this.first], configuration)
            {
                Scale = this.scale,
                Translation = this.translation,
            };

            // Run the chain forward. The content of the element is the source of the first filter; the sRGB result of
            // each filter is the source of the next. When the walk stopped at a filter whose output nothing needs, the
            // source of the first filter that runs is transparent.
            SvgFilterImage? result = null;
            for (int g = this.first; g < graphs.Length; g++)
            {
                engine.graph = graphs[g];
                SvgFilterImage? source = result;
                try
                {
                    result = engine.Execute(
                        g == 0 ? this.node.Content : null,
                        source,
                        this.regions[g],
                        this.areas[g],
                        this.subregions[g],
                        this.sourceAreas[g]);
                }
                finally
                {
                    // Also when the filter throws (a limit of a nested draw, for example): the pooled buffer of the
                    // result of the filter before returns to the allocator.
                    source?.Dispose();
                }

                if (result is not null)
                {
                    SvgFilterColor.Convert(result, SvgColorInterpolation.SRgb);
                }
            }

            if (result is null)
            {
                return false;
            }

            // The result keeps its pooled buffer: the texture takes it over without a copy, and the caller owns the
            // texture.
            Rectangle area = result.Area;
            texture = result.MoveToTexture();
            result.Dispose();
            textureToDevice = Matrix3x2.CreateTranslation(area.X, area.Y) * this.filterToDevice;
            return true;
        }
    }
}
