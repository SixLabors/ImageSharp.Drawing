// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Buffers;
using SixLabors.ImageSharp.Memory;

namespace SixLabors.ImageSharp.Drawing.Processing.Backends;

/// <summary>
/// CPU backend that executes path coverage rasterization and brush composition directly against a CPU region.
/// </summary>
public sealed partial class DefaultDrawingBackend : IDrawingBackend
{
    /// <summary>
    /// Gets the default backend instance.
    /// </summary>
    public static DefaultDrawingBackend Instance { get; } = new();

    /// <inheritdoc />
    public DrawingBackendScene CreateScene(
        Configuration configuration,
        Rectangle targetBounds,
        DrawingCommandBatch commandBatch,
        IReadOnlyList<IDisposable>? ownedResources = null)
    {
        FlushScene scene = FlushScene.Create(
            commandBatch,
            targetBounds,
            configuration.MemoryAllocator,
            configuration.MaxDegreeOfParallelism);

        return new DefaultDrawingBackendScene(scene, targetBounds, ownedResources);
    }

    /// <inheritdoc />
    public void RenderScene<TPixel>(
        Configuration configuration,
        ICanvasFrame<TPixel> target,
        DrawingBackendScene scene)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        if (scene is not DefaultDrawingBackendScene cpuScene)
        {
            throw new InvalidOperationException("The scene is not compatible with the CPU drawing backend.");
        }

        if (!target.TryGetCpuRegion(out Buffer2DRegion<TPixel> destinationFrame))
        {
            throw new NotSupportedException($"{nameof(DefaultDrawingBackend)} requires CPU-accessible frame targets.");
        }

        if (target.Bounds != cpuScene.Bounds)
        {
            throw new InvalidOperationException("The target bounds do not match the CPU drawing backend scene bounds.");
        }

        if (cpuScene.Scene.RowCount != 0 || cpuScene.Scene.HasApply)
        {
            ExecuteScene(configuration, target.Bounds, destinationFrame, cpuScene.Scene);
        }
    }

    /// <summary>
    /// Executes one retained flush scene against a CPU destination frame.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="targetBounds">The logical target bounds represented by <paramref name="destinationFrame"/>.</param>
    /// <param name="destinationFrame">The destination CPU region.</param>
    /// <param name="scene">The retained scene to execute.</param>
    private static void ExecuteScene<TPixel>(
        Configuration configuration,
        Rectangle targetBounds,
        Buffer2DRegion<TPixel> destinationFrame,
        FlushScene scene)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        WarmRenderers<TPixel>(configuration, destinationFrame.Width, scene);

        // The root target carries null graphics options: options are only needed when a target
        // is composited back as a layer, and the root frame is never composited onto anything.
        BandTarget<TPixel> target = new(destinationFrame, targetBounds.X, targetBounds.Y, null);

        // Segments exist only when apply or scoped-layer barriers split the scene; each barrier
        // requires all preceding rows to be fully rendered before it may read or composite pixels.
        if (scene.Segments.Length != 0)
        {
            ExecuteSceneSegments(configuration, destinationFrame.Width, scene, scene.Segments, target);
            return;
        }

        if (scene.RowCount != 0)
        {
            ExecuteSceneRows(configuration, destinationFrame.Width, scene, target);
        }
    }

    /// <summary>
    /// Creates the cached renderers of a retained scene and of the retained scenes whose rows it runs.
    /// </summary>
    /// <remarks>
    /// This runs before the row loop so the hot execution path only performs retained-scene work
    /// and brush application.
    /// </remarks>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="canvasWidth">The destination canvas width.</param>
    /// <param name="scene">The retained flush scene.</param>
    private static void WarmRenderers<TPixel>(Configuration configuration, int canvasWidth, FlushScene scene)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        if (scene.FillItemCount > 0)
        {
            for (int i = 0; i < scene.FillItems.Length; i++)
            {
                if (scene.FillItems[i] is FlushScene.FillSceneItem item)
                {
                    _ = item.GetRenderer<TPixel>(configuration, canvasWidth);
                }
            }
        }

        if (scene.StrokeItemCount > 0)
        {
            for (int i = 0; i < scene.StrokeItems.Length; i++)
            {
                if (scene.StrokeItems[i] is FlushScene.StrokeSceneItem item)
                {
                    _ = item.GetRenderer<TPixel>(configuration, canvasWidth);
                }
            }
        }

        // The array is empty unless the batch had retained scene commands. Retained scenes with
        // barriers are not in it. Their segment warms them before they run.
        for (int i = 0; i < scene.RetainedScenes.Length; i++)
        {
            if (scene.RetainedScenes[i] is FlushScene retainedScene)
            {
                WarmRenderers<TPixel>(configuration, canvasWidth, retainedScene);
            }
        }
    }

    /// <summary>
    /// Executes retained target-wide segments against the supplied target.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="canvasWidth">The destination canvas width.</param>
    /// <param name="scene">The retained flush scene.</param>
    /// <param name="segments">The retained segments to execute in order.</param>
    /// <param name="target">The active target receiving segment output.</param>
    private static void ExecuteSceneSegments<TPixel>(
        Configuration configuration,
        int canvasWidth,
        FlushScene scene,
        FlushScene.SceneSegment[] segments,
        BandTarget<TPixel> target)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        // Segments execute strictly in order: the rows preceding a barrier must be complete
        // before the barrier runs, because apply items read the pixels those rows produced and
        // layer composition must observe everything drawn beneath the layer.
        for (int i = 0; i < segments.Length; i++)
        {
            FlushScene.SceneSegment segment = segments[i];
            if (segment.Rows.Length != 0)
            {
                ExecuteSceneRows(configuration, canvasWidth, scene, segment.Rows, target);
            }

            if (segment.ApplyItem is FlushScene.ApplySceneItem applyItem)
            {
                ExecuteApplyItem(configuration, canvasWidth, applyItem, target);
            }
            else if (segment.LayerItem is FlushScene.ScopedLayerSceneItem layerItem)
            {
                // Layers render into a clean temporary buffer so their contents blend back as a
                // single unit with the layer's own graphics options, preserving back-to-front order.
                using BandTarget<TPixel> layerTarget = new(
                    configuration.MemoryAllocator.Allocate2D<TPixel>(layerItem.Bounds.Width, layerItem.Bounds.Height, AllocationOptions.Clean),
                    layerItem.Bounds,
                    layerItem.Layer.Options);

                ExecuteSceneSegments(configuration, canvasWidth, scene, layerItem.Segments, layerTarget);
                CompositeLayerTarget(configuration, layerTarget, target);
            }
            else if (segment.SceneItem is FlushScene retainedScene)
            {
                // A retained scene with barriers runs as a whole into the current target, which is
                // the root target or a scoped layer target, the same as when it renders on its own.
                WarmRenderers<TPixel>(configuration, canvasWidth, retainedScene);
                ExecuteSceneSegments(configuration, canvasWidth, retainedScene, retainedScene.Segments, target);
            }
        }
    }

    /// <summary>
    /// Executes the retained row stream without command filtering.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="canvasWidth">The destination canvas width.</param>
    /// <param name="scene">The retained flush scene supplying the rows.</param>
    /// <param name="target">The active target receiving row output.</param>
    private static void ExecuteSceneRows<TPixel>(
        Configuration configuration,
        int canvasWidth,
        FlushScene scene,
        BandTarget<TPixel> target)
        where TPixel : unmanaged, IPixel<TPixel>
        => ExecuteSceneRows(configuration, canvasWidth, scene, scene.Rows, target);

    /// <summary>
    /// Executes the supplied retained row stream without command filtering.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="canvasWidth">The destination canvas width.</param>
    /// <param name="scene">The retained flush scene.</param>
    /// <param name="rows">The retained scene rows to execute.</param>
    /// <param name="target">The active target receiving row output.</param>
    private static void ExecuteSceneRows<TPixel>(
        Configuration configuration,
        int canvasWidth,
        FlushScene scene,
        FlushScene.SceneRow[] rows,
        BandTarget<TPixel> target)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        int requestedParallelism = configuration.MaxDegreeOfParallelism;

        // A scene with layers or apply barriers runs one row loop per segment, and many segments
        // hold a few small bands. Below the minimum of pixels per task that ImageSharp uses for
        // its row loops, the bands run on the current thread, which saves waking the workers.
        int partitionCount = ParallelExecutionHelper.GetPartitionCountForPixels(
            requestedParallelism,
            rows.Length,
            (long)rows.Length * DefaultRasterizer.DefaultTileHeight * target.Region.Width);

        if (partitionCount == 1)
        {
            WorkerState<TPixel> state = WorkerState<TPixel>.Rent(configuration.MemoryAllocator, target.Region.Width);
            try
            {
                for (int rowIndex = 0; rowIndex < rows.Length; rowIndex++)
                {
                    ExecuteSceneRow(configuration, canvasWidth, scene, rows[rowIndex], target, state);
                }
            }
            finally
            {
                WorkerState<TPixel>.Return(state);
            }

            return;
        }

        // Each SceneRow owns one disjoint horizontal band of the target, so rows can execute in
        // parallel with no synchronization: no two workers ever write the same destination pixel.
        _ = Parallel.For(
            fromInclusive: 0,
            toExclusive: rows.Length,
            parallelOptions: ParallelExecutionHelper.CreateParallelOptions(requestedParallelism, partitionCount),
            localInit: () => WorkerState<TPixel>.Rent(configuration.MemoryAllocator, target.Region.Width),
            body: (rowIndex, _, state) =>
            {
                ExecuteSceneRow(
                    configuration,
                    canvasWidth,
                    scene,
                    rows[rowIndex],
                    target,
                    state);

                return state;
            },
            localFinally: static state => WorkerState<TPixel>.Return(state));
    }

    /// <summary>
    /// Executes one retained scene row against the destination band it overlaps.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="canvasWidth">The destination canvas width.</param>
    /// <param name="scene">The retained flush scene.</param>
    /// <param name="row">The retained scene row to execute.</param>
    /// <param name="target">The active target receiving row output.</param>
    /// <param name="state">The worker-local scratch and compositing state.</param>
    private static void ExecuteSceneRow<TPixel>(
        Configuration configuration,
        int canvasWidth,
        FlushScene scene,
        in FlushScene.SceneRow row,
        BandTarget<TPixel> target,
        WorkerState<TPixel> state)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Rectangle targetBounds = target.Bounds;

        // Row band indices are absolute canvas-space multiples of the tile height, but the active
        // target may be a layer with arbitrary bounds, so the band must be clipped to the target
        // and translated into local buffer coordinates before rendering.
        int bandTop = row.RowBandIndex * DefaultRasterizer.DefaultTileHeight;
        int bandBottom = bandTop + DefaultRasterizer.DefaultTileHeight;
        int clippedBandTop = Math.Max(bandTop, targetBounds.Y);
        int clippedBandBottom = Math.Min(bandBottom, targetBounds.Bottom);
        int bandHeight = clippedBandBottom - clippedBandTop;
        if (bandHeight <= 0)
        {
            return;
        }

        int localBandTop = clippedBandTop - targetBounds.Y;
        Buffer2DRegion<TPixel> destinationBand = target.Region.GetSubRegion(0, localBandTop, target.Region.Width, bandHeight);
        BandTarget<TPixel> rowTarget = new(destinationBand, targetBounds.X, clippedBandTop, target.GraphicsOptions);
        int scratchWidth = GetRowScratchWidth(scene, row, target.Region.Width);
        DefaultRasterizer.WorkerScratch scratch = state.GetOrCreateScratch(scratchWidth);
        SceneOperationCursor cursor = new(row.FirstBlock);

        ExecuteSceneRowOperations(
            ref cursor,
            configuration,
            canvasWidth,
            scene,
            rowTarget,
            scratch,
            state);
    }

    /// <summary>
    /// Executes retained row operations against the supplied target until the current layer scope ends.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="cursor">The cursor over the retained row-operation stream; shared across recursion so nested layers consume from the same stream.</param>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="canvasWidth">The destination canvas width.</param>
    /// <param name="scene">The retained flush scene.</param>
    /// <param name="target">The active target receiving operation output.</param>
    /// <param name="scratch">The worker-local raster scratch.</param>
    /// <param name="state">The worker-local execution state.</param>
    private static void ExecuteSceneRowOperations<TPixel>(
        ref SceneOperationCursor cursor,
        Configuration configuration,
        int canvasWidth,
        FlushScene scene,
        BandTarget<TPixel> target,
        DefaultRasterizer.WorkerScratch scratch,
        WorkerState<TPixel> state)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        while (cursor.TryRead(out FlushScene.SceneOperation operation))
        {
            // Layer execution is recursive rather than stack-backed: the caller's target remains
            // the parent target while the nested call renders into the temporary layer target.
            switch (operation.Kind)
            {
                case FlushScene.SceneOperationKind.BeginLayer:
                    GraphicsOptions? layerOptions = scene.Layers[operation.ItemIndex]?.Options;

                    // The layer band renders into a cleared worker-local buffer of its nesting level, which stays with
                    // the worker for the next layer band of that level (see WorkerState.BeginLayerBand). A row that
                    // throws leaves the level open; returning the state to its pool resets it.
                    Rectangle layerBounds = operation.LayerBounds;
                    BandTarget<TPixel> layerTarget = new(
                        state.BeginLayerBand(layerBounds.Width, layerBounds.Height),
                        layerBounds.X,
                        layerBounds.Y,
                        layerOptions);

                    ExecuteSceneRowOperations(
                        ref cursor,
                        configuration,
                        canvasWidth,
                        scene,
                        layerTarget,
                        scratch,
                        state);

                    CompositeLayerBand(configuration, layerTarget, target, state.BrushWorkspace);
                    state.EndLayerBand();
                    break;

                case FlushScene.SceneOperationKind.EndLayer:
                    return;

                case FlushScene.SceneOperationKind.FillItem:
                    FlushScene.FillSceneItem sceneItem = scene.FillItems[operation.ItemIndex]!;
                    ExecuteFillOperation(
                        sceneItem.GetRenderer<TPixel>(configuration, canvasWidth),
                        new DefaultRasterizer.RasterizableItem(sceneItem.Rasterizable, operation.LocalRowIndex),
                        target,
                        scratch,
                        sceneItem.ClipState,
                        sceneItem.PathClipState,
                        sceneItem.DestinationOffset,
                        state,
                        scene.StoredFillCoverage?[operation.ItemIndex]);
                    break;

                case FlushScene.SceneOperationKind.StrokeItem:
                    FlushScene.StrokeSceneItem strokeSceneItem = scene.StrokeItems[operation.ItemIndex]!;
                    ExecuteStrokeOperation(
                        strokeSceneItem.GetRenderer<TPixel>(configuration, canvasWidth),
                        new DefaultRasterizer.StrokeRasterizableItem(strokeSceneItem.Rasterizable, operation.LocalRowIndex),
                        target,
                        scratch,
                        strokeSceneItem.ClipState,
                        strokeSceneItem.PathClipState,
                        strokeSceneItem.DestinationOffset,
                        state);
                    break;

                case FlushScene.SceneOperationKind.Scene:
                    // The retained row is a balanced operation stream for the same band. It runs
                    // with its own cursor and scene into the current target, so inside a layer it
                    // draws into the layer band.
                    FlushScene retainedScene = scene.RetainedScenes[operation.ItemIndex]!;
                    SceneOperationCursor retainedCursor = new(retainedScene.Rows[operation.LocalRowIndex].FirstBlock);
                    ExecuteSceneRowOperations(
                        ref retainedCursor,
                        configuration,
                        canvasWidth,
                        retainedScene,
                        target,
                        scratch,
                        state);
                    break;
            }
        }
    }

    /// <summary>
    /// Computes the minimum reusable scratch width needed to execute one retained scene row.
    /// </summary>
    /// <param name="scene">The retained flush scene.</param>
    /// <param name="row">The retained scene row.</param>
    /// <param name="minimumWidth">The baseline width taken from the destination band.</param>
    /// <returns>The scratch width required by the row.</returns>
    private static int GetRowScratchWidth(
        FlushScene scene,
        in FlushScene.SceneRow row,
        int minimumWidth)
    {
        int width = minimumWidth;
        for (FlushScene.SceneOperationBlock? block = row.FirstBlock; block is not null; block = block.Next)
        {
            foreach (FlushScene.SceneOperation operation in block.Items)
            {
                if (operation.Kind is FlushScene.SceneOperationKind.BeginLayer or FlushScene.SceneOperationKind.EndLayer)
                {
                    continue;
                }

                if (operation.Kind == FlushScene.SceneOperationKind.Scene)
                {
                    // The retained row shares the worker scratch, so its items count too.
                    FlushScene retainedScene = scene.RetainedScenes[operation.ItemIndex]!;
                    width = GetRowScratchWidth(retainedScene, retainedScene.Rows[operation.LocalRowIndex], width);
                    continue;
                }

                int itemWidth = operation.Kind == FlushScene.SceneOperationKind.FillItem
                    ? scene.FillItems[operation.ItemIndex]!.Rasterizable.Width
                    : scene.StrokeItems[operation.ItemIndex]!.Rasterizable.Width;
                if (itemWidth > width)
                {
                    width = itemWidth;
                }
            }
        }

        return width;
    }

    /// <summary>
    /// Executes every retained row band for one apply item against the supplied target.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="renderer">The image brush renderer that writes the processed pixels back.</param>
    /// <param name="item">The retained apply operation.</param>
    /// <param name="target">The active target receiving the processed pixels.</param>
    private static void ExecuteApplyItemParallel<TPixel>(
        Configuration configuration,
        BrushRenderer<TPixel> renderer,
        FlushScene.ApplySceneItem item,
        BandTarget<TPixel> target)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        int rowBandCount = item.Rasterizable.RowBandCount;
        int partitionCount = ParallelExecutionHelper.GetPartitionCountForPixels(
            configuration.MaxDegreeOfParallelism,
            rowBandCount,
            (long)rowBandCount * DefaultRasterizer.DefaultTileHeight * item.Rasterizable.Width);

        if (partitionCount == 1)
        {
            // Small items run on the current thread, as in ExecuteSceneRows.
            WorkerState<TPixel> state = WorkerState<TPixel>.Rent(configuration.MemoryAllocator, target.Region.Width);
            try
            {
                for (int localRowIndex = 0; localRowIndex < rowBandCount; localRowIndex++)
                {
                    ExecuteApplyItemBand(renderer, item, target, localRowIndex, state);
                }
            }
            finally
            {
                WorkerState<TPixel>.Return(state);
            }

            return;
        }

        _ = Parallel.For(
            fromInclusive: 0,
            toExclusive: rowBandCount,
            parallelOptions: ParallelExecutionHelper.CreateParallelOptions(configuration.MaxDegreeOfParallelism, partitionCount),
            localInit: () => WorkerState<TPixel>.Rent(configuration.MemoryAllocator, target.Region.Width),
            body: (localRowIndex, _, state) =>
            {
                ExecuteApplyItemBand(renderer, item, target, localRowIndex, state);
                return state;
            },
            localFinally: static state => WorkerState<TPixel>.Return(state));
    }

    /// <summary>
    /// Writes the processed pixels of one row band of an apply item back to the target.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="renderer">The image brush renderer that writes the processed pixels back.</param>
    /// <param name="item">The retained apply operation.</param>
    /// <param name="target">The active target receiving the processed pixels.</param>
    /// <param name="localRowIndex">The row band index local to the item.</param>
    /// <param name="state">The worker-local execution state.</param>
    private static void ExecuteApplyItemBand<TPixel>(
        BrushRenderer<TPixel> renderer,
        FlushScene.ApplySceneItem item,
        BandTarget<TPixel> target,
        int localRowIndex,
        WorkerState<TPixel> state)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        if (item.Rasterizable.HasCoverage(localRowIndex))
        {
            DefaultRasterizer.WorkerScratch scratch = state.GetOrCreateScratch(Math.Max(target.Region.Width, item.Rasterizable.Width));
            ExecuteFillOperation(
                renderer,
                new DefaultRasterizer.RasterizableItem(item.Rasterizable, localRowIndex),
                target,
                scratch,
                item.ClipState,
                item.PathClipState,
                item.DestinationOffset,
                state);
        }
    }

    /// <summary>
    /// Applies one retained processor operation to the current target.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="canvasWidth">The destination canvas width.</param>
    /// <param name="item">The retained apply operation.</param>
    /// <param name="target">The active target the operation reads from and writes back to.</param>
    private static void ExecuteApplyItem<TPixel>(
        Configuration configuration,
        int canvasWidth,
        FlushScene.ApplySceneItem item,
        BandTarget<TPixel> target)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        // The source pixels are read from the pre-offset region so write-back offsets do not alter
        // which caller-supplied pixels participate in the operation.
        Rectangle readRect = item.InputRect;
        readRect.Offset(-item.ReadOffset.X, -item.ReadOffset.Y);

        // The source rectangle is absolute. Every target stores its pixels from its own absolute origin: a layer target
        // from the layer bounds, and the root target from the bounds of the frame.
        readRect.Offset(-target.AbsoluteLeft, -target.AbsoluteTop);

        if (item.Effect is { ProcessesRows: true } effect)
        {
            // The effect runs on a pooled snapshot of the same size and content as the image of the general path below
            // (clean, then the overlap copied at the same place), and gives the pixels that its operation gives on that
            // image (see LayerEffect.ProcessesRows). The write-back reads the snapshot with the same placement and wrap
            // as the image brush of the general path, so the result is the same without the image and the processor.
            using Buffer2D<TPixel> snapshot = configuration.MemoryAllocator.Allocate2D<TPixel>(
                item.InputRect.Width,
                item.InputRect.Height,
                AllocationOptions.Clean);

            CopyTargetToImage(target, readRect, snapshot.GetRegion());
            effect.ProcessRows(configuration, snapshot);
            BrushRenderer<TPixel> snapshotRenderer = ImageBrush.CreateRenderer(
                configuration,
                item.GraphicsOptions,
                canvasWidth,
                snapshot,
                item.BrushBounds,
                item.BrushOffset);

            ExecuteApplyItemParallel(configuration, snapshotRenderer, item, target);
            return;
        }

        using Image<TPixel> sourceImage = new(configuration, item.InputRect.Width, item.InputRect.Height);
        CopyTargetToImage(target, readRect, sourceImage.Frames.RootFrame.PixelBuffer.GetRegion());
        sourceImage.Mutate(item.Operation);

        // Write-back uses Src semantics: item.GraphicsOptions was cloned via
        // CloneForClearOperation (AlphaCompositionMode.Src, full blend), so the processed pixels
        // replace the covered region outright, including transparency, instead of blending over it.
        Brush brush = new ImageBrush<TPixel>(sourceImage, sourceImage.Bounds, item.BrushOffset);
        BrushRenderer<TPixel> renderer = brush.CreateRenderer<TPixel>(
            configuration,
            item.GraphicsOptions,
            canvasWidth,
            item.BrushBounds);

        ExecuteApplyItemParallel(configuration, renderer, item, target);
    }

    /// <summary>
    /// Copies the requested target rectangle into an image-sized destination region.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="target">The target to read pixels from.</param>
    /// <param name="readRect">The target-local rectangle to copy.</param>
    /// <param name="destination">The destination region sized for the full source rectangle.</param>
    private static void CopyTargetToImage<TPixel>(
        BandTarget<TPixel> target,
        Rectangle readRect,
        Buffer2DRegion<TPixel> destination)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Rectangle clipped = Rectangle.Intersect(new Rectangle(0, 0, target.Region.Width, target.Region.Height), readRect);
        if (clipped.Width <= 0 || clipped.Height <= 0)
        {
            return;
        }

        // When the read rectangle extends past the target, only the overlap is copied and it is
        // placed at the matching offset inside the destination; the uncovered remainder keeps the
        // destination image's transparent pixels so the processor sees correctly aligned input.
        int destinationX = clipped.X - readRect.X;
        int destinationY = clipped.Y - readRect.Y;
        for (int y = 0; y < clipped.Height; y++)
        {
            target.Region.DangerousGetRowSpan(clipped.Y + y)
                .Slice(clipped.X, clipped.Width)
                .CopyTo(destination.DangerousGetRowSpan(destinationY + y).Slice(destinationX, clipped.Width));
        }
    }

    /// <summary>
    /// Executes one retained fill operation through the rasterizer and brush renderer.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="renderer">The memoized brush renderer for the scene item.</param>
    /// <param name="item">The retained rasterizable row item to execute.</param>
    /// <param name="target">The active composition target for the row.</param>
    /// <param name="scratch">The worker-local raster scratch.</param>
    /// <param name="clipState">The exact clip state captured with the retained scene item.</param>
    /// <param name="pathClipState">The retained path clip raster data captured with the retained scene item.</param>
    /// <param name="destinationOffset">The destination offset used to place clip descriptors.</param>
    /// <param name="state">The worker-local execution state.</param>
    /// <param name="storedCoverage">
    /// The stored coverage of the item (<see cref="FlushScene.StoreSmallFillCoverage"/>), which replaces the scan of the
    /// band, or <see langword="null"/> to scan.
    /// </param>
    private static void ExecuteFillOperation<TPixel>(
        BrushRenderer<TPixel> renderer,
        DefaultRasterizer.RasterizableItem item,
        BandTarget<TPixel> target,
        DefaultRasterizer.WorkerScratch scratch,
        DrawingClipState clipState,
        PreparedPathClipState? pathClipState,
        Point destinationOffset,
        WorkerState<TPixel> state,
        FlushScene.StoredCoverage? storedCoverage = null)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        DefaultRasterizer.RasterizableBandInfo bandInfo = item.Rasterizable.GetBandInfo(item.LocalRowIndex);
        FillCoverageRowHandler<TPixel> rowHandler = new(
            renderer,
            target,
            clipState,
            pathClipState,
            destinationOffset,
            state.BrushWorkspace,
            state,
            bandInfo.Interest);

        if (storedCoverage is not null)
        {
            // The calls that the scan below would make, recorded from the same scan of the same band.
            storedCoverage.Replay(item.LocalRowIndex, scratch.Scanline, ref rowHandler);
            return;
        }

        DefaultRasterizer.Context context = scratch.CreateContext(
            bandInfo.IntersectionRule,
            bandInfo.RasterizationMode,
            bandInfo.LineCount);

        DefaultRasterizer.ExecuteRasterizableItem(
            ref context,
            in item,
            in bandInfo,
            scratch.Scanline,
            ref rowHandler);
    }

    /// <summary>
    /// Executes one retained stroke operation through the rasterizer and brush renderer.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="renderer">The memoized brush renderer for the scene item.</param>
    /// <param name="item">The retained stroke rasterizable row item to execute.</param>
    /// <param name="target">The active composition target for the row.</param>
    /// <param name="scratch">The worker-local raster scratch.</param>
    /// <param name="clipState">The exact clip state captured with the retained scene item.</param>
    /// <param name="pathClipState">The retained path clip raster data captured with the retained scene item.</param>
    /// <param name="destinationOffset">The destination offset used to place clip descriptors.</param>
    /// <param name="state">The worker-local execution state.</param>
    private static void ExecuteStrokeOperation<TPixel>(
        BrushRenderer<TPixel> renderer,
        DefaultRasterizer.StrokeRasterizableItem item,
        BandTarget<TPixel> target,
        DefaultRasterizer.WorkerScratch scratch,
        DrawingClipState clipState,
        PreparedPathClipState? pathClipState,
        Point destinationOffset,
        WorkerState<TPixel> state)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        DefaultRasterizer.RasterizableBandInfo bandInfo = item.Rasterizable.GetBandInfo(item.LocalRowIndex);
        DefaultRasterizer.Context context = scratch.CreateContext(
            bandInfo.IntersectionRule,
            bandInfo.RasterizationMode,
            bandInfo.LineCount);

        FillCoverageRowHandler<TPixel> rowHandler = new(
            renderer,
            target,
            clipState,
            pathClipState,
            destinationOffset,
            state.BrushWorkspace,
            state,
            bandInfo.Interest);

        Span<float> strokeBandCoverage = item.Rasterizable.RequiresBandCoverage ? scratch.StrokeBandCoverage : [];
        DefaultRasterizer.ExecuteStrokeRasterizableItem(
            ref context,
            in item,
            in bandInfo,
            scratch.Scanline,
            strokeBandCoverage,
            ref rowHandler);
    }

    /// <summary>
    /// Composites one full temporary layer target back into its destination target.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="source">The temporary layer target carrying the layer's graphics options.</param>
    /// <param name="destination">The destination target to blend into.</param>
    private static void CompositeLayerTarget<TPixel>(
        Configuration configuration,
        BandTarget<TPixel> source,
        BandTarget<TPixel> destination)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        // A null source options means the target was not created as a layer; only layer targets
        // carry the options that define how their contents blend back into the destination.
        Rectangle overlap = Rectangle.Intersect(source.Bounds, destination.Bounds);
        if (overlap.Width <= 0 || overlap.Height <= 0 || source.GraphicsOptions is null)
        {
            return;
        }

        // Composite band-by-band on the same absolute tile grid used for rendering so the
        // parallel blend partitions rows without two workers sharing a destination row.
        int firstRowBandIndex = overlap.Top / DefaultRasterizer.DefaultTileHeight;
        int lastRowBandIndex = (overlap.Bottom - 1) / DefaultRasterizer.DefaultTileHeight;
        int rowBandCount = (lastRowBandIndex - firstRowBandIndex) + 1;
        int partitionCount = ParallelExecutionHelper.GetPartitionCountForPixels(
            configuration.MaxDegreeOfParallelism,
            rowBandCount,
            (long)overlap.Width * overlap.Height);

        if (partitionCount == 1)
        {
            // Small layers composite on the current thread, as in ExecuteSceneRows.
            WorkerState<TPixel> state = WorkerState<TPixel>.Rent(configuration.MemoryAllocator, overlap.Width);
            try
            {
                for (int rowSlot = 0; rowSlot < rowBandCount; rowSlot++)
                {
                    CompositeLayerTargetBand(configuration, source, destination, overlap, firstRowBandIndex + rowSlot, state);
                }
            }
            finally
            {
                WorkerState<TPixel>.Return(state);
            }

            return;
        }

        _ = Parallel.For(
            fromInclusive: 0,
            toExclusive: rowBandCount,
            parallelOptions: ParallelExecutionHelper.CreateParallelOptions(configuration.MaxDegreeOfParallelism, partitionCount),
            localInit: () => WorkerState<TPixel>.Rent(configuration.MemoryAllocator, overlap.Width),
            body: (rowSlot, _, state) =>
            {
                CompositeLayerTargetBand(configuration, source, destination, overlap, firstRowBandIndex + rowSlot, state);
                return state;
            },
            localFinally: static state => WorkerState<TPixel>.Return(state));
    }

    /// <summary>
    /// Composites the part of a layer target that lies in one row band of the tile grid.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="source">The temporary layer target carrying the layer's graphics options.</param>
    /// <param name="destination">The destination target to blend into.</param>
    /// <param name="overlap">The absolute overlap of the two targets.</param>
    /// <param name="rowBandIndex">The absolute row band index.</param>
    /// <param name="state">The worker-local execution state.</param>
    private static void CompositeLayerTargetBand<TPixel>(
        Configuration configuration,
        BandTarget<TPixel> source,
        BandTarget<TPixel> destination,
        Rectangle overlap,
        int rowBandIndex,
        WorkerState<TPixel> state)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        int bandTop = rowBandIndex * DefaultRasterizer.DefaultTileHeight;
        Rectangle rowBand = new(overlap.X, bandTop, overlap.Width, DefaultRasterizer.DefaultTileHeight);
        Rectangle band = Rectangle.Intersect(overlap, rowBand);

        if (band.Width > 0 && band.Height > 0)
        {
            Buffer2DRegion<TPixel> sourceBand = source.Region.GetSubRegion(
                band.X - source.AbsoluteLeft,
                band.Y - source.AbsoluteTop,
                band.Width,
                band.Height);
            Buffer2DRegion<TPixel> destinationBand = destination.Region.GetSubRegion(
                band.X - destination.AbsoluteLeft,
                band.Y - destination.AbsoluteTop,
                band.Width,
                band.Height);
            BandTarget<TPixel> sourceTarget = new(sourceBand, band.X, band.Y, source.GraphicsOptions);
            BandTarget<TPixel> destinationTarget = new(destinationBand, band.X, band.Y, destination.GraphicsOptions);
            CompositeLayerBand(configuration, sourceTarget, destinationTarget, state.BrushWorkspace);
        }
    }

    /// <summary>
    /// Composites one temporary layer band back into its destination band.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="source">The source layer band.</param>
    /// <param name="destination">The destination band to blend into.</param>
    /// <param name="brushWorkspace">The worker-local amount buffer workspace.</param>
    private static void CompositeLayerBand<TPixel>(
        Configuration configuration,
        BandTarget<TPixel> source,
        BandTarget<TPixel> destination,
        BrushWorkspace<TPixel> brushWorkspace)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        int width = source.Region.Width;
        if (width == 0 || source.Region.Height == 0)
        {
            return;
        }

        Rectangle overlap = Rectangle.Intersect(
            new Rectangle(source.AbsoluteLeft, source.AbsoluteTop, source.Region.Width, source.Region.Height),
            new Rectangle(destination.AbsoluteLeft, destination.AbsoluteTop, destination.Region.Width, destination.Region.Height));

        if (overlap.Width <= 0 || overlap.Height <= 0)
        {
            return;
        }

        if (source.GraphicsOptions is not GraphicsOptions graphicsOptions)
        {
            return;
        }

        // The whole layer blends with one amount, so the overload with a constant amount applies. It gives the same
        // bytes as a span filled with that amount: both run the same vector loops over the same groups of pixels and
        // the same scalar tail, and pass the operator the amount clamped to [0, 1] in every lane. The blend
        // percentage of GraphicsOptions is validated to lie in [0, 1], and the clamp keeps an in-range value to the
        // bit, so both forms pass the same value.
        PixelBlender<TPixel> blender = PixelBlenders<TPixel>.GetPixelBlender(graphicsOptions);
        float amount = graphicsOptions.BlendPercentage;

        int sourceOffsetX = overlap.X - source.AbsoluteLeft;
        int sourceOffsetY = overlap.Y - source.AbsoluteTop;
        int destinationOffsetX = overlap.X - destination.AbsoluteLeft;
        int destinationOffsetY = overlap.Y - destination.AbsoluteTop;

        // Blend the overlapping rows only; the retained scene has already clipped the layer
        // bounds so there is no need for extra per-pixel bounds logic here.
        for (int y = 0; y < overlap.Height; y++)
        {
            Span<TPixel> sourceRow = source.Region.DangerousGetRowSpan(sourceOffsetY + y).Slice(sourceOffsetX, overlap.Width);
            Span<TPixel> destinationRow = destination.Region.DangerousGetRowSpan(destinationOffsetY + y).Slice(destinationOffsetX, overlap.Width);
            blender.Blend(
                configuration,
                destinationRow,
                destinationRow,
                sourceRow,
                amount,
                brushWorkspace.GetBlendScratch(overlap.Width, 3));
        }
    }

    /// <summary>
    /// Composites one CPU-backed frame onto another using the supplied graphics options.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="configuration">The active processing configuration.</param>
    /// <param name="source">The source frame.</param>
    /// <param name="destination">The destination frame.</param>
    /// <param name="destinationOffset">The destination offset relative to <paramref name="destination"/>.</param>
    /// <param name="options">The graphics options controlling composition.</param>
    public static void ComposeLayer<TPixel>(
        Configuration configuration,
        ICanvasFrame<TPixel> source,
        ICanvasFrame<TPixel> destination,
        Point destinationOffset,
        GraphicsOptions options)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(configuration, nameof(configuration));

        if (!source.TryGetCpuRegion(out Buffer2DRegion<TPixel> sourceRegion))
        {
            throw new NotSupportedException($"{nameof(DefaultDrawingBackend)} requires CPU-accessible source frames.");
        }

        if (!destination.TryGetCpuRegion(out Buffer2DRegion<TPixel> destinationRegion))
        {
            throw new NotSupportedException($"{nameof(DefaultDrawingBackend)} requires CPU-accessible destination frames.");
        }

        PixelBlender<TPixel> blender = PixelBlenders<TPixel>.GetPixelBlender(options);
        float blendPercentage = options.BlendPercentage;

        int srcWidth = sourceRegion.Width;
        int srcHeight = sourceRegion.Height;
        int dstWidth = destinationRegion.Width;
        int dstHeight = destinationRegion.Height;

        // Clamp the compositing region to both source and destination bounds.
        int startX = Math.Max(0, -destinationOffset.X);
        int startY = Math.Max(0, -destinationOffset.Y);
        int endX = Math.Min(srcWidth, dstWidth - destinationOffset.X);
        int endY = Math.Min(srcHeight, dstHeight - destinationOffset.Y);

        if (endX <= startX || endY <= startY)
        {
            return;
        }

        int width = endX - startX;

        // Allocate a reusable per-row amount buffer from the memory pool.
        using IMemoryOwner<float> amountsOwner = configuration.MemoryAllocator.Allocate<float>(width);
        Span<float> amounts = amountsOwner.Memory.Span;
        amounts.Fill(blendPercentage);

        for (int y = startY; y < endY; y++)
        {
            Span<TPixel> srcRow = sourceRegion.DangerousGetRowSpan(y).Slice(startX, width);
            int dstX = destinationOffset.X + startX;
            int dstY = destinationOffset.Y + y;
            Span<TPixel> dstRow = destinationRegion.DangerousGetRowSpan(dstY).Slice(dstX, width);

            blender.Blend(configuration, dstRow, dstRow, srcRow, amounts);
        }
    }

    /// <inheritdoc />
    public void CopyPixels<TPixel>(
        Configuration configuration,
        ICanvasFrame<TPixel> source,
        ICanvasFrame<TPixel> target,
        Rectangle sourceRectangle,
        Point targetPoint)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(configuration, nameof(configuration));

        if (!source.TryGetCpuRegion(out Buffer2DRegion<TPixel> sourceRegion))
        {
            throw new NotSupportedException($"{nameof(DefaultDrawingBackend)} requires CPU-accessible source frames.");
        }

        if (!target.TryGetCpuRegion(out Buffer2DRegion<TPixel> targetRegion))
        {
            throw new NotSupportedException($"{nameof(DefaultDrawingBackend)} requires CPU-accessible target frames.");
        }

        if (!IDrawingBackend.TryClipPixelCopy(
                new Size(sourceRegion.Width, sourceRegion.Height),
                new Size(targetRegion.Width, targetRegion.Height),
                sourceRectangle,
                targetPoint,
                out Point sourceOrigin,
                out Rectangle clippedTarget))
        {
            return;
        }

        int sourceX = sourceOrigin.X;
        int sourceY = sourceOrigin.Y;
        int targetX = clippedTarget.X;
        int targetY = clippedTarget.Y;
        int width = clippedTarget.Width;
        int height = clippedTarget.Height;

        for (int y = 0; y < height; y++)
        {
            sourceRegion.DangerousGetRowSpan(sourceY + y)
                .Slice(sourceX, width)
                .CopyTo(targetRegion.DangerousGetRowSpan(targetY + y).Slice(targetX, width));
        }
    }

    /// <inheritdoc />
    public void ReadRegion<TPixel>(
        Configuration configuration,
        ICanvasFrame<TPixel> target,
        Rectangle sourceRectangle,
        Buffer2DRegion<TPixel> destination)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Guard.NotNull(configuration, nameof(configuration));
        Guard.NotNull(destination.Buffer, nameof(destination));

        // CPU backend readback is available only when the target exposes CPU pixels.
        if (!target.TryGetCpuRegion(out Buffer2DRegion<TPixel> sourceRegion))
        {
            throw new NotSupportedException($"{nameof(DefaultDrawingBackend)} requires CPU-accessible frame targets for readback.");
        }

        // Clamp the request to the target region to avoid out-of-range row slicing.
        Rectangle clipped = Rectangle.Intersect(
            new Rectangle(0, 0, sourceRegion.Width, sourceRegion.Height),
            sourceRectangle);

        if (clipped.Width <= 0 || clipped.Height <= 0)
        {
            throw new ArgumentException("The requested readback rectangle does not intersect the target bounds.", nameof(sourceRectangle));
        }

        int copyWidth = Math.Min(clipped.Width, destination.Width);
        int copyHeight = Math.Min(clipped.Height, destination.Height);

        for (int y = 0; y < copyHeight; y++)
        {
            sourceRegion.DangerousGetRowSpan(clipped.Y + y)
                .Slice(clipped.X, copyWidth)
                .CopyTo(destination.DangerousGetRowSpan(y));
        }
    }
}
