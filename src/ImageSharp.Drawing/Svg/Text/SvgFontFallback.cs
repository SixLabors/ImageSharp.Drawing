// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// The part of the fallback order that does not depend on the <c>font-family</c> list: the fallback families, the
/// default family, then every family of the collection in ordinal order of the names, each with the face that the
/// weight, style, and stretch select. One instance serves every chain with the same font properties apart from the list
/// (<see cref="SvgFontMatcher.GetFallback"/>), so a character that no listed face has scans the collection once per load
/// and set of font properties, not once per <c>font-family</c> value.
/// </summary>
/// <remarks>
/// <para>
/// A chain tries its listed faces first and then this order. The order holds each face once; a face that is also in the
/// list of a chain stays here too, which does not change the answer: the chain tried that face before and it had no
/// glyph, so the first face here that has the glyph is not one of the listed faces. Answers are cached per code point and
/// per sequence of code points, as the chain caches them.
/// </para>
/// <para>
/// There are two orders per set of font properties. After a list that matched a face, the fallback families come first
/// and the default family after them. When no entry of the list matched, the default family is the primary family, also
/// when a fallback family already holds its face, so it comes first, and a chain with such a list is this order alone.
/// </para>
/// </remarks>
internal sealed class SvgFontFallback
{
    private readonly SvgFontMatcher matcher;
    private readonly SvgFontKey key;
    private readonly List<SvgFontFace> faces = [];
    private readonly HashSet<SvgFontFace> seen = [];
    private Dictionary<int, SvgFontFace?>? byCodePoint;
    private Dictionary<int, (int[] CodePoints, SvgFontFace? Face)>? bySequence;
    private bool collectionAdded;

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgFontFallback"/> class and resolves the fallback and default
    /// families.
    /// </summary>
    /// <param name="matcher">The matcher of the load.</param>
    /// <param name="key">The font properties; the family list is not used.</param>
    /// <param name="defaultFirst">
    /// <see langword="true"/> for the order of a list that matched no face: the default family first. Such an order
    /// without any face starts with the collection.
    /// </param>
    public SvgFontFallback(SvgFontMatcher matcher, SvgFontKey key, bool defaultFirst)
    {
        this.matcher = matcher;
        this.key = key;

        foreach (SvgFontFamilyName entry in matcher.FallbackFamilies)
        {
            _ = this.AddFamily(entry);
        }

        SvgFontFace? defaultFace = this.AddFamily(matcher.DefaultFamily);
        if (defaultFirst && defaultFace is not null)
        {
            _ = this.faces.Remove(defaultFace);
            this.faces.Insert(0, defaultFace);
        }

        if (defaultFirst && this.faces.Count == 0)
        {
            // Without any match, the first family of the collection in name order is the primary family.
            this.AddCollection();
        }
    }

    /// <summary>
    /// Gets the first face of the order before the collection is added, or the first face of the collection; for the order
    /// of a list that matched no face this is the primary face. <see langword="null"/> when the order has no face.
    /// </summary>
    public SvgFontFace? First => this.faces.Count > 0 ? this.faces[0] : null;

    /// <summary>
    /// Returns the first face of the order that has a glyph for a code point, adding the collection when the faces
    /// before it have none.
    /// </summary>
    /// <param name="codePoint">The code point.</param>
    /// <returns>The face, or <see langword="null"/> when no face of the collection has a glyph.</returns>
    public SvgFontFace? GetFace(int codePoint)
    {
        this.byCodePoint ??= [];
        if (this.byCodePoint.TryGetValue(codePoint, out SvgFontFace? cached))
        {
            return cached;
        }

        SvgFontFace? found = this.Find(codePoint, 0);
        if (found is null && !this.collectionAdded)
        {
            int start = this.faces.Count;
            this.AddCollection();
            found = this.Find(codePoint, start);
        }

        this.byCodePoint.Add(codePoint, found);
        return found;
    }

    /// <summary>
    /// Returns the first face of the order that has a glyph for every code point of a cluster, adding the collection
    /// when the faces before it do not.
    /// </summary>
    /// <param name="codePoints">The code points of the cluster.</param>
    /// <returns>The face, or <see langword="null"/> when no face has all of them.</returns>
    public SvgFontFace? GetFace(ReadOnlySpan<int> codePoints)
    {
        // The answer is kept under the hash of the sequence, with the sequence to tell a collision: a colliding sequence
        // is searched again and takes the entry. An answer stays valid, because faces are only added after the ones
        // already searched.
        HashCode hasher = default;
        hasher.AddBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(codePoints));
        int hash = hasher.ToHashCode();
        this.bySequence ??= [];
        if (this.bySequence.TryGetValue(hash, out (int[] CodePoints, SvgFontFace? Face) cached) && codePoints.SequenceEqual(cached.CodePoints))
        {
            return cached.Face;
        }

        SvgFontFace? found = this.Find(codePoints, 0);
        if (found is null && !this.collectionAdded)
        {
            int start = this.faces.Count;
            this.AddCollection();
            found = this.Find(codePoints, start);
        }

        this.bySequence[hash] = (codePoints.ToArray(), found);
        return found;
    }

    /// <summary>
    /// Finds the first face from an index that has a glyph for a code point.
    /// </summary>
    /// <param name="codePoint">The code point.</param>
    /// <param name="start">The index of the first face to try.</param>
    /// <returns>The face, or <see langword="null"/>.</returns>
    private SvgFontFace? Find(int codePoint, int start)
    {
        for (int i = start; i < this.faces.Count; i++)
        {
            if (this.faces[i].HasGlyph(codePoint))
            {
                return this.faces[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Finds the first face from an index that has a glyph for every code point of a sequence.
    /// </summary>
    /// <param name="codePoints">The code points.</param>
    /// <param name="start">The index of the first face to try.</param>
    /// <returns>The face, or <see langword="null"/>.</returns>
    private SvgFontFace? Find(ReadOnlySpan<int> codePoints, int start)
    {
        for (int i = start; i < this.faces.Count; i++)
        {
            if (SvgFontChain.HasGlyphs(this.faces[i], codePoints))
            {
                return this.faces[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Adds the selected face of a family entry, unless the entry matches nothing or the face is already in the order.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The selected face, which is in the order, or <see langword="null"/> when the entry matches nothing.</returns>
    private SvgFontFace? AddFamily(SvgFontFamilyName entry)
    {
        SvgFontFace[] candidates = this.matcher.GetFaces(entry);
        if (candidates.Length == 0)
        {
            return null;
        }

        SvgFontFace face = SvgFontMatcher.SelectFace(candidates, this.key.Weight, this.key.Style, this.key.Stretch);
        if (this.seen.Add(face))
        {
            this.faces.Add(face);
        }

        return face;
    }

    /// <summary>
    /// Adds the selected face of every family of the collection, in ordinal order of the names.
    /// </summary>
    private void AddCollection()
    {
        this.collectionAdded = true;
        this.matcher.CollectionScans++;
        foreach (string name in this.matcher.GetFamilyNames())
        {
            _ = this.AddFamily(new SvgFontFamilyName(name));
        }
    }
}
