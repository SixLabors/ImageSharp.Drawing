// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Drawing.Processing.Backends;
using SixLabors.ImageSharp.Drawing.Svg;
using SixLabors.ImageSharp.Drawing.Tests.TestUtilities.ImageComparison;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace SixLabors.ImageSharp.Drawing.Tests.Svg;

/// <summary>
/// Tests the replay of filter results in a retained scene: from the second replay on, the renderer of a result reads
/// converted rows instead of converting the texels again. Every replay must give the pixels of a direct draw, and the
/// converted rows must stay within the bytes that the scene cache counts for them.
/// </summary>
public class SvgTextureReplayTests
{
    /// <summary>
    /// The feature documents whose filter results draw at the device scale.
    /// </summary>
    private static readonly string[] Documents = ["filter-drop-shadow", "filter-blur", "filter-offset-merge", "filter-functions"];

    /// <summary>
    /// Every one of five replays of a retained scene equals a direct draw, in formats that keep converted rows and in
    /// formats that do not.
    /// </summary>
    /// <typeparam name="TPixel">The pixel format.</typeparam>
    /// <param name="provider">The image provider.</param>
    [Theory]
    [WithBlankImage(200, 200, PixelTypes.Rgba32 | PixelTypes.Bgra32 | PixelTypes.Argb32 | PixelTypes.Rgb24 | PixelTypes.L8 | PixelTypes.Rgba64 | PixelTypes.RgbaVector)]
    public void Replays_EqualTheDirectDraw<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        foreach (string name in Documents)
        {
            SvgDocument document = Load(name);
            using Image<TPixel> direct = provider.GetImage();
            direct.Mutate(x => x.Paint(canvas => canvas.DrawSvg(document, PointF.Empty)));

            using Image<TPixel> recorded = provider.GetImage();
            DrawingBackendScene scene = null;
            recorded.Mutate(x => x.Paint(canvas =>
            {
                canvas.DrawSvg(document, PointF.Empty);
                scene = canvas.CreateScene();
            }));

            try
            {
                for (int i = 0; i < 5; i++)
                {
                    using Image<TPixel> replayed = provider.GetImage();
                    replayed.Mutate(x => x.Paint(canvas => canvas.RenderScene(scene)));
                    ImageComparer.Exact.VerifySimilarity(direct, replayed);
                }
            }
            finally
            {
                scene.Dispose();
            }
        }
    }

    /// <summary>
    /// On one thread the converted rows are allocated in the second replay only, at most the counted bytes of the results,
    /// and later replays allocate no more than the third.
    /// </summary>
    [Fact]
    public void ConvertedRows_AreAllocatedOnceWithinTheCountedBytes()
    {
        Configuration configuration = Configuration.Default.Clone();
        configuration.MaxDegreeOfParallelism = 1;
        SvgDocument document = Load("filter-drop-shadow");
        using Image<Rgba32> image = new(configuration, 200, 200);
        DrawingBackendScene scene = null;
        image.Mutate(x => x.Paint(canvas =>
        {
            canvas.DrawSvg(document, PointF.Empty);
            scene = canvas.CreateScene();
        }));

        try
        {
            long counted = SvgTextureBrush.GetConvertedRowBytes(scene.OwnedResources);
            Assert.True(counted > 0);

            long[] allocated = new long[6];
            for (int i = 0; i < allocated.Length; i++)
            {
                long start = GC.GetAllocatedBytesForCurrentThread();
                image.Mutate(x => x.Paint(canvas => canvas.RenderScene(scene)));
                allocated[i] = GC.GetAllocatedBytesForCurrentThread() - start;
            }

            // The rows of the second replay: one array per texel row, at most 4 bytes per texel plus the array headers and
            // the table of rows.
            long rows = allocated[1] - allocated[2];
            Assert.True(rows > 0, $"The second replay allocated {allocated[1]} bytes, the third {allocated[2]}.");
            Assert.True(rows <= counted * 2, $"The converted rows took {rows} bytes for {counted} counted bytes.");
            for (int i = 3; i < allocated.Length; i++)
            {
                Assert.True(allocated[i] <= allocated[2] + 1024, $"Replay {i + 1} allocated {allocated[i]} bytes, the third {allocated[2]}.");
            }
        }
        finally
        {
            scene.Dispose();
        }
    }

    /// <summary>
    /// Loads a feature document.
    /// </summary>
    private static SvgDocument Load(string name)
        => SvgDocument.Load(TestFile.GetInputFileFullPath($"Svg/Features/{name}.svg"), new SvgLoadOptions { CacheScenes = false });
}
