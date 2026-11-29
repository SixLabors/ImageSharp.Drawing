// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// A specified <c>stroke-dasharray</c> value: a range in the dash length table of the element tree. Read the lengths with
/// <see cref="SvgElementTree.GetDashArray(SvgDashArray)"/>.
/// </summary>
internal readonly struct SvgDashArray
{
    // The number of lengths, with the sign bit set for a font-relative list. The flag shares the field so that the
    // specified and computed styles, which hold this struct, do not grow.
    private readonly int countAndFlag;

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgDashArray"/> struct.
    /// </summary>
    /// <param name="start">The index of the first length in the dash length table.</param>
    /// <param name="count">The number of lengths; zero for <c>none</c>.</param>
    /// <param name="isFontRelative">Whether a length uses a unit that refers to the font of the element: <c>em</c>, <c>ex</c>, <c>ch</c>, or a math function.</param>
    public SvgDashArray(int start, int count, bool isFontRelative = false)
    {
        this.Start = start;
        this.countAndFlag = isFontRelative ? count | int.MinValue : count;
    }

    /// <summary>
    /// Gets the index of the first length in the dash length table.
    /// </summary>
    public int Start { get; }

    /// <summary>
    /// Gets the number of lengths. The parser rejects an empty list, so zero means <c>none</c>.
    /// </summary>
    public int Count => this.countAndFlag & int.MaxValue;

    /// <summary>
    /// Gets a value indicating whether a length of the list can refer to the font of the element that declares it: a
    /// length in <c>em</c>, <c>ex</c>, or <c>ch</c>, or a math function, which may contain one. Such a list computes to
    /// pixels at the declaring element (<see cref="SvgStyleContext.ToComputedDashArray"/>); any other list is already in
    /// its computed form.
    /// </summary>
    public bool IsFontRelative => this.countAndFlag < 0;

    /// <summary>
    /// Gets a value indicating whether the value is <c>none</c>.
    /// </summary>
    public bool IsNone => this.Count == 0;

    /// <summary>
    /// Returns whether a dash length can refer to the font of the element that declares it.
    /// </summary>
    /// <param name="length">The length.</param>
    /// <returns><see langword="true"/> for <c>em</c>, <c>ex</c>, <c>ch</c>, and math functions that mix units.</returns>
    public static bool IsFontRelativeLength(SvgLength length)
        => length.Unit is SvgLengthUnit.Em or SvgLengthUnit.Ex or SvgLengthUnit.Ch or SvgLengthUnit.Calc;
}
