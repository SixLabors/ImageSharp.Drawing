// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// What the resolve walk carries from an element to its children: the computed style, the transform to document user
/// space, the viewport size for percentages, and the nesting depth. For the element itself it also carries the opacity
/// that the element still applies to its own rendering.
/// </summary>
internal readonly struct SvgResolveContext
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SvgResolveContext"/> struct. <see cref="Opacity"/> is the opacity of
    /// <paramref name="style"/>.
    /// </summary>
    /// <param name="style">The computed style of the element.</param>
    /// <param name="transform">The transform from the user space of the element to document user space.</param>
    /// <param name="viewport">The size of the nearest viewport, which percentages refer to.</param>
    /// <param name="depth">The nesting depth, counted in the document and through <c>use</c> references.</param>
    /// <param name="styleKey">
    /// The key that <see cref="SvgStyleCache"/> gave <paramref name="style"/>, or 0 when the style has no key. Pass a key
    /// only with the exact style value it was given for.
    /// </param>
    public SvgResolveContext(in SvgComputedStyle style, Matrix3x2 transform, SizeF viewport, int depth, int styleKey = 0)
    {
        this.Style = style;
        this.Transform = transform;
        this.Viewport = viewport;
        this.Depth = depth;
        this.StyleKey = styleKey;
        this.Opacity = style.Opacity;
    }

    /// <summary>
    /// Gets the computed style of the element. Children inherit from it, so it keeps the computed opacity also when a
    /// layer or a filter applies that opacity; see <see cref="Opacity"/>.
    /// </summary>
    public SvgComputedStyle Style { get; }

    /// <summary>
    /// Gets the key of <see cref="Style"/> in the style cache of the resolve, or 0 when the style has no key. A context
    /// built with a changed style, such as the style without markers of a marked shape, has no key, so the styles of its
    /// children are computed again instead of taken from the cache.
    /// </summary>
    public int StyleKey { get; }

    /// <summary>
    /// Gets the opacity that the element applies to its own rendering, as a group opacity or a paint alpha: the
    /// computed opacity of <see cref="Style"/>, or 1 when a layer or a filter of the element applies the opacity
    /// instead. Only the element itself reads it. Its children compute their own opacity from <see cref="Style"/>, so
    /// <c>opacity: inherit</c> takes the computed value of the element (CSS Cascading 4), and the opacity applies once.
    /// </summary>
    public float Opacity { get; init; }

    /// <summary>
    /// Gets the transform from the user space of the element to document user space.
    /// </summary>
    public Matrix3x2 Transform { get; }

    /// <summary>
    /// Gets the size of the nearest viewport, which percentages refer to.
    /// </summary>
    public SizeF Viewport { get; }

    /// <summary>
    /// Gets the nesting depth, counted in the document and through <c>use</c> references.
    /// </summary>
    public int Depth { get; }
}
