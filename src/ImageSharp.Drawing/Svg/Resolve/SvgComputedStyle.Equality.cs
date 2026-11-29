// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <content>
/// Equality of computed values, for the caches that reuse a result computed for an equal style.
/// </content>
internal partial struct SvgComputedStyle
{
    /// <summary>
    /// Returns whether two computed styles hold equal values for every property.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The text layout cache uses it: a layout holds the computed styles of its spans, which inherit from this style, so
    /// the layout depends on every property. The comparison takes each member by its own type, so nothing is boxed. The
    /// shared parts compare by reference first and then by value: a style that is computed again for the same element
    /// gets a new copy of its text, filter, and geometry values whenever the element declares one of them, so a
    /// comparison by reference alone would rarely match. Numbers compare with <see cref="float.Equals(float)"/>, which
    /// makes NaN equal to NaN: text values such as <c>font-size-adjust: none</c> are stored as NaN.
    /// </para>
    /// <para>
    /// Values that come from the specified style keep their references in every computation of the same declaration:
    /// the font family list, the feature settings, the filter list, the path of <c>d</c>, the CSS transform, the basic
    /// shape of a reference, and the custom properties of an element that declares none. These compare by reference, so
    /// equal values from different declarations do not match; the cache then lays out again, which is correct and only
    /// slower. A new member of the computed style or of its shared parts must be added here.
    /// </para>
    /// </remarks>
    /// <param name="other">The other style.</param>
    /// <returns><see langword="true"/> if every property has the same computed value; otherwise, <see langword="false"/>.</returns>
    public readonly bool ValueEquals(in SvgComputedStyle other)
        => this.Color == other.Color
        && this.Display == other.Display
        && this.Visibility == other.Visibility
        && this.Opacity.Equals(other.Opacity)
        && PaintEquals(this.Fill, other.Fill)
        && this.FillOpacity.Equals(other.FillOpacity)
        && this.FillRule == other.FillRule
        && PaintEquals(this.Stroke, other.Stroke)
        && this.StrokeOpacity.Equals(other.StrokeOpacity)
        && LengthEquals(this.StrokeWidth, other.StrokeWidth)
        && this.StrokeLineCap == other.StrokeLineCap
        && this.StrokeLineJoin == other.StrokeLineJoin
        && this.StrokeMiterLimit.Equals(other.StrokeMiterLimit)
        && this.StrokeDashArray.Start == other.StrokeDashArray.Start
        && this.StrokeDashArray.Count == other.StrokeDashArray.Count
        && LengthEquals(this.StrokeDashOffset, other.StrokeDashOffset)
        && this.FontSize.Equals(other.FontSize)
        && PaintEquals(this.StopColor, other.StopColor)
        && this.StopOpacity.Equals(other.StopOpacity)
        && TargetEquals(this.ClipPath, other.ClipPath)
        && this.ClipRule == other.ClipRule
        && TargetEquals(this.Mask, other.Mask)
        && this.MaskType == other.MaskType
        && this.MixBlendMode == other.MixBlendMode
        && this.Isolation == other.Isolation
        && this.PaintOrder == other.PaintOrder
        && this.VectorEffect == other.VectorEffect
        && this.Overflow == other.Overflow
        && TargetEquals(this.MarkerStart, other.MarkerStart)
        && TargetEquals(this.MarkerMid, other.MarkerMid)
        && TargetEquals(this.MarkerEnd, other.MarkerEnd)
        && this.ImageRendering == other.ImageRendering
        && this.ShapeRendering == other.ShapeRendering
        && this.ColorInterpolation == other.ColorInterpolation
        && ReferenceEquals(this.CustomProperties, other.CustomProperties)
        && TextEquals(this.Text, other.Text)
        && FiltersEquals(this.Filters, other.Filters)
        && GeometryEquals(this.Geometry, other.Geometry);

    /// <summary>
    /// Returns whether two lengths have the same value and unit.
    /// </summary>
    /// <param name="left">The first length.</param>
    /// <param name="right">The second length.</param>
    /// <returns><see langword="true"/> if they are equal; otherwise, <see langword="false"/>.</returns>
    private static bool LengthEquals(SvgLength left, SvgLength right)
        => left.Value.Equals(right.Value) && left.Unit == right.Unit;

    /// <summary>
    /// Returns whether two paints are equal.
    /// </summary>
    /// <param name="left">The first paint.</param>
    /// <param name="right">The second paint.</param>
    /// <returns><see langword="true"/> if they are equal; otherwise, <see langword="false"/>.</returns>
    private static bool PaintEquals(SvgPaint left, SvgPaint right)
        => left.Kind == right.Kind
        && left.Fallback == right.Fallback
        && left.Color == right.Color
        && string.Equals(left.Reference, right.Reference, StringComparison.Ordinal);

    /// <summary>
    /// Returns whether two references name the same element or hold the same basic shape.
    /// </summary>
    /// <param name="left">The first reference.</param>
    /// <param name="right">The second reference.</param>
    /// <returns><see langword="true"/> if they are equal; otherwise, <see langword="false"/>.</returns>
    private static bool TargetEquals(SvgReference left, SvgReference right)
        => left.IsNone == right.IsNone
        && string.Equals(left.Id, right.Id, StringComparison.Ordinal)
        && ReferenceEquals(left.Shape, right.Shape);

    /// <summary>
    /// Returns whether two computed text styles are equal.
    /// </summary>
    /// <param name="left">The first style.</param>
    /// <param name="right">The second style.</param>
    /// <returns><see langword="true"/> if they are equal; otherwise, <see langword="false"/>.</returns>
    private static bool TextEquals(SvgTextStyle left, SvgTextStyle right)
        => ReferenceEquals(left, right)
        || (SvgFontFamilyName.ListEquals(left.FontFamily, right.FontFamily)
            && left.FontStyle == right.FontStyle
            && left.FontWeight.Equals(right.FontWeight)
            && left.FontStretch.Equals(right.FontStretch)
            && left.FontVariant == right.FontVariant
            && left.FontSizeAdjust.Equals(right.FontSizeAdjust)
            && left.FontKerning == right.FontKerning
            && LengthEquals(left.Kerning, right.Kerning)
            && left.TextAnchor == right.TextAnchor
            && left.TextDecorationLine == right.TextDecorationLine
            && left.TextDecorationStyle == right.TextDecorationStyle
            && PaintEquals(left.TextDecorationColor, right.TextDecorationColor)
            && LengthEquals(left.LetterSpacing, right.LetterSpacing)
            && LengthEquals(left.WordSpacing, right.WordSpacing)
            && left.DominantBaseline == right.DominantBaseline
            && left.AlignmentBaseline == right.AlignmentBaseline
            && left.BaselineShiftKind == right.BaselineShiftKind
            && LengthEquals(left.BaselineShift, right.BaselineShift)
            && left.WritingMode == right.WritingMode
            && left.Direction == right.Direction
            && left.UnicodeBidi == right.UnicodeBidi
            && left.WhiteSpace == right.WhiteSpace
            && left.WhiteSpaceCollapse == right.WhiteSpaceCollapse
            && ReferenceEquals(left.FontFeatureSettings, right.FontFeatureSettings)
            && left.FontVariantLigatures == right.FontVariantLigatures
            && left.FontVariantCaps == right.FontVariantCaps
            && left.FontVariantNumeric == right.FontVariantNumeric
            && left.FontVariantEastAsian == right.FontVariantEastAsian
            && left.FontVariantPosition == right.FontVariantPosition
            && left.TextRendering == right.TextRendering
            && left.GlyphOrientationVertical.Equals(right.GlyphOrientationVertical)
            && left.GlyphOrientationHorizontal.Equals(right.GlyphOrientationHorizontal)
            && left.AncestorDecorationLine == right.AncestorDecorationLine);

    /// <summary>
    /// Returns whether two computed filter styles are equal.
    /// </summary>
    /// <param name="left">The first style.</param>
    /// <param name="right">The second style.</param>
    /// <returns><see langword="true"/> if they are equal; otherwise, <see langword="false"/>.</returns>
    private static bool FiltersEquals(SvgFilterStyle left, SvgFilterStyle right)
        => ReferenceEquals(left, right)
        || (ReferenceEquals(left.Filter, right.Filter)
            && left.ColorInterpolationFilters == right.ColorInterpolationFilters
            && PaintEquals(left.FloodColor, right.FloodColor)
            && left.FloodOpacity.Equals(right.FloodOpacity)
            && PaintEquals(left.LightingColor, right.LightingColor));

    /// <summary>
    /// Returns whether two computed geometry styles are equal.
    /// </summary>
    /// <param name="left">The first style.</param>
    /// <param name="right">The second style.</param>
    /// <returns><see langword="true"/> if they are equal; otherwise, <see langword="false"/>.</returns>
    private static bool GeometryEquals(SvgGeometryStyle left, SvgGeometryStyle right)
        => ReferenceEquals(left, right)
        || (LengthEquals(left.X, right.X)
            && LengthEquals(left.Y, right.Y)
            && LengthEquals(left.Width, right.Width)
            && LengthEquals(left.Height, right.Height)
            && LengthEquals(left.Cx, right.Cx)
            && LengthEquals(left.Cy, right.Cy)
            && LengthEquals(left.R, right.R)
            && LengthEquals(left.Rx, right.Rx)
            && LengthEquals(left.Ry, right.Ry)
            && ReferenceEquals(left.D, right.D)
            && left.TransformBox == right.TransformBox
            && LengthEquals(left.TransformOriginX, right.TransformOriginX)
            && LengthEquals(left.TransformOriginY, right.TransformOriginY)
            && left.Transform == right.Transform
            && ReferenceEquals(left.CssTransform, right.CssTransform)
            && left.FromStyle == right.FromStyle
            && left.FromParentAttribute == right.FromParentAttribute);
}
