// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// The renders of the pattern tiles of one document that the document keeps for later draws, with a bound on their total
/// number of pixels.
/// </summary>
/// <remarks>
/// <para>
/// Every <see cref="SvgPatternTile"/> of a document, the tiles of nested patterns included, shares the store of the
/// resolve that created it. A tile keeps at most <see cref="SvgPatternTile.CacheSize"/> renders, one per pixel size, and
/// the store keeps at most <see cref="MaxPixels"/> pixels of renders for all tiles together. When a new render would
/// exceed the bound, the least recently used renders go first, of any tile. A render larger than the bound is not kept:
/// the tile renders again at each draw that asks for that size.
/// </para>
/// <para>
/// The pixels of a render are a managed array (<see cref="SvgTexture"/>), so a render that the store drops stays valid for
/// the brushes and the deferred canvas commands that still sample it; the garbage collector frees it after them.
/// </para>
/// <para>
/// All state is guarded by one lock, which is held only to look up, add, or drop renders, never while a tile renders. The
/// renders of one tile are serialized by the lock of that tile (<see cref="SvgPatternTile.GetTexture"/>).
/// </para>
/// </remarks>
internal sealed class SvgPatternTileStore
{
    /// <summary>
    /// The largest total number of pixels of the renders that the store keeps: 16,777,216 (4096 × 4096), 64 MB, the
    /// bytes that the scene cache of a document keeps at most, and the pixels of one tile at the default
    /// <see cref="SvgLimits.MaxPatternTilePixels"/>.
    /// </summary>
    public const long MaxPixels = 4096L * 4096;

    // The kept renders, the least recently used first, and the clock of their use stamps.
    private readonly LinkedList<Entry> entries = [];
    private long keptPixels;
    private long clock;

    /// <summary>
    /// Gets the total number of pixels of the kept renders.
    /// </summary>
    public long KeptPixels
    {
        get
        {
            lock (this.entries)
            {
                return this.keptPixels;
            }
        }
    }

    /// <summary>
    /// Returns a kept render of a tile at a pixel size, and marks it as the most recently used.
    /// </summary>
    /// <param name="tile">The tile.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <returns>The render, or <see langword="null"/> when the store keeps none at that size.</returns>
    public SvgTexture? TryGet(SvgPatternTile tile, int width, int height)
    {
        lock (this.entries)
        {
            foreach (LinkedListNode<Entry>? node in tile.Kept)
            {
                if (node is not null && node.Value.Width == width && node.Value.Height == height)
                {
                    this.entries.Remove(node);
                    this.entries.AddLast(node);
                    node.Value.LastUse = ++this.clock;
                    return node.Value.Texture;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Keeps a new render of a tile, dropping the least recently used render of the tile when it keeps
    /// <see cref="SvgPatternTile.CacheSize"/> already, and then the least recently used renders of any tile until the
    /// total fits <see cref="MaxPixels"/>.
    /// </summary>
    /// <param name="tile">The tile.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="texture">The render.</param>
    public void Add(SvgPatternTile tile, int width, int height, SvgTexture texture)
    {
        long pixels = (long)width * height;
        if (pixels > MaxPixels)
        {
            return;
        }

        lock (this.entries)
        {
            LinkedListNode<Entry>?[] kept = tile.Kept;

            // A free slot of the tile, or the slot of its least recently used render, by the use stamps of its few renders.
            int slot = Array.IndexOf(kept, null);
            if (slot < 0)
            {
                slot = 0;
                for (int i = 1; i < kept.Length; i++)
                {
                    if (kept[i]!.Value.LastUse < kept[slot]!.Value.LastUse)
                    {
                        slot = i;
                    }
                }

                this.Drop(kept[slot]!);
            }

            // The render fits the bound alone, so the list holds renders to drop until it fits with them.
            while (this.keptPixels + pixels > MaxPixels)
            {
                this.Drop(this.entries.First!);
            }

            kept[slot] = this.entries.AddLast(new Entry(tile, slot, width, height, texture) { LastUse = ++this.clock });
            this.keptPixels += pixels;
        }
    }

    /// <summary>
    /// Drops a kept render. Call it under the lock.
    /// </summary>
    /// <param name="node">The node of the render.</param>
    private void Drop(LinkedListNode<Entry> node)
    {
        Entry entry = node.Value;
        this.entries.Remove(node);
        entry.Tile.Kept[entry.Slot] = null;
        this.keptPixels -= (long)entry.Width * entry.Height;
    }

    /// <summary>
    /// One kept render.
    /// </summary>
    internal sealed class Entry
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="Entry"/> class.
        /// </summary>
        /// <param name="tile">The tile.</param>
        /// <param name="slot">The index of the render in <see cref="SvgPatternTile.Kept"/> of the tile.</param>
        /// <param name="width">The width in pixels.</param>
        /// <param name="height">The height in pixels.</param>
        /// <param name="texture">The render.</param>
        public Entry(SvgPatternTile tile, int slot, int width, int height, SvgTexture texture)
        {
            this.Tile = tile;
            this.Slot = slot;
            this.Width = width;
            this.Height = height;
            this.Texture = texture;
        }

        /// <summary>
        /// Gets the tile.
        /// </summary>
        public SvgPatternTile Tile { get; }

        /// <summary>
        /// Gets the index of the render in <see cref="SvgPatternTile.Kept"/> of the tile.
        /// </summary>
        public int Slot { get; }

        /// <summary>
        /// Gets the width in pixels.
        /// </summary>
        public int Width { get; }

        /// <summary>
        /// Gets the height in pixels.
        /// </summary>
        public int Height { get; }

        /// <summary>
        /// Gets the render.
        /// </summary>
        public SvgTexture Texture { get; }

        /// <summary>
        /// Gets or sets the clock of the store at the last use of the render. Set it under the lock of the store.
        /// </summary>
        public long LastUse { get; set; }
    }
}
