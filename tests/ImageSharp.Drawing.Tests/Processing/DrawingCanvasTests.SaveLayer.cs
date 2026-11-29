// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Numerics;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Drawing.Tests.TestUtilities.ImageComparison;
using SixLabors.ImageSharp.Memory;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace SixLabors.ImageSharp.Drawing.Tests.Processing;

public partial class DrawingCanvasTests
{
    [Fact]
    public void SaveLayer_IncrementsSaveCount()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> target = new(64, 64);
        using DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, target, new DrawingOptions());

        Assert.Equal(1, canvas.SaveCount);

        int count = canvas.SaveLayer();
        Assert.Equal(2, count);
        Assert.Equal(2, canvas.SaveCount);
    }

    [Fact]
    public void SaveLayer_WithOptions_IncrementsSaveCount()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> target = new(64, 64);
        using DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, target, new DrawingOptions());

        int count = canvas.SaveLayer(new GraphicsOptions { BlendPercentage = 0.5f });
        Assert.Equal(2, count);
        Assert.Equal(2, canvas.SaveCount);
    }

    [Fact]
    public void SaveLayer_WithBounds_IncrementsSaveCount()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> target = new(64, 64);
        using DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, target, new DrawingOptions());

        int count = canvas.SaveLayer(new GraphicsOptions(), new Rectangle(10, 10, 32, 32));
        Assert.Equal(2, count);
        Assert.Equal(2, canvas.SaveCount);
    }

    [Fact]
    public void SaveLayer_WithBounds_DoesNotShiftCanvasCoordinates()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> target = new(64, 64);
        using (DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, target, new DrawingOptions()))
        {
            canvas.Fill(new SolidBrush(Color.White));

            canvas.SaveLayer(new GraphicsOptions(), new Rectangle(10, 10, 32, 32));
            canvas.Fill(new SolidBrush(Color.Red), new RectanglePolygon(10, 10, 10, 10));
            canvas.Restore();
        }

        Assert.Equal(new Rgba32(255, 0, 0, 255), target[15, 15]);
        Assert.Equal(new Rgba32(255, 255, 255, 255), target[25, 25]);
    }

    [Fact]
    public void SaveLayer_WithBounds_UsesCurrentTransformForLayerBounds()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> target = new(64, 64);
        using (DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, target, new DrawingOptions()))
        {
            canvas.Fill(new SolidBrush(Color.White));

            DrawingOptions translatedOptions = new()
            {
                Transform = Matrix4x4.CreateTranslation(20, 0, 0)
            };

            canvas.Save(translatedOptions);
            canvas.SaveLayer(new GraphicsOptions(), new Rectangle(10, 10, 10, 10));
            canvas.Fill(new SolidBrush(Color.Red), new RectanglePolygon(10, 10, 10, 10));
            canvas.Restore();
            canvas.Restore();
        }

        Assert.Equal(new Rgba32(255, 0, 0, 255), target[35, 15]);
        Assert.Equal(new Rgba32(255, 255, 255, 255), target[15, 15]);
    }

    [Fact]
    public void SaveLayer_Restore_DecrementsSaveCount()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> target = new(64, 64);
        using DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, target, new DrawingOptions());

        canvas.SaveLayer();
        Assert.Equal(2, canvas.SaveCount);

        canvas.Restore();
        Assert.Equal(1, canvas.SaveCount);
    }

    [Fact]
    public void SaveLayer_RestoreTo_DecrementsSaveCount()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> target = new(64, 64);
        using DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, target, new DrawingOptions());

        int before = canvas.SaveCount;
        canvas.SaveLayer();
        canvas.Save();
        Assert.Equal(3, canvas.SaveCount);

        canvas.RestoreTo(before);
        Assert.Equal(before, canvas.SaveCount);
    }

    [Fact]
    public void SaveLayer_DrawAndRestore_CompositesLayerOntoTarget()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> target = new(64, 64);
        using (DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, target, new DrawingOptions()))
        {
            // Fill background white.
            canvas.Fill(new SolidBrush(Color.White));

            // SaveLayer with full opacity, draw red rectangle, then restore.
            canvas.SaveLayer();
            canvas.Fill(new SolidBrush(Color.Red), new RectanglePolygon(10, 10, 20, 20));
            canvas.Restore();
        }

        // The red rectangle should be composited onto the white background.
        Rgba32 center = target[20, 20];
        Assert.Equal(new Rgba32(255, 0, 0, 255), center);

        // Outside the filled region should remain white.
        Rgba32 corner = target[0, 0];
        Assert.Equal(new Rgba32(255, 255, 255, 255), corner);
    }

    [Fact]
    public void SaveLayer_WithHalfOpacity_CompositesWithBlend()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> target = new(64, 64);
        using (DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, target, new DrawingOptions()))
        {
            // Fill background white.
            canvas.Fill(new SolidBrush(Color.White));

            // SaveLayer with 50% opacity, draw red rectangle, then restore.
            canvas.SaveLayer(new GraphicsOptions { BlendPercentage = 0.5f });
            canvas.Fill(new SolidBrush(Color.Red), new RectanglePolygon(10, 10, 20, 20));
            canvas.Restore();
        }

        // The red should be blended at ~50% onto white, giving approximately (255, 128, 128).
        Rgba32 center = target[20, 20];
        Assert.InRange(center.R, 120, 255);
        Assert.InRange(center.G, 100, 140);
        Assert.InRange(center.B, 100, 140);
    }

    [Fact]
    public void SaveLayer_Dispose_CompositesActiveLayer()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> target = new(64, 64);

        // Create canvas, push a layer, draw, and dispose without explicit Restore.
        using (DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, target, new DrawingOptions()))
        {
            canvas.Fill(new SolidBrush(Color.White));
            canvas.SaveLayer();
            canvas.Fill(new SolidBrush(Color.Blue), new RectanglePolygon(0, 0, 32, 32));

            // Dispose should composite the layer.
        }

        // After dispose, the blue fill should be visible.
        Rgba32 pixel = target[16, 16];
        Assert.Equal(new Rgba32(0, 0, 255, 255), pixel);
    }

    [Fact]
    public void SaveLayer_Dispose_UsesStoredLayerOptions()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> restoredTarget = new(64, 64);
        using Image<Rgba32> disposedTarget = new(64, 64);

        using (DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, restoredTarget, new DrawingOptions()))
        {
            canvas.Fill(new SolidBrush(Color.White));
            canvas.SaveLayer(new GraphicsOptions { BlendPercentage = 0.5f });
            canvas.Fill(new SolidBrush(Color.Blue), new RectanglePolygon(0, 0, 32, 32));
            canvas.Restore();
        }

        using (DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, disposedTarget, new DrawingOptions()))
        {
            canvas.Fill(new SolidBrush(Color.White));
            canvas.SaveLayer(new GraphicsOptions { BlendPercentage = 0.5f });
            canvas.Fill(new SolidBrush(Color.Blue), new RectanglePolygon(0, 0, 32, 32));
        }

        ImageComparer.Exact.VerifySimilarity(restoredTarget, disposedTarget);
    }

    [Fact]
    public void SaveLayer_NestedLayers_CompositeCorrectly()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> target = new(64, 64);
        using (DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, target, new DrawingOptions()))
        {
            canvas.Fill(new SolidBrush(Color.White));

            // Outer layer.
            canvas.SaveLayer();
            canvas.Fill(new SolidBrush(Color.Red), new RectanglePolygon(0, 0, 64, 64));

            // Inner layer.
            canvas.SaveLayer();
            canvas.Fill(new SolidBrush(Color.Blue), new RectanglePolygon(16, 16, 32, 32));
            canvas.Restore(); // Closes blue onto red.

            canvas.Restore(); // Closes red+blue onto white.
        }

        // Center should be blue (inner layer overwrites outer).
        Rgba32 center = target[32, 32];
        Assert.Equal(new Rgba32(0, 0, 255, 255), center);

        // Corner should be red (outer layer only).
        Rgba32 corner = target[5, 5];
        Assert.Equal(new Rgba32(255, 0, 0, 255), corner);
    }

    [Fact]
    public void SaveLayer_MixedSaveAndSaveLayer_WorksCorrectly()
    {
        TestImageProvider<Rgba32> provider = TestImageProvider<Rgba32>.Blank(1, 1);
        using Image<Rgba32> target = new(64, 64);
        using (DrawingCanvas<Rgba32> canvas = CreateCanvas(provider, target, new DrawingOptions()))
        {
            canvas.Fill(new SolidBrush(Color.White));

            canvas.Save();              // SaveCount = 2 (plain save)
            canvas.SaveLayer();         // SaveCount = 3 (layer)
            canvas.Save();              // SaveCount = 4 (plain save)
            Assert.Equal(4, canvas.SaveCount);

            canvas.Fill(new SolidBrush(Color.Green), new RectanglePolygon(0, 0, 64, 64));

            // RestoreTo(1) should pop all states including the layer.
            canvas.RestoreTo(1);
            Assert.Equal(1, canvas.SaveCount);
        }

        Rgba32 pixel = target[32, 32];
        Assert.Equal(new Rgba32(0, 128, 0, 255), pixel);
    }

    [Theory]
    [WithBlankImage(120, 120, PixelTypes.Rgba32)]
    public void SaveLayer_Apply_ProcessesLayerTarget<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> target = provider.GetImage();
        using (DrawingCanvas<TPixel> canvas = CreateCanvas(provider, target, new DrawingOptions()))
        {
            canvas.Fill(Brushes.Solid(Color.White));

            canvas.SaveLayer(new GraphicsOptions(), new Rectangle(20, 20, 80, 80));
            canvas.Fill(Brushes.Solid(Color.Red), new Rectangle(20, 20, 80, 80));
            canvas.Fill(Brushes.Solid(Color.Blue), new Rectangle(42, 42, 24, 24));
            canvas.Apply(new Rectangle(20, 20, 80, 80), x => x.Invert());
            canvas.Restore();
        }

        target.DebugSave(provider, appendSourceFileOrDescription: false);

        Assert.Equal(Color.Cyan.ToPixel<TPixel>(), target[24, 24]);
        Assert.Equal(Color.Yellow.ToPixel<TPixel>(), target[48, 48]);
        Assert.Equal(Color.White.ToPixel<TPixel>(), target[8, 8]);
    }

    [Theory]
    [WithBlankImage(120, 120, PixelTypes.Rgba32)]
    public void SaveLayer_Apply_RespectsLayerBounds<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> target = provider.GetImage();
        using (DrawingCanvas<TPixel> canvas = CreateCanvas(provider, target, new DrawingOptions()))
        {
            canvas.Fill(Brushes.Solid(Color.White));

            canvas.SaveLayer(new GraphicsOptions(), new Rectangle(30, 30, 50, 50));
            canvas.Fill(Brushes.Solid(Color.Red), new Rectangle(0, 0, 120, 120));
            canvas.Apply(new Rectangle(0, 0, 120, 120), x => x.Invert());
            canvas.Restore();
        }

        target.DebugSave(provider, appendSourceFileOrDescription: false);

        Assert.Equal(Color.Cyan.ToPixel<TPixel>(), target[34, 34]);
        Assert.Equal(Color.White.ToPixel<TPixel>(), target[24, 24]);
        Assert.Equal(Color.White.ToPixel<TPixel>(), target[84, 84]);
    }

    [Theory]
    [WithBlankImage(120, 120, PixelTypes.Rgba32)]
    public void SaveLayer_Apply_ProcessesNestedLayer<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> target = provider.GetImage();
        using (DrawingCanvas<TPixel> canvas = CreateCanvas(provider, target, new DrawingOptions()))
        {
            canvas.Fill(Brushes.Solid(Color.White));

            canvas.SaveLayer();
            canvas.Fill(Brushes.Solid(Color.Red), new Rectangle(0, 0, 120, 120));

            canvas.SaveLayer(new GraphicsOptions(), new Rectangle(30, 30, 50, 50));
            canvas.Fill(Brushes.Solid(Color.Blue), new Rectangle(30, 30, 50, 50));
            canvas.Apply(new Rectangle(30, 30, 50, 50), x => x.Invert());
            canvas.Restore();

            canvas.Restore();
        }

        target.DebugSave(provider, appendSourceFileOrDescription: false);

        Assert.Equal(Color.Red.ToPixel<TPixel>(), target[20, 20]);
        Assert.Equal(Color.Yellow.ToPixel<TPixel>(), target[40, 40]);
        Assert.Equal(Color.Red.ToPixel<TPixel>(), target[100, 100]);
    }

    [Theory]
    [WithBlankImage(120, 120, PixelTypes.Rgba32)]
    public void SaveLayer_Apply_CompositesLayerOpacityAfterProcessing<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> target = provider.GetImage();
        using (DrawingCanvas<TPixel> canvas = CreateCanvas(provider, target, new DrawingOptions()))
        {
            canvas.Fill(Brushes.Solid(Color.White));

            canvas.SaveLayer(new GraphicsOptions { BlendPercentage = 0.5F }, new Rectangle(20, 20, 80, 80));
            canvas.Fill(Brushes.Solid(Color.Red), new Rectangle(20, 20, 80, 80));
            canvas.Apply(new Rectangle(20, 20, 80, 80), x => x.Invert());
            canvas.Restore();
        }

        target.DebugSave(provider, appendSourceFileOrDescription: false);

        Rgba32 blended = target[40, 40].ToRgba32();
        Assert.InRange(blended.R, 126, 129);
        Assert.Equal(255, blended.G);
        Assert.Equal(255, blended.B);
        Assert.Equal(255, blended.A);
    }

    [Theory]
    [WithSolidFilledImages(240, 160, nameof(Color.White), PixelTypes.Rgba32)]
    public void SaveLayer_BlurEffect_OutputReachesBeyondContentBounds<TPixel>(TestImageProvider<TPixel> provider)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        using Image<TPixel> target = provider.GetImage();

        // The box-shadow pattern: a blur effect layer whose bounds equal the shadow geometry
        // exactly, relying on the canvas to expand the effect region by the blur's reach.
        Rectangle content = new(60, 40, 120, 80);
        using (DrawingCanvas<TPixel> canvas = CreateCanvas(provider, target, new DrawingOptions()))
        {
            canvas.Clear(Brushes.Solid(Color.White));
            canvas.SaveLayer(new GraphicsOptions(), content, new BlurLayerEffect(6F));
            canvas.Fill(Brushes.Solid(Color.Black), new RectanglePolygon((RectangleF)content));
            canvas.Restore();
        }

        target.DebugSave(provider, appendSourceFileOrDescription: false);

        // Blurred ink must spill outside the content rectangle, and the boundary column must
        // no longer be a hard edge: without reach expansion the output clamps to the content
        // bounds, leaving pure white one pixel outside and pure black one pixel inside.
        Rgba32 outside = target[content.Right + 4, content.Top + (content.Height / 2)].ToRgba32();
        Assert.True(outside.R < 250, $"Expected blurred ink beyond the content edge but found {outside}.");

        Rgba32 edge = target[content.Right - 1, content.Top + (content.Height / 2)].ToRgba32();
        Assert.True(edge.R > 5, $"Expected the content edge to feather but found {edge}.");
    }

    [Fact]
    public void SaveLayer_DeeplyNestedSmallLayersOnAWideTarget_TakeMemoryOfTheLayersOnly()
    {
        // 300 nested layers of 12 x 12 pixels on a target of 8192 pixels in width. A layer band buffer of the width of
        // the target for every nesting level would take 300 x 8192 x 16 pixels, 157 MB, on each worker.
        Configuration configuration = Configuration.Default.Clone();
        configuration.MaxDegreeOfParallelism = 1;
        configuration.MemoryAllocator = MemoryAllocator.Create(new MemoryAllocatorOptions { AccumulativeAllocationLimitMegabytes = 64 });

        using Image<Rgba32> image = new(configuration, 8192, 32);
        using (DrawingCanvas canvas = image.Frames.RootFrame.CreateCanvas(configuration, new DrawingOptions()))
        {
            for (int i = 0; i < 300; i++)
            {
                _ = canvas.SaveLayer(new GraphicsOptions { BlendPercentage = 0.99F }, new Rectangle(4, 4, 12, 12));
                canvas.Fill(Brushes.Solid(Color.Red), new RectanglePolygon(5, 5, 8, 8));
            }

            canvas.RestoreTo(1);
        }

        // Every layer composites at 99%, so the innermost fill arrives slightly translucent.
        Rgba32 inside = image[8, 8];
        Assert.Equal((255, 0, 0), (inside.R, inside.G, inside.B));
        Assert.InRange(inside.A, 200, 255);
        Assert.Equal(default, image[20, 20]);
    }
}
