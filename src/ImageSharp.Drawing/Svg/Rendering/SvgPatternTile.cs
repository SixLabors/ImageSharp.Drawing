// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// The resolved content of one <c>pattern</c> tile, and its renders at the resolutions that draws ask for.
/// </summary>
/// <remarks>
/// <para>
/// The content is a small document of its own: the render nodes of the pattern children, in tile space, where the tile
/// is the rectangle from the origin to <see cref="Size"/>. Its mapped box is that rectangle, with
/// <c>preserveAspectRatio="none"</c>, so drawing it into a <c>W</c> x <c>H</c> pixel rectangle scales tile space by
/// <c>W / width</c> and <c>H / height</c>: rounding the tile to whole pixels changes the scale a little and leaves no gap
/// between tiles. The canvas bounds clip the content to the tile, which is the <c>overflow: hidden</c> of a pattern.
/// </para>
/// <para>
/// Tiles render on first use per pixel size. The renders stay in the <see cref="SvgPatternTileStore"/> of the document,
/// which every render of the document shares and which bounds the pixels of all kept renders together. A tile renders
/// while the lock of the tile is held, so concurrent first draws of one pattern render it once. Nested patterns have
/// their own tiles and locks; the resolve stage has rejected reference cycles, so a render never waits for a lock that it
/// holds.
/// </para>
/// <para>
/// A tile renders with the configuration of the draw that asks for it, so the degree of parallelism and the memory
/// allocator of the caller apply. The working buffers of the render return to that allocator before the render returns.
/// The pixels go into a managed array that belongs to no allocator, so a kept render holds no memory of the allocator
/// of the draw that made it, and a later draw with another configuration uses it as it is. The pixels of a render do not
/// depend on the configuration.
/// </para>
/// </remarks>
internal sealed class SvgPatternTile
{
    /// <summary>
    /// The number of renders, at different pixel sizes, that one tile keeps. A document drawn at a few output sizes reuses
    /// its tiles; a document drawn at ever new sizes replaces the least recently used render instead of growing.
    /// </summary>
    public const int CacheSize = 4;

    private readonly SvgDocument content;
    private readonly int maxPixels;
    private readonly SvgPatternTileStore store;
    private readonly object renderLock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgPatternTile"/> class.
    /// </summary>
    /// <param name="content">The content as a document whose mapped box is the tile rectangle.</param>
    /// <param name="maxPixels">
    /// The largest number of pixels of one tile render: <see cref="SvgLimits.MaxPatternTilePixels"/>, lowered for a tile
    /// of a deeply nested pattern.
    /// </param>
    /// <param name="store">The store of the kept renders of the document.</param>
    public SvgPatternTile(SvgDocument content, int maxPixels, SvgPatternTileStore store)
    {
        this.content = content;
        this.maxPixels = maxPixels;
        this.store = store;
    }

    /// <summary>
    /// Gets the tile size in tile space.
    /// </summary>
    public SizeF Size => this.content.MappedBox.Size;

    /// <summary>
    /// Gets the largest number of pixels of one tile render.
    /// </summary>
    public int MaxPixels => this.maxPixels;

    /// <summary>
    /// Gets the nodes of the kept renders of this tile in the store, <see cref="CacheSize"/> slots with
    /// <see langword="null"/> for a free one. Only the store reads and writes them, under its lock.
    /// </summary>
    internal LinkedListNode<SvgPatternTileStore.Entry>?[] Kept { get; } = new LinkedListNode<SvgPatternTileStore.Entry>?[CacheSize];

    /// <summary>
    /// Returns the tile rendered at a pixel size, rendering it when the store keeps no render of that size.
    /// </summary>
    /// <param name="width">The width in pixels. It is greater than zero.</param>
    /// <param name="height">The height in pixels. It is greater than zero. The product with the width is at most <see cref="MaxPixels"/>.</param>
    /// <param name="configuration">The configuration of the draw that asks for the tile.</param>
    /// <returns>The rendered tile.</returns>
    public SvgTexture GetTexture(int width, int height, Configuration configuration)
    {
        SvgTexture? texture = this.store.TryGet(this, width, height);
        if (texture is not null)
        {
            return texture;
        }

        lock (this.renderLock)
        {
            // Another draw can have rendered the size while this one waited for the lock.
            texture = this.store.TryGet(this, width, height);
            if (texture is null)
            {
                texture = this.Render(width, height, configuration);
                this.store.Add(this, width, height, texture);
            }

            return texture;
        }
    }

    /// <summary>
    /// Renders the tile content into a new texture.
    /// </summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="configuration">The configuration of the draw.</param>
    /// <returns>The texture.</returns>
    private SvgTexture Render(int width, int height, Configuration configuration)
    {
        // The canvas draws into a managed array through an image that wraps it. The image does not own the memory, so
        // disposing it leaves the array to the texture, and no pooled buffer outlives this method.
        Rgba32[] pixels = new Rgba32[width * height];
        using (Image<Rgba32> image = Image.WrapMemory<Rgba32>(configuration, pixels.AsMemory(), width, height))
        {
            using DrawingCanvas canvas = image.Frames.RootFrame.CreateCanvas(configuration, new DrawingOptions());
            canvas.DrawSvg(this.content, new RectangleF(0F, 0F, width, height));
        }

        return SvgTexture.FromStraight(pixels, width, height);
    }
}
