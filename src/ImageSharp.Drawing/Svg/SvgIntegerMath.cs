// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Runtime.CompilerServices;

namespace SixLabors.ImageSharp.Drawing.Svg;

/// <summary>
/// Integer helpers of the SVG code.
/// </summary>
internal static class SvgIntegerMath
{
    /// <summary>
    /// Returns the remainder of a division that is never negative, as the tiling of repeated images and the ring of rows
    /// of a filter need for positions left of or above the origin.
    /// </summary>
    /// <param name="value">The dividend.</param>
    /// <param name="divisor">The divisor; greater than zero.</param>
    /// <returns>The remainder in the range 0 to <paramref name="divisor"/> - 1.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Modulo(int value, int divisor)
    {
        int remainder = value % divisor;
        return remainder < 0 ? remainder + divisor : remainder;
    }
}
