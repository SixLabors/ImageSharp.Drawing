// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;
using System.Runtime.ExceptionServices;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Drawing.Processing.Backends;
using SixLabors.ImageSharp.Memory;

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// The results of the small filtered elements of one draw, computed at the same time on the threads of the configuration
/// before the emitter walks the nodes. The walk takes each result in document order when it reaches its node.
/// </summary>
/// <remarks>
/// <para>
/// Why the elements are independent. A filter reads the content of its own element (a document of its own), the
/// content of its <c>feImage</c> primitives (documents of their own), and constants; <c>BackgroundImage</c> and
/// <c>BackgroundAlpha</c> are not supported, so no filter reads the canvas or the result of another element. The run of
/// a filter depends only on the filter node, the transform and the visible rectangle that
/// <see cref="SvgEmitter.GetFilterPlacement"/> gives, the pixel limit of the node, and the configuration. Its result
/// does not depend on the degree of parallelism: the primitives split rows into bands that write only their own rows, and
/// the nested canvases render the same pixels on any number of threads. So a result computed here, with a configuration
/// of one thread, is the result that the walk would compute, and the commands that the walk records are the same.
/// </para>
/// <para>
/// Which elements. The prefetch visits the nodes with the culling of the walk (a layer, a mask, or a clip outside the
/// destination skips its content; a filter node draws when its region meets the destination and its visible rectangle
/// is not empty), plans each filter (<see cref="SvgFilterEngine.CreatePlan"/>), and takes the filters whose largest
/// result has at most <see cref="MaxElementPixels"/> pixels. Each of them runs on one thread, so no parallel loop runs
/// inside another. A larger filter runs in the walk as before, with the parallel bands of its primitives. The prefetch
/// runs only when at least two filters qualify, the degree of parallelism is not 1, and the allocator has no
/// accumulative limit: such an allocator accounts every buffer of the draw, and filters that run at the same time would
/// hold more buffers at once than one after the other.
/// </para>
/// <para>
/// Limits and errors. Each run checks the limits that it checks in the walk (the pixel limit of the node, the layer
/// limit of the nested draws). An exception of a run is kept and thrown again when the walk reaches its node, so the
/// walk records the elements before it and then fails as it would without the prefetch. The results that the walk does
/// not take, after such an exception, are disposed with the prefetch.
/// </para>
/// <para>
/// Memory. The results are the textures that the walk hands to the canvas, which keeps them until it renders, as before.
/// While the runs execute, up to the degree of parallelism of them hold their working buffers at the same time, each at
/// most a few images of <see cref="MaxElementPixels"/> pixels.
/// </para>
/// </remarks>
internal sealed class SvgFilterPrefetch : IDisposable
{
    /// <summary>
    /// The largest result, in pixels, of a filter that the prefetch runs. Above it the primitives of one filter have
    /// enough rows to split into bands on the threads of the configuration (<see cref="SvgFilterEngine.ForEachBand"/>
    /// gives a band at least 32K pixels of work). Measured at 1000 pixels with the default threads (stage profile, medians
    /// of 100 iterations): FilterShadows 53 ms without the prefetch, 20 to 23 ms with a limit of 32K, 128K, or 512K pixels;
    /// FilterChain 37 to 41 ms without it and with 32K (its cards are larger), 28 to 32 ms with 128K or 512K.
    /// </summary>
    internal const long MaxElementPixels = 128 * 1024;

    private readonly int[] nodeIndexes;
    private readonly SvgTexture?[] textures;
    private readonly Matrix3x2[] transforms;
    private readonly bool[] rendered;
    private readonly ExceptionDispatchInfo?[] errors;
    private int next;

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgFilterPrefetch"/> class.
    /// </summary>
    /// <param name="nodeIndexes">The indexes of the filter nodes, in ascending order.</param>
    private SvgFilterPrefetch(int[] nodeIndexes)
    {
        this.nodeIndexes = nodeIndexes;
        this.textures = new SvgTexture?[nodeIndexes.Length];
        this.transforms = new Matrix3x2[nodeIndexes.Length];
        this.rendered = new bool[nodeIndexes.Length];
        this.errors = new ExceptionDispatchInfo?[nodeIndexes.Length];
    }

    /// <summary>
    /// Computes the results of the small filtered elements of a draw, when the draw qualifies.
    /// </summary>
    /// <param name="canvas">The canvas of the draw.</param>
    /// <param name="document">The document.</param>
    /// <param name="viewport">The viewport transform of the draw.</param>
    /// <param name="destination">The destination rectangle of the draw.</param>
    /// <param name="callerTransform">The caller transform of the draw.</param>
    /// <returns>The results, which the caller disposes, or <see langword="null"/> when the draw runs its filters in the walk.</returns>
    public static SvgFilterPrefetch? TryRun(
        DrawingCanvas canvas,
        SvgDocument document,
        Matrix3x2 viewport,
        RectangleF destination,
        in Matrix4x4 callerTransform)
    {
        if (document.Filters.Length == 0)
        {
            return null;
        }

        Configuration configuration = canvas.GetConfiguration();
        if (configuration.MaxDegreeOfParallelism == 1
            || configuration.MemoryAllocator.AccumulativeAllocationLimitBytes != long.MaxValue)
        {
            return null;
        }

        ReadOnlySpan<SvgRenderNode> nodes = document.Nodes;
        ReadOnlySpan<Matrix3x2> transforms = document.Transforms;
        Rectangle canvasBounds = canvas.Bounds;
        List<int>? indexes = null;
        List<SvgFilterEngine.Plan>? plans = null;
        for (int i = 0; i < nodes.Length; i++)
        {
            ref readonly SvgRenderNode node = ref nodes[i];
            switch (node.Kind)
            {
                case SvgRenderNodeKind.Filter:
                {
                    if (!SvgEmitter.IntersectsDestination(node.Bounds, viewport, destination))
                    {
                        break;
                    }

                    SvgFilterNode filter = document.Filters[node.FilterIndex];
                    RectangleF visible = SvgEmitter.GetFilterPlacement(
                        in callerTransform,
                        canvasBounds,
                        transforms[node.TransformIndex] * viewport,
                        destination,
                        out _,
                        out _,
                        out Matrix3x2 userToDevice);

                    if (!(visible.Width > 0F) || !(visible.Height > 0F))
                    {
                        break;
                    }

                    SvgFilterEngine.Plan? plan = SvgFilterEngine.CreatePlan(filter, userToDevice, visible, filter.MaxPixels);
                    if (plan is not null && plan.LargestPixels <= MaxElementPixels)
                    {
                        (indexes ??= []).Add(i);
                        (plans ??= []).Add(plan);
                    }

                    break;
                }

                case SvgRenderNodeKind.BeginLayer:
                case SvgRenderNodeKind.BeginMask:
                    if (SvgEmitter.IsLayerOutsideDestination(node.Bounds, viewport, destination))
                    {
                        i = node.End;
                    }

                    break;

                case SvgRenderNodeKind.BeginClip:
                    if (!SvgEmitter.IntersectsDestination(node.Bounds, viewport, destination))
                    {
                        i = node.End;
                    }

                    break;
            }
        }

        if (indexes is null || indexes.Count < 2)
        {
            return null;
        }

        SvgFilterPrefetch prefetch = new([.. indexes]);
        SvgFilterEngine.Plan[] runs = [.. plans!];

        // Each run uses one thread; the properties carry the drawing backend of the nested canvases, which Clone does not copy.
        Configuration single = configuration.Clone();
        foreach (KeyValuePair<object, object> property in configuration.Properties)
        {
            single.Properties[property.Key] = property.Value;
        }

        single.MaxDegreeOfParallelism = 1;
        _ = Parallel.For(
            0,
            runs.Length,
            ParallelExecutionHelper.CreateParallelOptions(configuration.MaxDegreeOfParallelism, runs.Length),
            k =>
            {
                try
                {
                    prefetch.rendered[k] = runs[k].TryRun(single, out prefetch.textures[k], out prefetch.transforms[k]);
                }
                catch (Exception exception)
                {
                    prefetch.errors[k] = ExceptionDispatchInfo.Capture(exception);
                }
            });

        return prefetch;
    }

    /// <summary>
    /// Takes the result of a filter node, when the prefetch computed it. The walk calls this for its filter nodes in
    /// ascending order.
    /// </summary>
    /// <param name="nodeIndex">The index of the node.</param>
    /// <param name="rendered">Receives whether the filter has pixels to draw.</param>
    /// <param name="texture">Receives the result, which the caller owns, when <paramref name="rendered"/> is <see langword="true"/>.</param>
    /// <param name="textureToDevice">Receives the transform from the texels of the result to device space.</param>
    /// <returns><see langword="true"/> if the prefetch computed the node; otherwise, <see langword="false"/>, and the caller runs the filter.</returns>
    public bool TryTake(int nodeIndex, out bool rendered, out SvgTexture? texture, out Matrix3x2 textureToDevice)
    {
        while (this.next < this.nodeIndexes.Length && this.nodeIndexes[this.next] < nodeIndex)
        {
            this.next++;
        }

        if (this.next == this.nodeIndexes.Length || this.nodeIndexes[this.next] != nodeIndex)
        {
            rendered = false;
            texture = null;
            textureToDevice = default;
            return false;
        }

        int k = this.next++;
        this.errors[k]?.Throw();
        rendered = this.rendered[k];
        texture = this.textures[k];
        textureToDevice = this.transforms[k];
        this.textures[k] = null;
        return true;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        for (int k = 0; k < this.textures.Length; k++)
        {
            this.textures[k]?.Dispose();
            this.textures[k] = null;
        }
    }
}
