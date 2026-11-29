// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Runtime.InteropServices;
using SixLabors.Fonts;
using SixLabors.Fonts.Unicode;

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// The document state that computed values need beyond the specified styles: the parser and the budget of
/// <c>var()</c> substitution, the math functions that mix units, and the font metrics of the <c>ch</c> unit. One instance
/// serves one resolve; <see cref="SvgUnitBasis.Context"/> carries it to every place that computes lengths.
/// </summary>
/// <remarks>
/// <para>
/// Values that substitution produces are parsed again at computed-value time. Their dash lengths and math functions go
/// to tables of this context, whose references are negative (<see cref="SvgDashArray.Start"/>, and
/// <see cref="SvgCalcTable.NegativeIndices"/>), so that the tables of the element tree stay unchanged after the read.
/// </para>
/// <para>
/// Everything here is created on first use, so a document without custom properties, mixed math functions, or
/// <c>ch</c> pays only for the instance. It is not thread-safe; the resolve stage is single-threaded.
/// </para>
/// </remarks>
internal sealed class SvgStyleContext
{
    private readonly SvgCalcTable? documentCalc;
    private readonly SvgElementTree? tree;
    private readonly SvgLoadOptions options;
    private SvgPropertyParser? parser;
    private SvgCalcTable? substitutionCalc;
    private SvgFontMatcher? fonts;
    private Dictionary<SvgFontChain, float>? zeroAdvances;
    private Dictionary<(int Start, float FontSize, float ZeroAdvance, float RootFontSize, SizeF Viewport), SvgDashArray>? computedDashArrays;

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgStyleContext"/> class.
    /// </summary>
    /// <param name="documentCalc">The math functions of the document, from the element tree, or <see langword="null"/>.</param>
    /// <param name="options">The load options, which name the fonts.</param>
    /// <param name="tree">
    /// The element tree, whose dash length table <see cref="ToComputedDashArray"/> reads. The resolve always passes it;
    /// a context without a tree serves lengths that are not dash arrays.
    /// </param>
    public SvgStyleContext(SvgCalcTable? documentCalc, SvgLoadOptions options, SvgElementTree? tree = null)
    {
        this.documentCalc = documentCalc;
        this.options = options;
        this.tree = tree;
    }

    /// <summary>
    /// Gets the substitution budget of the document.
    /// </summary>
    public SvgSubstitutionBudget Budget { get; } = new();

    /// <summary>
    /// Gets the parser for substituted values, with its own color cache and dash length table.
    /// </summary>
    public SvgPropertyParser Parser => this.parser ??= new SvgPropertyParser();

    /// <summary>
    /// Gets the table for the math functions of substituted values.
    /// </summary>
    public SvgCalcTable SubstitutionCalc => this.substitutionCalc ??= new SvgCalcTable(true);

    /// <summary>
    /// Gets the number of expressions in <see cref="SubstitutionCalc"/>, without creating the table.
    /// </summary>
    public int SubstitutionCalcCount => this.substitutionCalc?.Count ?? 0;

    /// <summary>
    /// Returns the expression of a length of unit <see cref="SvgLengthUnit.Calc"/>.
    /// </summary>
    /// <param name="value">The length.</param>
    /// <returns>The expression, or <see langword="null"/> when no table has it.</returns>
    public SvgCalcExpression? GetCalc(SvgLength value)
        => value.Value < 0F ? this.substitutionCalc?.Get(value) : this.documentCalc?.Get(value);

    /// <summary>
    /// Converts a dash array that the parser of this context produced into the form that the resolve stage reads from
    /// this context: a negative start, so it does not index the dash length table of the element tree.
    /// </summary>
    /// <param name="value">The dash array from <see cref="Parser"/>.</param>
    /// <returns>The dash array with its start moved below zero; <c>none</c> stays as it is.</returns>
    public static SvgDashArray ToContextDashArray(SvgDashArray value)
        => value.IsNone ? value : new SvgDashArray(-value.Start - 1, value.Count, value.IsFontRelative);

    /// <summary>
    /// Gets the lengths of a dash array whose start is negative, which substitution or
    /// <see cref="ToComputedDashArray"/> produced.
    /// </summary>
    /// <param name="value">The dash array.</param>
    /// <returns>The lengths.</returns>
    public ReadOnlySpan<SvgLength> GetDashArray(SvgDashArray value)
        => CollectionsMarshal.AsSpan(this.Parser.DashLengths).Slice(-value.Start - 1, value.Count);

    /// <summary>
    /// Converts a dash array with font-relative lengths to its computed form: each length that does not depend on the
    /// viewport becomes pixels with the font of the declaring element, and a percentage, or a math function with one,
    /// stays as it is, because it refers to the viewport of the element that paints. CSS Values 4 computes font-relative
    /// lengths this way, so a shape that inherits the list takes the font of the element that declares it.
    /// </summary>
    /// <remarks>
    /// The computed lengths go to the dash length table of <see cref="Parser"/>, and the result indexes that table with a
    /// negative start, as a substituted value does. A style is computed again by every box query and instance, so the
    /// result is kept per list and per value that the conversion reads: the font size, the advance of "0" for <c>ch</c>,
    /// and the root font size and viewport size of the basis. Each computation of the same declaration with the same
    /// values returns the same range instead of adding lengths again, so the table grows with the distinct values, not
    /// with the computations. Only lists marked <see cref="SvgDashArray.IsFontRelative"/> come here, so documents
    /// without them allocate nothing.
    /// </remarks>
    /// <param name="value">A dash array of a specified style with <see cref="SvgDashArray.IsFontRelative"/>.</param>
    /// <param name="fontSize">The computed font size of the declaring element.</param>
    /// <param name="units">The unit basis with the font of the declaring element, for <c>ch</c>.</param>
    /// <returns>The computed dash array, which is not font-relative.</returns>
    public SvgDashArray ToComputedDashArray(SvgDashArray value, float fontSize, SvgUnitBasis units)
    {
        // A list from a substitution already lives in the table that receives the result, so its lengths are read by
        // index: adding to the list can move its storage.
        List<SvgLength> table = this.Parser.DashLengths;

        // Only ch, alone or in a math function, reads the font, and the advance of "0" is all that it reads. The advance
        // is asked for only then, because the answer loads the font. 0.5 is the advance without a font (SvgUnits). A math
        // function is looked up as SvgUnits evaluates it, through the context of the basis.
        float zeroAdvance = 0F;
        for (int i = 0; i < value.Count; i++)
        {
            SvgLength dash = this.GetSpecifiedDash(value, table, i);
            if (SvgUnits.UsesCh(dash, dash.Unit == SvgLengthUnit.Calc ? units.Context?.GetCalc(dash) : null))
            {
                zeroAdvance = units.Font is SvgTextStyle font ? this.GetZeroAdvance(font) : 0.5F;
                break;
            }
        }

        this.computedDashArrays ??= [];
        (int, float, float, float, SizeF) key = (value.Start, fontSize, zeroAdvance, units.RootFontSize, units.ViewportSize);
        if (this.computedDashArrays.TryGetValue(key, out SvgDashArray computed))
        {
            return computed;
        }

        int start = table.Count;
        for (int i = 0; i < value.Count; i++)
        {
            SvgLength length = this.GetSpecifiedDash(value, table, i);
            table.Add(SvgUnits.HasPercentage(length, units) ? length : new SvgLength(SvgUnits.ToPixels(length, fontSize, units), SvgLengthUnit.Px));
        }

        computed = new SvgDashArray(-start - 1, value.Count);
        this.computedDashArrays.Add(key, computed);
        return computed;
    }

    /// <summary>
    /// Returns one length of a specified dash array, from the table of the context for a negative start and from the
    /// element tree otherwise.
    /// </summary>
    /// <param name="value">The dash array.</param>
    /// <param name="table">The dash length table of <see cref="Parser"/>.</param>
    /// <param name="index">The index of the length in the array.</param>
    /// <returns>The length.</returns>
    private SvgLength GetSpecifiedDash(SvgDashArray value, List<SvgLength> table, int index)
        => value.Start < 0 ? table[-value.Start - 1 + index] : this.tree!.GetDashArray(value)[index];

    /// <summary>
    /// Returns the advance of "0" in the first available font of a text style, in ems, which is the <c>ch</c> unit of
    /// CSS Values 4. Results are cached per font.
    /// </summary>
    /// <param name="text">The computed text style.</param>
    /// <returns>The advance in ems; 0.5 when no font is available or the font has no "0".</returns>
    public float GetZeroAdvance(SvgTextStyle text)
    {
        this.fonts ??= new SvgFontMatcher(this.options);
        SvgFontChain chain = this.fonts.GetChain(text);
        this.zeroAdvances ??= [];
        if (this.zeroAdvances.TryGetValue(chain, out float advance))
        {
            return advance;
        }

        advance = 0.5F;
        if (chain.Primary is SvgFontFace face
            && face.HasGlyph('0')
            && face.Metrics.TryGetGlyphMetrics(
                new CodePoint('0'),
                TextAttributes.None,
                TextDecorations.None,
                LayoutMode.HorizontalTopBottom,
                ColorFontSupport.None,
                default,
                out FontGlyphMetrics? metrics)
            && metrics is not null
            && metrics.UnitsPerEm > 0)
        {
            advance = metrics.AdvanceWidth / (float)metrics.UnitsPerEm;
        }

        this.zeroAdvances.Add(chain, advance);
        return advance;
    }
}
