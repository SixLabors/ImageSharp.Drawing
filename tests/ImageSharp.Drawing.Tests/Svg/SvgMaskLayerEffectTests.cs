// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;
using SixLabors.ImageSharp.Drawing.Svg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace SixLabors.ImageSharp.Drawing.Tests.Svg;

/// <summary>
/// Tests the luminance effects of SVG masks run in place on a snapshot (<see cref="SvgMaskLayerEffect"/>): the backend
/// runs <c>ProcessRows</c> instead of the operation of the effect, so both must give the same pixels.
/// </summary>
public class SvgMaskLayerEffectTests
{
    /// <summary>
    /// Gets the widths of the snapshots: shorter and longer than the vector widths of the row conversions, with remainders.
    /// </summary>
    private static readonly int[] Widths = [1, 3, 7, 16, 17, 64, 333];

    [Fact]
    public void ProcessRows_EqualsTheOperation_Rgba32() => AssertEqualsTheOperation<Rgba32>();

    [Fact]
    public void ProcessRows_EqualsTheOperation_Bgra32() => AssertEqualsTheOperation<Bgra32>();

    [Fact]
    public void ProcessRows_EqualsTheOperation_Argb32() => AssertEqualsTheOperation<Argb32>();

    [Fact]
    public void ProcessRows_EqualsTheOperation_Rgb24() => AssertEqualsTheOperation<Rgb24>();

    [Fact]
    public void ProcessRows_EqualsTheOperation_Rgba64() => AssertEqualsTheOperation<Rgba64>();

    [Fact]
    public void ProcessRows_EqualsTheOperation_RgbaVector() => AssertEqualsTheOperation<RgbaVector>();

    [Fact]
    public void ProcessRows_EqualsTheOperation_L8() => AssertEqualsTheOperation<L8>();

    [Fact]
    public void ProcessRows_EqualsTheOperation_HalfVector4() => AssertEqualsTheOperation<HalfVector4>();

    private static void AssertEqualsTheOperation<TPixel>()
        where TPixel : unmanaged, IPixel<TPixel>
    {
        foreach (int threads in new[] { 1, -1 })
        {
            Configuration configuration = Configuration.Default.Clone();
            configuration.MaxDegreeOfParallelism = threads;
            foreach (SvgMaskLayerEffect effect in new[] { SvgMaskLayerEffect.Luminance, SvgMaskLayerEffect.LinearLuminance })
            {
                Assert.True(effect.ProcessesRows);
                foreach (int width in Widths)
                {
                    using Image<TPixel> expected = CreateImage<TPixel>(configuration, width, 41, (uint)(width * 7919) | 1);
                    using Image<TPixel> actual = expected.Clone();
                    expected.Mutate(effect.CreateOperation());
                    effect.ProcessRows(configuration, actual.Frames.RootFrame.PixelBuffer);

                    for (int y = 0; y < expected.Height; y++)
                    {
                        for (int x = 0; x < expected.Width; x++)
                        {
                            TPixel e = expected[x, y];
                            TPixel a = actual[x, y];
                            if (!e.Equals(a))
                            {
                                Assert.Fail($"Pixel ({x}, {y}) of width {width} differs: expected {e}, actual {a}.");
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Creates an image with a different color and alpha in every pixel, a quarter of them transparent with color
    /// channels and others with the smallest alphas.
    /// </summary>
    private static Image<TPixel> CreateImage<TPixel>(Configuration configuration, int width, int height, uint seed)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        Image<TPixel> image = new(configuration, width, height);
        uint state = seed;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                uint alpha = (state >> 24) & 0xFF;
                alpha = (state & 0x300) switch
                {
                    0x000 => 0,
                    0x100 => alpha % 3,
                    _ => alpha,
                };

                image[x, y] = TPixel.FromScaledVector4(new Vector4(
                    (state & 0xFF) / 255F,
                    ((state >> 10) & 0xFF) / 255F,
                    ((state >> 16) & 0xFF) / 255F,
                    alpha / 255F));
            }
        }

        return image;
    }
}
