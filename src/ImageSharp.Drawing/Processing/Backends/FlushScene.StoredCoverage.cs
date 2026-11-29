// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using SixLabors.ImageSharp.Memory;

namespace SixLabors.ImageSharp.Drawing.Processing.Backends;

/// <content>
/// The stored coverage of small fill items, which a scene that is replayed many times can keep so that a replay hands the
/// coverage of those items to their row handlers without scanning their lines again.
/// </content>
internal sealed partial class FlushScene
{
    /// <summary>
    /// The largest area, in pixels, of the bands of a fill item whose coverage <see cref="StoreSmallFillCoverage"/> stores
    /// (128 x 128). Small items, such as glyphs, have many lines per pixel, so their scan costs much more than their
    /// stored coverage; a large item, such as a background rectangle, has few lines per pixel and would store many values.
    /// </summary>
    internal const int MaxStoredCoverageItemPixels = 128 * 128;

    /// <summary>
    /// Gets the bytes of the stored coverage of the items of this scene (<see cref="StoreSmallFillCoverage"/>).
    /// </summary>
    public long StoredCoverageBytes { get; private set; }

    /// <summary>
    /// Gets the stored coverage of the fill items by item index (an item without stored coverage has
    /// <see langword="null"/>), or <see langword="null"/> when the scene stores none. A scene that is not kept by a
    /// caller that stores coverage pays nothing for it, not even a field per item.
    /// </summary>
    public StoredCoverage?[]? StoredFillCoverage { get; private set; }

    /// <summary>
    /// Stores the coverage of every small fill item of this scene (<see cref="MaxStoredCoverageItemPixels"/>), in the
    /// order of the items, until the next item would take the bytes past <paramref name="maxBytes"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For each band of an item this runs the scan of a replay (<see cref="DefaultRasterizer.ExecuteRasterizableItem"/>
    /// with the band information and a context of the band, as <c>ExecuteFillOperation</c> creates them) with a handler
    /// that records every call: the row, the start column, and the coverage values. The emitted coverage depends only on
    /// the retained geometry of the item and the band, not on the target, the clips, or the brush, which the row handler
    /// applies after the emission. A replay hands the recorded calls, in their order and with equal values, to the row
    /// handler of the band (<see cref="StoredCoverage.Replay"/>), so it writes the pixels of a replay that scans.
    /// </para>
    /// <para>
    /// The items are independent, so contiguous ranges of them are scanned at the same time, up to the degree of
    /// parallelism of <paramref name="configuration"/>, each range with its own scratch from the allocator of the
    /// configuration, which is returned before the method returns. The bound is then applied in the order of the items,
    /// so the stored items do not depend on the number of threads.
    /// </para>
    /// <para>
    /// Call it once, before the scene is rendered or shared: the stored coverage is read without a lock by every replay.
    /// The stored coverage is managed memory, held by the scene and released with it.
    /// </para>
    /// </remarks>
    /// <param name="configuration">The configuration that gives the allocator of the scratch and the degree of parallelism.</param>
    /// <param name="maxBytes">The most bytes that the stored coverage may take.</param>
    /// <returns>The bytes of the stored coverage, counted as <see cref="StoredCoverage.Bytes"/>.</returns>
    public long StoreSmallFillCoverage(Configuration configuration, long maxBytes)
    {
        List<int> items = [];
        int width = 0;
        for (int i = 0; i < this.FillItems.Length; i++)
        {
            FillSceneItem? item = this.FillItems[i];
            if (item is not null && IsSmall(item.Rasterizable))
            {
                items.Add(i);
                width = Math.Max(width, item.Rasterizable.Width);
            }
        }

        if (items.Count == 0 || maxBytes <= 0)
        {
            return 0;
        }

        // At least 64 items per range, so that a range pays for its scratch.
        StoredCoverage[] results = new StoredCoverage[items.Count];
        int degree = configuration.MaxDegreeOfParallelism > 0 ? configuration.MaxDegreeOfParallelism : Environment.ProcessorCount;
        int rangeCount = Math.Max(1, Math.Min(degree, items.Count / 64));
        if (rangeCount == 1)
        {
            StoreRange(configuration.MemoryAllocator, this.FillItems, items, results, 0, items.Count, width);
        }
        else
        {
            _ = Parallel.For(
                0,
                rangeCount,
                new ParallelOptions { MaxDegreeOfParallelism = rangeCount },
                range => StoreRange(
                    configuration.MemoryAllocator,
                    this.FillItems,
                    items,
                    results,
                    (int)((long)items.Count * range / rangeCount),
                    (int)((long)items.Count * (range + 1) / rangeCount),
                    width));
        }

        // The table by item index holds one reference per fill item of the scene.
        StoredCoverage?[] stored = new StoredCoverage?[this.FillItems.Length];
        long bytes = 24 + ((long)stored.Length * 8);
        if (bytes > maxBytes)
        {
            return 0;
        }

        for (int i = 0; i < results.Length; i++)
        {
            if (bytes + results[i].Bytes > maxBytes)
            {
                break;
            }

            stored[items[i]] = results[i];
            bytes += results[i].Bytes;
        }

        this.StoredFillCoverage = stored;
        this.StoredCoverageBytes = bytes;
        return bytes;
    }

    /// <summary>
    /// Records the stored coverage of a range of items with one scratch.
    /// </summary>
    /// <param name="allocator">The allocator of the scratch.</param>
    /// <param name="fillItems">The fill items of the scene.</param>
    /// <param name="items">The indices of the small items.</param>
    /// <param name="results">Receives the stored coverage of each item.</param>
    /// <param name="start">The first item of the range.</param>
    /// <param name="end">The item after the range.</param>
    /// <param name="width">The width of the widest small item.</param>
    private static void StoreRange(
        MemoryAllocator allocator,
        FillSceneItem?[] fillItems,
        List<int> items,
        StoredCoverage[] results,
        int start,
        int end,
        int width)
    {
        using DefaultRasterizer.WorkerScratch scratch = DefaultRasterizer.CreateWorkerScratch(allocator, width);
        CoverageRecorder recorder = new(width);
        for (int i = start; i < end; i++)
        {
            results[i] = StoredCoverage.Create(fillItems[items[i]]!.Rasterizable, scratch, ref recorder);
        }
    }

    /// <summary>
    /// Returns whether the bands of a fill item hold at most <see cref="MaxStoredCoverageItemPixels"/> pixels.
    /// </summary>
    /// <param name="rasterizable">The retained geometry of the item.</param>
    /// <returns><see langword="true"/> for a small item.</returns>
    private static bool IsSmall(DefaultRasterizer.RasterizableGeometry rasterizable)
        => rasterizable.RowBandCount > 0
        && (long)rasterizable.Width * rasterizable.RowBandCount * DefaultRasterizer.DefaultTileHeight <= MaxStoredCoverageItemPixels;

    /// <summary>
    /// A coverage handler that records every call in growing buffers.
    /// </summary>
    internal struct CoverageRecorder : IRasterizerCoverageRowHandler
    {
        private int[] calls;
        private float[] values;

        /// <summary>
        /// Initializes a new instance of the <see cref="CoverageRecorder"/> struct.
        /// </summary>
        /// <param name="width">The widest item; the first value buffer holds one band of it.</param>
        public CoverageRecorder(int width)
        {
            this.calls = new int[96];
            this.values = new float[Math.Max(64, width * DefaultRasterizer.DefaultTileHeight)];
            this.CallCount = 0;
            this.ValueCount = 0;
        }

        /// <summary>
        /// Gets the number of recorded calls.
        /// </summary>
        public int CallCount { get; private set; }

        /// <summary>
        /// Gets the number of recorded values.
        /// </summary>
        public int ValueCount { get; private set; }

        /// <summary>
        /// Forgets the recorded calls and keeps the buffers.
        /// </summary>
        public void Reset()
        {
            this.CallCount = 0;
            this.ValueCount = 0;
        }

        /// <inheritdoc />
        public void Handle(int y, int startX, Span<float> coverage)
        {
            int callIndex = this.CallCount * 3;
            if (callIndex + 3 > this.calls.Length)
            {
                Array.Resize(ref this.calls, this.calls.Length * 2);
            }

            if (this.ValueCount + coverage.Length > this.values.Length)
            {
                Array.Resize(ref this.values, Math.Max(this.values.Length * 2, this.ValueCount + coverage.Length));
            }

            this.calls[callIndex] = y;
            this.calls[callIndex + 1] = startX;
            this.calls[callIndex + 2] = coverage.Length;
            coverage.CopyTo(this.values.AsSpan(this.ValueCount));
            this.CallCount++;
            this.ValueCount += coverage.Length;
        }

        /// <summary>
        /// Returns a copy of the recorded calls.
        /// </summary>
        /// <returns>Three ints per call.</returns>
        public readonly int[] GetCalls() => this.calls.AsSpan(0, this.CallCount * 3).ToArray();

        /// <summary>
        /// Returns a copy of the recorded values.
        /// </summary>
        /// <returns>The values.</returns>
        public readonly float[] GetValues() => this.values.AsSpan(0, this.ValueCount).ToArray();
    }

    /// <summary>
    /// The coverage that the scan of each band of one fill item hands to its row handler.
    /// </summary>
    internal sealed class StoredCoverage
    {
        // For band b, the calls from bands[2b] to bands[2b + 2] and their values from bands[2b + 1] on.
        private readonly int[] bands;

        // Three ints per call: the row, the start column, and the number of values.
        private readonly int[] calls;

        // The coverage values of the calls, one after the other.
        private readonly float[] values;

        /// <summary>
        /// Initializes a new instance of the <see cref="StoredCoverage"/> class.
        /// </summary>
        /// <param name="bands">The first call and the first value of each band, and the counts after the last band.</param>
        /// <param name="calls">The row, the start column, and the length of each call.</param>
        /// <param name="values">The coverage values.</param>
        private StoredCoverage(int[] bands, int[] calls, float[] values)
        {
            this.bands = bands;
            this.calls = calls;
            this.values = values;

            // The object (header, method table, three references) and the three arrays (header, method table, length,
            // and the elements rounded up to 8 bytes), as the 64-bit runtime lays them out.
            this.Bytes = 40 + ArrayBytes(bands.Length) + ArrayBytes(calls.Length) + ArrayBytes(values.Length);
        }

        /// <summary>
        /// Gets the managed bytes that the stored coverage holds.
        /// </summary>
        public long Bytes { get; }

        /// <summary>
        /// Records the calls of the scan of every band of an item.
        /// </summary>
        /// <param name="rasterizable">The retained geometry of the item.</param>
        /// <param name="scratch">The scratch of the scan, at least as wide as the item.</param>
        /// <param name="recorder">The recorder; its buffers are reused from item to item.</param>
        /// <returns>The stored coverage.</returns>
        public static StoredCoverage Create(
            DefaultRasterizer.RasterizableGeometry rasterizable,
            DefaultRasterizer.WorkerScratch scratch,
            ref CoverageRecorder recorder)
        {
            recorder.Reset();
            int bandCount = rasterizable.RowBandCount;
            int[] bands = new int[(bandCount + 1) * 2];
            for (int band = 0; band < bandCount; band++)
            {
                bands[band * 2] = recorder.CallCount;
                bands[(band * 2) + 1] = recorder.ValueCount;

                // The calls of ExecuteFillOperation, for every band: a band without lines of its own can still emit in
                // aliased mode, from the column crossings of its neighbours.
                DefaultRasterizer.RasterizableBandInfo bandInfo = rasterizable.GetBandInfo(band);
                DefaultRasterizer.Context context = scratch.CreateContext(
                    bandInfo.IntersectionRule,
                    bandInfo.RasterizationMode,
                    bandInfo.LineCount);

                DefaultRasterizer.RasterizableItem item = new(rasterizable, band);
                DefaultRasterizer.ExecuteRasterizableItem(ref context, in item, in bandInfo, scratch.Scanline, ref recorder);
            }

            bands[bandCount * 2] = recorder.CallCount;
            bands[(bandCount * 2) + 1] = recorder.ValueCount;
            return new StoredCoverage(bands, recorder.GetCalls(), recorder.GetValues());
        }

        /// <summary>
        /// Hands the stored calls of one band to a row handler, in their order, each with a copy of its coverage values in
        /// the scanline scratch, because a handler may scale the values of the span that it receives.
        /// </summary>
        /// <typeparam name="TRowHandler">The struct coverage handler type.</typeparam>
        /// <param name="band">The local band index.</param>
        /// <param name="scanline">The scanline scratch, at least as wide as the item.</param>
        /// <param name="rowHandler">The row handler of the band.</param>
        public void Replay<TRowHandler>(int band, Span<float> scanline, ref TRowHandler rowHandler)
            where TRowHandler : struct, IRasterizerCoverageRowHandler
        {
            int call = this.bands[band * 2];
            int callEnd = this.bands[(band * 2) + 2];
            int value = this.bands[(band * 2) + 1];
            for (; call < callEnd; call++)
            {
                int length = this.calls[(call * 3) + 2];
                Span<float> coverage = scanline[..length];
                this.values.AsSpan(value, length).CopyTo(coverage);
                value += length;
                rowHandler.Handle(this.calls[call * 3], this.calls[(call * 3) + 1], coverage);
            }
        }

        /// <summary>
        /// Returns the bytes of an array of 4-byte elements on the 64-bit runtime.
        /// </summary>
        /// <param name="length">The number of elements.</param>
        /// <returns>The bytes.</returns>
        private static long ArrayBytes(int length) => 24 + ((((long)length * 4) + 7) & ~7L);
    }
}
