// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// The faces that text with one set of font properties tries, in order: the primary face, and the face for each
/// character that the primary face does not have.
/// </summary>
/// <remarks>
/// <para>
/// The order is the one documented on <see cref="SvgLoadOptions.FontCollection"/>: the entries of the
/// <c>font-family</c> list, the fallback families, the default family, then every family of the collection in ordinal
/// order of the names. A chain holds the faces of its own list; the rest of the order is a <see cref="SvgFontFallback"/>
/// that every chain with the same weight, style, and stretch shares, so a document with a distinct <c>font-family</c>
/// value on every element builds the fallback families and scans the collection once, not once per value. The
/// collection part is built only when a character needs it, because it can load every face of a large system
/// collection.
/// </para>
/// <para>
/// A chain keeps no cache of its own: the faces of its list are few, and the shared order caches its answers per code
/// point and per sequence of code points.
/// </para>
/// </remarks>
internal sealed class SvgFontChain
{
    private readonly List<SvgFontFace> listed = [];
    private readonly SvgFontFallback fallback;

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgFontChain"/> class and resolves the faces of the family list.
    /// </summary>
    /// <param name="matcher">The matcher of the load.</param>
    /// <param name="key">The font properties.</param>
    public SvgFontChain(SvgFontMatcher matcher, SvgFontKey key)
    {
        foreach (SvgFontFamilyName entry in key.Families)
        {
            SvgFontFace[] candidates = matcher.GetFaces(entry);
            if (candidates.Length == 0)
            {
                continue;
            }

            // The list is short and holds each face once, so a linear search keeps it without a set.
            SvgFontFace face = SvgFontMatcher.SelectFace(candidates, key.Weight, key.Style, key.Stretch);
            if (!this.listed.Contains(face))
            {
                this.listed.Add(face);
            }
        }

        // A list that matched nothing takes the order whose primary family is the default family.
        this.fallback = matcher.GetFallback(key, this.listed.Count == 0);
        this.Primary = this.listed.Count > 0 ? this.listed[0] : this.fallback.First;
    }

    /// <summary>
    /// Gets the primary face, or <see langword="null"/> when the collection has no font.
    /// </summary>
    public SvgFontFace? Primary { get; }

    /// <summary>
    /// Returns the first face of the order that has a glyph for a code point.
    /// </summary>
    /// <param name="codePoint">The code point.</param>
    /// <returns>The face, or <see langword="null"/> when no face of the collection has a glyph.</returns>
    public SvgFontFace? GetFace(int codePoint)
    {
        if (this.Primary is null)
        {
            return null;
        }

        if (this.Primary.HasGlyph(codePoint))
        {
            return this.Primary;
        }

        for (int i = 1; i < this.listed.Count; i++)
        {
            if (this.listed[i].HasGlyph(codePoint))
            {
                return this.listed[i];
            }
        }

        return this.fallback.GetFace(codePoint);
    }

    /// <summary>
    /// Returns whether a face has a glyph for every given code point.
    /// </summary>
    /// <param name="face">The face to test.</param>
    /// <param name="codePoints">The code points.</param>
    /// <returns><see langword="true"/> if the face has every glyph; otherwise, <see langword="false"/>.</returns>
    public static bool HasGlyphs(SvgFontFace face, ReadOnlySpan<int> codePoints)
    {
        foreach (int codePoint in codePoints)
        {
            if (!face.HasGlyph(codePoint))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Returns the first face that has every code point of a cluster, trying the faces in order.
    /// </summary>
    /// <param name="codePoints">The code points of the cluster that need a glyph.</param>
    /// <returns>The face, or <see langword="null"/> when no face has all of them.</returns>
    public SvgFontFace? GetFace(ReadOnlySpan<int> codePoints)
    {
        if (codePoints.Length == 1)
        {
            return this.GetFace(codePoints[0]);
        }

        if (this.Primary is null)
        {
            return null;
        }

        if (HasGlyphs(this.Primary, codePoints))
        {
            return this.Primary;
        }

        for (int i = 1; i < this.listed.Count; i++)
        {
            if (HasGlyphs(this.listed[i], codePoints))
            {
                return this.listed[i];
            }
        }

        return this.fallback.GetFace(codePoints);
    }
}
