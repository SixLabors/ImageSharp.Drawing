// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// Where the declaration that <see cref="SvgPropertyParser"/> parses comes from. Some lengths are valid without a unit
/// in one origin and not in another; see <see cref="SvgPropertyParser.TryParsePresentationAttribute"/> and
/// <see cref="SvgPropertyParser.ParseStyleAttribute"/>.
/// </summary>
internal enum SvgDeclarationOrigin : byte
{
    /// <summary>
    /// A rule of a style sheet. This is the origin outside the two entry points for attributes.
    /// </summary>
    StyleSheet,

    /// <summary>
    /// The declarations of a <c>style</c> attribute.
    /// </summary>
    StyleAttribute,

    /// <summary>
    /// The value of a presentation attribute.
    /// </summary>
    PresentationAttribute,
}
