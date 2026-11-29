// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Globalization;
using System.Text;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Drawing.Svg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace SixLabors.ImageSharp.Drawing.Tests.Svg;

/// <summary>
/// Hostile documents for SVG filters, drawn at 1000 by 1000 pixels: each loads and draws within <see cref="SvgLimits"/>
/// or fails with <see cref="InvalidImageContentException"/>. Each case compares the time of a small and a large input
/// (<see cref="SvgGrowth"/>): where a limit or the visible area bounds the work, the large input costs about as much as
/// the small one; otherwise the cost grows linearly. The test output prints the measured times.
/// </summary>
[Collection(SvgSequentialCollection.Name)]
public class SvgFilterHostileDocumentTests
{
    private const int Size = 1000;

    private const string SvgOpen = "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"100\" height=\"100\">";

    private const string Square = "<rect x=\"20\" y=\"20\" width=\"60\" height=\"60\" fill=\"#1f77b4\" filter=\"url(#f)\"/>";

    private readonly ITestOutputHelper output;

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgFilterHostileDocumentTests"/> class.
    /// </summary>
    /// <param name="output">The test output.</param>
    public SvgFilterHostileDocumentTests(ITestOutputHelper output) => this.output = output;

    [Fact]
    public void HugeFilterRegion_CostsOnlyTheVisiblePixels()
    {
        static string Document(float extent)
            => SvgOpen + string.Create(CultureInfo.InvariantCulture, $"<filter id=\"f\" filterUnits=\"userSpaceOnUse\" x=\"{-extent}\" y=\"{-extent}\" width=\"{2 * extent}\" height=\"{2 * extent}\">")
            + "<feGaussianBlur stdDeviation=\"3\"/><feOffset dx=\"2\"/></filter>" + Square + "</svg>";

        TimeSpan small = this.MeasureWarm("region of 200 units", () => Assert.Equal(255, Draw(Document(100F)).A));
        TimeSpan large = this.Measure("region of 2e9 units", () => Assert.Equal(255, Draw(Document(1E9F)).A));
        SvgGrowth.AssertBounded(small, large);
    }

    [Fact]
    public void HugeStandardDeviation_IsCappedInFilterPixels()
    {
        // The blur limits the deviation to SvgFeGaussianBlur.MaxDeviation filter pixels, which bounds its reach: every
        // deviation above the cap costs the same. At 10 pixels per unit, 2,000 units are 20,000 pixels, above the cap.
        static string Document(string deviation)
            => SvgOpen + $"<filter id=\"f\" x=\"-1\" y=\"-1\" width=\"3\" height=\"3\"><feGaussianBlur stdDeviation=\"{deviation}\"/></filter>" + Square + "</svg>";

        TimeSpan small = this.MeasureWarm("stdDeviation 2000", () => Draw(Document("2000")));
        TimeSpan large = this.Measure("stdDeviation 1e30", () => Draw(Document("1e30")));
        SvgGrowth.AssertBounded(small, large);
    }

    [Fact]
    public void HugeMorphologyRadius_CostsNoMoreThanASmallOne()
    {
        static string Document(string radius)
            => SvgOpen + $"<filter id=\"f\" x=\"-1\" y=\"-1\" width=\"3\" height=\"3\"><feMorphology operator=\"dilate\" radius=\"{radius}\"/></filter>" + Square + "</svg>";

        TimeSpan small = this.MeasureWarm("radius 10", () => Draw(Document("10")));
        TimeSpan large = this.Measure("radius 1e30", () => Draw(Document("1e30")));
        SvgGrowth.AssertBounded(small, large);
    }

    [Fact]
    public void LargeConvolutionKernel_CostsInProportionToItsEntriesUpToTheLimit()
    {
        static string Document(int order)
        {
            string kernel = string.Join(' ', Enumerable.Repeat("1", order * order));
            return SvgOpen + $"<filter id=\"f\" x=\"-0.2\" y=\"-0.2\" width=\"1.4\" height=\"1.4\"><feConvolveMatrix order=\"{order}\" kernelMatrix=\"{kernel}\"/></filter>"
                + Square + "</svg>";
        }

        // 16 by 16 is the largest kernel that runs (SvgFeConvolveMatrix.MaxKernelEntries); a larger one gives
        // transparent black without work.
        TimeSpan small = this.MeasureWarm("4 by 4 kernel", () => Draw(Document(4)));
        TimeSpan large = this.Measure("16 by 16 kernel", () => Draw(Document(16)));
        SvgGrowth.AssertLinear(small, large, 16);

        TimeSpan above = this.Measure("100 by 100 kernel", () => Draw(Document(100)));
        SvgGrowth.AssertBounded(large, above);
    }

    [Fact]
    public void ManyOctaves_AreClamped()
    {
        static string Document(string octaves)
            => SvgOpen + $"<filter id=\"f\"><feTurbulence baseFrequency=\"0.05\" numOctaves=\"{octaves}\"/></filter>" + Square + "</svg>";

        TimeSpan small = this.MeasureWarm("9 octaves", () => Draw(Document("9")));
        TimeSpan large = this.Measure("1e9 octaves", () => Draw(Document("1000000000")));
        SvgGrowth.AssertBounded(small, large);
    }

    [Fact]
    public void HundredsOfPrimitives_CostLinearTime()
    {
        static string Document(int count)
        {
            StringBuilder filter = new(SvgOpen + "<filter id=\"f\" x=\"-0.5\" y=\"-0.5\" width=\"2\" height=\"2\">");
            for (int i = 0; i < count; i++)
            {
                filter.Append(i % 3 == 0 ? "<feOffset dx=\"0.1\"/>" : i % 3 == 1 ? "<feGaussianBlur stdDeviation=\"0.5\"/>" : "<feColorMatrix type=\"hueRotate\" values=\"5\"/>");
            }

            return filter.Append("</filter>").Append(Square).Append("</svg>").ToString();
        }

        // At 300 pixels: each primitive runs over the whole working area, so the cost is the number of primitives
        // times the area, and the area does not change what this case proves.
        TimeSpan small = this.MeasureWarm("40 primitives", () => Draw(Document(40), 300));
        TimeSpan large = this.Measure("400 primitives", () => Draw(Document(400), 300));
        SvgGrowth.AssertLinear(small, large, 10);
    }

    [Fact]
    public void LongFilterList_IsBoundedByTheEntryLimit()
    {
        // A list of 32 entries runs; a longer one is an error that draws nothing, without work.
        static string Document(int pairs)
            => SvgOpen + $"<rect x=\"20\" y=\"20\" width=\"60\" height=\"60\" fill=\"#1f77b4\" filter=\"{string.Concat(Enumerable.Repeat("blur(1px) hue-rotate(10deg) ", pairs))}\"/></svg>";

        TimeSpan small = this.MeasureWarm("a list of 4 entries", () => Draw(Document(2)));
        TimeSpan large = this.Measure("a list of 32 entries", () => Draw(Document(16)));
        SvgGrowth.AssertLinear(small, large, 8);

        TimeSpan above = this.Measure("a list of 20,000 entries", () => Draw(Document(10_000)));
        SvgGrowth.AssertBounded(large, above);
    }

    [Fact]
    public void DeeplyNestedFilters_FinishInBoundedTime()
    {
        // Each level blurs the result of the levels inside it. Past three levels each level gets half the pixel budget,
        // so a deep chain costs a few times one level, not the depth times the full budget.
        static string Document(int depth)
        {
            StringBuilder svg = new(SvgOpen + "<filter id=\"f\" x=\"-0.1\" y=\"-0.1\" width=\"1.2\" height=\"1.2\"><feGaussianBlur stdDeviation=\"0.5\"/></filter>");
            for (int i = 0; i < depth; i++)
            {
                svg.Append("<g filter=\"url(#f)\">");
            }

            svg.Append("<rect x=\"20\" y=\"20\" width=\"60\" height=\"60\" fill=\"#1f77b4\"/>");
            for (int i = 0; i < depth; i++)
            {
                svg.Append("</g>");
            }

            return svg.Append("</svg>").ToString();
        }

        int depth = new SvgLimits().MaxNestingDepth - 8;
        TimeSpan small = this.MeasureWarm($"{depth / 10} nested filters", () => Draw(Document(depth / 10)));
        TimeSpan large = this.Measure($"{depth} nested filters", () => Draw(Document(depth)));
        SvgGrowth.AssertLinear(small, large, 10);
    }

    [Fact]
    public void FeImageFanOut_StopsAtTheNodeLimit()
    {
        // Each level renders, through feImage, a group of four elements that use the filter of the next level, so the
        // content expands to 4^levels elements. The expansion counts against the node limit.
        static string Document(int levels)
        {
            StringBuilder svg = new(SvgOpen + "<defs><rect id=\"e0\" width=\"10\" height=\"10\" fill=\"#2ca02c\"/>");
            for (int i = 1; i <= levels; i++)
            {
                svg.Append(CultureInfo.InvariantCulture, $"<filter id=\"f{i}\" filterUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"100\" height=\"100\"><feImage href=\"#g{i - 1}\"/></filter>");
                svg.Append(CultureInfo.InvariantCulture, $"<g id=\"g{i}\">");
                for (int k = 0; k < 4; k++)
                {
                    svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{k * 20}\" width=\"10\" height=\"10\" filter=\"url(#f{i})\"/>");
                }

                svg.Append("</g>");
            }

            return svg.Append("<g id=\"g0\"><use xlink:href=\"#e0\"/></g></defs>")
                .Append(CultureInfo.InvariantCulture, $"<use xlink:href=\"#g{levels}\"/></svg>").ToString();
        }

        string ten = Document(10);
        string twenty = Document(20);
        TimeSpan small = this.MeasureWarm("4^10 elements through feImage", () => LoadAndDrawOrFail(ten));
        TimeSpan large = this.Measure("4^20 elements through feImage", () => LoadAndDrawOrFail(twenty));
        SvgGrowth.AssertBounded(small, large);
        Assert.Throws<InvalidImageContentException>(() => SvgDocument.Parse(twenty));
    }

    [Fact]
    public void HundredsOfSmallFilteredElements_CostLinearTime()
    {
        static string Document(int count)
        {
            StringBuilder svg = new(SvgOpen + "<filter id=\"f\" x=\"-0.5\" y=\"-0.5\" width=\"2\" height=\"2\"><feDropShadow dx=\"0.5\" dy=\"0.5\" stdDeviation=\"0.5\"/></filter>");
            for (int i = 0; i < count; i++)
            {
                svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{(i % 40) * 2.5F}\" y=\"{(i / 40 % 40) * 2.5F}\" width=\"1.5\" height=\"1.5\" fill=\"#d62728\" filter=\"url(#f)\"/>");
            }

            return svg.Append("</svg>").ToString();
        }

        TimeSpan small = this.MeasureWarm("160 filtered elements", () => Draw(Document(160)));
        TimeSpan large = this.Measure("1,600 filtered elements", () => Draw(Document(1_600)));
        SvgGrowth.AssertLinear(small, large, 10);
    }

    [Fact]
    public void LongMergeBeforeManyPrimitives_CostsLinearTime()
    {
        // The engine keeps one array for the inputs of the primitive that runs, as long as the longest input list. Each
        // primitive after a long feMerge must not pay for that length again.
        static string Document(int count)
        {
            StringBuilder svg = new(SvgOpen + "<filter id=\"f\"><feMerge>");
            _ = svg.Insert(svg.Length, "<feMergeNode in=\"SourceGraphic\"/>", count).Append("</feMerge>");
            return svg.Insert(svg.Length, "<feOffset/>", count).Append("</filter>").Append(Square).Append("</svg>").ToString();
        }

        TimeSpan small = this.MeasureWarm("20,000 merge nodes and 20,000 primitives", () => Draw(Document(20_000), 20));
        TimeSpan large = this.Measure("200,000 merge nodes and 200,000 primitives", () => Draw(Document(200_000), 20));
        SvgGrowth.AssertLinear(small, large, 10);
    }

    [Fact]
    public void HugeTransferTable_LoadsAndDraws()
    {
        // More than 2^31 / 255 values: the index of a value is a product that does not fit in 32 bits.
        StringBuilder svg = new(SvgOpen + "<filter id=\"f\" color-interpolation-filters=\"sRGB\"><feComponentTransfer><feFuncG type=\"discrete\" tableValues=\"0");
        _ = svg.Insert(svg.Length, " 1", 8_500_000).Append("\"/></feComponentTransfer></filter>").Append(Square).Append("</svg>");

        // The green of the square, 119 of 255, falls on a value of 1.
        Assert.Equal(new Rgba32(31, 255, 180, 255), Draw(svg.ToString(), 100));
    }

    [Theory]
    [InlineData("<feGaussianBlur in=\"a\" stdDeviation=\"0 5000\" x=\"0\" y=\"0\" width=\"4000\" height=\"200\"/>")]
    [InlineData("<feMorphology in=\"a\" operator=\"dilate\" radius=\"4000 8000\" x=\"0\" y=\"0\" width=\"4000\" height=\"200\"/>")]
    public void WideOutputOfATallInput_AllocatesNoBufferFarAboveThePixelLimit(string primitive)
    {
        // The output is 4000 by 200 pixels and its input, a flood one pixel wide, 1 by 16000: each is below the limit
        // of 1,000,000 pixels, and the width of the one times the height of the other is 64 times the limit. The image
        // between the two passes of the primitive must not have that size.
        const int Limit = 1_000_000;
        string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"4000\" height=\"200\">"
            + "<filter id=\"f\" filterUnits=\"userSpaceOnUse\" x=\"0\" y=\"-20000\" width=\"4000\" height=\"40000\">"
            + "<feFlood flood-color=\"red\" x=\"0\" y=\"-8000\" width=\"1\" height=\"16000\" result=\"a\"/>" + primitive + "</filter>"
            + "<rect width=\"100\" height=\"100\" filter=\"url(#f)\"/></svg>";

        SvgDocument document = SvgDocument.Parse(svg, new SvgLoadOptions { Limits = new SvgLimits { MaxFilterPixels = Limit } });
        long largest = MeasureAllocations(document, 4000, 200, 1, out _);

        // Two images of the limit: the running extrema of the morphology hold two values per pixel.
        Assert.InRange(largest, 1, 2L * 4 * Limit);
    }

    [Fact]
    public void MorphologyRadiusAboveTheImage_AllocatesNoMoreOnFourThreads()
    {
        // With a radius above the image height every output row reads every input row. Bands of output rows on four
        // threads must not each run the first pass, with its images, over all rows.
        string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1000\" height=\"1000\">"
            + "<filter id=\"f\" filterUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"1000\" height=\"1000\"><feMorphology operator=\"dilate\" radius=\"3000\"/></filter>"
            + "<rect x=\"450\" y=\"450\" width=\"100\" height=\"100\" filter=\"url(#f)\"/></svg>";

        SvgDocument document = SvgDocument.Parse(svg, new SvgLoadOptions { CacheScenes = false });
        _ = MeasureAllocations(document, 1000, 1000, 1, out long one);
        _ = MeasureAllocations(document, 1000, 1000, 4, out long four);
        this.output.WriteLine($"one thread: {one / 1024} KB; four threads: {four / 1024} KB");
        Assert.InRange(four, 1, (one * 3) / 2);
    }

    [Fact]
    public void ManyNamedResults_StayWithinTheTotalPixelLimit()
    {
        // Fifty floods of 256 x 256 pixels that one merge reads are all alive while the merge runs. The total counts them,
        // the output of the merge, and a converted copy of each input of the merge: (2 x 50 + 1) x 256 x 256 pixels. At
        // that limit the filter runs at full resolution; one pixel less and it runs at a lower resolution, within the
        // limit, and still draws the same flood.
        const int Size = 256;
        const int Count = 50;
        const long Limit = ((2L * Count) + 1) * Size * Size;
        StringBuilder svg = new("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"256\" height=\"256\">"
            + "<filter id=\"f\" x=\"0\" y=\"0\" width=\"1\" height=\"1\">");
        for (int i = 0; i < Count; i++)
        {
            svg.Append(CultureInfo.InvariantCulture, $"<feFlood flood-color=\"#c00\" flood-opacity=\"0.02\" result=\"r{i}\"/>");
        }

        svg.Append("<feMerge>");
        for (int i = 0; i < Count; i++)
        {
            svg.Append(CultureInfo.InvariantCulture, $"<feMergeNode in=\"r{i}\"/>");
        }

        svg.Append("</feMerge></filter><rect width=\"256\" height=\"256\" filter=\"url(#f)\"/></svg>");

        (int FullSize, long Peak, Rgba32 Center) Draw(long limit)
        {
            SvgDocument document = SvgDocument.Parse(
                svg.ToString(),
                new SvgLoadOptions { CacheScenes = false, Limits = new SvgLimits { MaxFilterTotalPixels = limit } });
            TestMemoryAllocator allocator = new();
            Configuration configuration = Configuration.Default.Clone();
            configuration.MemoryAllocator = allocator;
            using Image<Rgba32> image = new(configuration, 300, 300);
            image.Mutate(configuration, x => x.Paint(canvas => canvas.DrawSvg(document, PointF.Empty)));
            int fullSize = allocator.AllocationLog.Count(request => request.Length == Size * Size);
            return (fullSize, allocator.PeakLiveBytes, image[Size / 2, Size / 2]);
        }

        (int atLimitFullSize, long atLimitPeak, Rgba32 atLimitCenter) = Draw(Limit);
        (int overFullSize, long overPeak, Rgba32 overCenter) = Draw(Limit - 1);
        this.output.WriteLine($"at the limit: peak {atLimitPeak / 1024} KB; one pixel below: peak {overPeak / 1024} KB");

        Assert.True(atLimitFullSize >= Count + 1, $"{atLimitFullSize} images of full size");
        Assert.Equal(0, overFullSize);

        // 4 bytes per pixel of the limit, the image of 300 x 300 pixels, and 1 MB for the other buffers of the draw.
        Assert.InRange(overPeak, 1, (Limit * 4) + (300 * 300 * 4) + (1 << 20));
        Assert.Equal(atLimitCenter, overCenter);
    }

    [Fact]
    public void MergeOfOneInputManyTimes_ConvertsItOnce()
    {
        // The flood is in linearRGB and SourceGraphic in sRGB, so the merge converts SourceGraphic. Fifty nodes that
        // name it take one converted copy, not fifty.
        static SvgDocument Document(int count)
        {
            StringBuilder svg = new("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"500\" height=\"500\">"
                + "<filter id=\"f\" filterUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"500\" height=\"500\">"
                + "<feFlood flood-color=\"red\" flood-opacity=\"0.2\" result=\"a\"/><feMerge><feMergeNode in=\"a\"/>");
            _ = svg.Insert(svg.Length, "<feMergeNode in=\"SourceGraphic\"/>", count)
                .Append("</feMerge></filter><rect width=\"500\" height=\"500\" fill=\"blue\" fill-opacity=\"0.5\" filter=\"url(#f)\"/></svg>");
            return SvgDocument.Parse(svg.ToString(), new SvgLoadOptions { CacheScenes = false });
        }

        _ = MeasureAllocations(Document(2), 500, 500, 1, out long two);
        _ = MeasureAllocations(Document(50), 500, 500, 1, out long fifty);
        this.output.WriteLine($"2 nodes: {two / 1024} KB; 50 nodes: {fifty / 1024} KB");
        Assert.InRange(fifty, 1, (two * 3) / 2);
    }

    /// <summary>
    /// Draws a document with an allocator that records every buffer, and returns the size of the largest one.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="width">The width of the image.</param>
    /// <param name="height">The height of the image.</param>
    /// <param name="threads">The degree of parallelism of the draw.</param>
    /// <param name="total">Receives the sum of the sizes of all buffers of the draw, in bytes.</param>
    /// <returns>The size of the largest buffer in bytes.</returns>
    private static long MeasureAllocations(SvgDocument document, int width, int height, int threads, out long total)
    {
        TestMemoryAllocator allocator = new();
        Configuration configuration = Configuration.Default.Clone();
        configuration.MaxDegreeOfParallelism = threads;
        configuration.MemoryAllocator = allocator;
        using Image<Rgba32> image = new(configuration, width, height);
        image.Mutate(configuration, x => x.Paint(canvas => canvas.DrawSvg(document, new RectangleF(0, 0, width, height))));

        total = 0;
        long largest = 0;
        foreach (TestMemoryAllocator.AllocationRequest request in allocator.AllocationLog)
        {
            total += request.LengthInBytes;
            largest = Math.Max(largest, request.LengthInBytes);
        }

        return largest;
    }

    /// <summary>
    /// Loads and draws a document and returns the pixel at the center of the image, inside the square of most cases.
    /// </summary>
    /// <param name="svg">The document.</param>
    /// <param name="size">The width and height of the image.</param>
    /// <returns>The center pixel.</returns>
    private static Rgba32 Draw(string svg, int size = Size)
    {
        SvgDocument document = SvgDocument.Parse(svg);
        using Image<Rgba32> image = new(size, size);
        image.Mutate(x => x.Paint(canvas => canvas.DrawSvg(document, new RectangleF(0, 0, size, size))));
        return image[size / 2, size / 2];
    }

    /// <summary>
    /// Loads and draws a document that may exceed a limit of <see cref="SvgLimits"/>.
    /// </summary>
    /// <param name="svg">The document.</param>
    private static void LoadAndDrawOrFail(string svg)
    {
        try
        {
            Draw(svg);
        }
        catch (InvalidImageContentException)
        {
        }
    }

    private TimeSpan Measure(string name, Action action) => SvgGrowth.Measure(this.output, name, action);

    private TimeSpan MeasureWarm(string name, Action action) => SvgGrowth.MeasureWarm(this.output, name, action);
}
