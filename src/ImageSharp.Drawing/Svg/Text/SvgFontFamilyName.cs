// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// One entry of a <c>font-family</c> list: a family name, or a CSS generic family.
/// </summary>
internal readonly struct SvgFontFamilyName
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SvgFontFamilyName"/> struct for a family name.
    /// </summary>
    /// <param name="name">The family name, as written, with quotes removed and identifier runs joined by one space.</param>
    public SvgFontFamilyName(string name)
    {
        this.Name = name;
        this.Generic = SvgGenericFontFamily.None;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgFontFamilyName"/> struct for a generic family.
    /// </summary>
    /// <param name="generic">The generic family.</param>
    public SvgFontFamilyName(SvgGenericFontFamily generic)
    {
        this.Name = null;
        this.Generic = generic;
    }

    /// <summary>
    /// Gets the family name, or <see langword="null"/> for a generic family.
    /// </summary>
    public string? Name { get; }

    /// <summary>
    /// Gets the generic family, or <see cref="SvgGenericFontFamily.None"/> when the entry names a family.
    /// </summary>
    public SvgGenericFontFamily Generic { get; }

    /// <summary>
    /// Returns whether two <c>font-family</c> lists hold the same entries in the same order. Names compare by ordinal, so
    /// two equal lists give the same faces in every lookup. Every computation of one declaration shares its array, so the
    /// reference test decides most comparisons.
    /// </summary>
    /// <param name="left">The first list.</param>
    /// <param name="right">The second list.</param>
    /// <returns><see langword="true"/> if the lists are equal; otherwise, <see langword="false"/>.</returns>
    public static bool ListEquals(SvgFontFamilyName[] left, SvgFontFamilyName[] right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.Length != right.Length)
        {
            return false;
        }

        for (int i = 0; i < left.Length; i++)
        {
            if (left[i].Generic != right[i].Generic || !string.Equals(left[i].Name, right[i].Name, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Adds the entries of a <c>font-family</c> list to a hash, so lists that <see cref="ListEquals"/> finds equal add the
    /// same values.
    /// </summary>
    /// <param name="hash">The hash to add to.</param>
    /// <param name="families">The list.</param>
    public static void AddListHash(ref HashCode hash, SvgFontFamilyName[] families)
    {
        foreach (SvgFontFamilyName family in families)
        {
            hash.Add(family.Generic);
            hash.Add(family.Name, StringComparer.Ordinal);
        }
    }
}
