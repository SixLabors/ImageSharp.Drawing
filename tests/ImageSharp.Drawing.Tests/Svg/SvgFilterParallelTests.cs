// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

using System.Globalization;
using System.Numerics;
using System.Text;
using SixLabors.Fonts;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Drawing.Processing.Backends;
using SixLabors.ImageSharp.Drawing.Svg;
using SixLabors.ImageSharp.Drawing.Tests.TestUtilities.ImageComparison;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using IOPath = System.IO.Path;

namespace SixLabors.ImageSharp.Drawing.Tests.Svg;

/// <summary>
/// Tests the filtered elements that a draw computes at the same time before it records them
/// (<see cref="SvgFilterPrefetch"/>). The requirement is that a draw gives the same pixels on any number of threads, in
/// document order, and fails at the same element with the same error.
/// </summary>
public class SvgFilterParallelTests
{
    private const string SvgOpen = "<svg xmlns=\"http://www.w3.org/2000/svg\"";

    /// <summary>
    /// The font collection of the documents with text: Open Sans only.
    /// </summary>
    private static readonly Lazy<FontCollection> Fonts = new(() =>
    {
        FontCollection collection = new();
        _ = collection.Add(TestFontUtilities.GetPath("OpenSans-Regular.ttf"));
        return collection;
    });

    /// <summary>
    /// Gets the feature documents with filters and the filter documents of the benchmark corpus.
    /// </summary>
    public static TheoryData<string> FilterDocuments
    {
        get
        {
            TheoryData<string> data = [];
            foreach (string path in Directory.GetFiles(TestFile.GetInputFileFullPath("Svg/Features"), "*.svg").Order(StringComparer.Ordinal))
            {
                if (File.ReadAllText(path).Contains("filter", StringComparison.Ordinal))
                {
                    data.Add("Svg/Features/" + IOPath.GetFileName(path));
                }
            }

            data.Add(TestImages.Svg.FilterShadows);
            data.Add(TestImages.Svg.FilterChain);
            data.Add(TestImages.Svg.FilterBlur);
            return data;
        }
    }

    /// <summary>
    /// A draw on one thread, on two threads, and on the default number of threads gives the same pixels, at a small and
    /// a larger size. Documents with at least two small filtered elements take the parallel path on more than one
    /// thread, and never on one thread.
    /// </summary>
    /// <param name="path">The document, relative to the input images.</param>
    [Theory]
    [MemberData(nameof(FilterDocuments))]
    public void Draws_EqualOnOneTwoAndDefaultThreads(string path)
    {
        SvgDocument document = Load(path);
        foreach (int width in new[] { 200, 640 })
        {
            using Image<Rgba32> one = Draw(document, width, 1);
            using Image<Rgba32> two = Draw(document, width, 2);
            using Image<Rgba32> all = Draw(document, width, -1);
            ImageComparer.Exact.VerifySimilarity(one, two);
            ImageComparer.Exact.VerifySimilarity(one, all);
        }
    }

    /// <summary>
    /// The benchmark documents with many small filtered elements take the parallel path with more than one thread and
    /// not with one.
    /// </summary>
    [Fact]
    public void Prefetch_RunsOnlyWithMoreThanOneThread()
    {
        SvgDocument document = Load(TestImages.Svg.FilterShadows);
        Assert.True(IsPrefetched(document, 2));
        Assert.True(IsPrefetched(document, -1));
        Assert.False(IsPrefetched(document, 1));
        Assert.True(IsPrefetched(Load(TestImages.Svg.FilterChain), 2));

        // One large filtered element runs in the walk with the parallel bands of its primitives.
        Assert.False(IsPrefetched(Load(TestImages.Svg.FilterBlur), 2));
    }

    /// <summary>
    /// A document of many filtered elements of every kind drawn from several threads at once, each draw with the default
    /// number of threads, gives the pixels of a draw on one thread every time.
    /// </summary>
    [Fact]
    public void ConcurrentDraws_OfManyFilteredElements_EqualADrawOnOneThread()
    {
        SvgDocument document = SvgDocument.Parse(CreateManyFiltersDocument(160), new SvgLoadOptions { CacheScenes = false });
        using Image<Rgba32> expected = Draw(document, 480, 1);
        Image<Rgba32>[] actual = new Image<Rgba32>[12];
        try
        {
            Parallel.For(0, actual.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i => actual[i] = Draw(document, 480, -1));
            foreach (Image<Rgba32> image in actual)
            {
                ImageComparer.Exact.VerifySimilarity(expected, image);
            }
        }
        finally
        {
            foreach (Image<Rgba32> image in actual)
            {
                image?.Dispose();
            }
        }
    }

    /// <summary>
    /// When the content of one small filtered element exceeds the layer limit, the draw fails with the error of a draw on
    /// one thread, and the elements before it are recorded as on one thread.
    /// </summary>
    [Fact]
    public void ErrorOfOneElement_IsTheErrorOfADrawOnOneThread()
    {
        StringBuilder svg = new(SvgOpen + " width=\"200\" height=\"100\"><filter id=\"f\"><feOffset dx=\"1\"/></filter>");
        svg.Append("<g filter=\"url(#f)\"><rect x=\"5\" y=\"5\" width=\"20\" height=\"20\" fill=\"red\"/></g>");
        svg.Append("<g filter=\"url(#f)\"><g opacity=\"0.5\"><rect x=\"40\" y=\"5\" width=\"40\" height=\"40\" fill=\"blue\"/><rect x=\"50\" y=\"10\" width=\"40\" height=\"40\"/></g></g>");
        svg.Append("<g filter=\"url(#f)\"><rect x=\"120\" y=\"5\" width=\"20\" height=\"20\" fill=\"green\"/></g></svg>");
        SvgDocument document = SvgDocument.Parse(svg.ToString(), new SvgLoadOptions
        {
            CacheScenes = false,
            Limits = new SvgLimits { MaxLayerPixels = 100 },
        });

        InvalidImageContentException one = Assert.Throws<InvalidImageContentException>(() => Draw(document, 200, 1).Dispose());
        InvalidImageContentException many = Assert.Throws<InvalidImageContentException>(() => Draw(document, 200, -1).Dispose());
        Assert.Equal(one.Message, many.Message);
        Assert.True(IsPrefetched(document, 2));
    }

    /// <summary>
    /// Returns whether a draw of a document at 640 pixels computes filtered elements ahead of the walk.
    /// </summary>
    private static bool IsPrefetched(SvgDocument document, int threads)
    {
        Configuration configuration = Configuration.Default.Clone();
        configuration.MaxDegreeOfParallelism = threads;
        using Image<Rgba32> image = new(configuration, 640, 640);
        bool prefetched = false;
        image.Mutate(x => x.Paint(canvas =>
        {
            RectangleF destination = new(0, 0, 640, 640);
            using SvgFilterPrefetch prefetch = SvgFilterPrefetch.TryRun(
                canvas,
                document,
                document.CreateViewportTransform(destination),
                destination,
                canvas.GetActiveOptions().Transform);
            prefetched = prefetch is not null;
        }));

        return prefetched;
    }

    /// <summary>
    /// Creates a document with a grid of small filtered elements: drop shadows, blurs, color matrices, morphology, merges,
    /// turbulence, and lighting, some with group opacity and some nested.
    /// </summary>
    private static string CreateManyFiltersDocument(int count)
    {
        StringBuilder svg = new(SvgOpen + " width=\"480\" height=\"480\" viewBox=\"0 0 480 480\">");
        svg.Append("<defs>");
        svg.Append("<filter id=\"f0\"><feDropShadow dx=\"2\" dy=\"3\" stdDeviation=\"2\" flood-opacity=\"0.5\"/></filter>");
        svg.Append("<filter id=\"f1\"><feGaussianBlur stdDeviation=\"1.5\"/></filter>");
        svg.Append("<filter id=\"f2\"><feColorMatrix type=\"hueRotate\" values=\"90\"/></filter>");
        svg.Append("<filter id=\"f3\" x=\"-20%\" y=\"-20%\" width=\"140%\" height=\"140%\"><feMorphology operator=\"dilate\" radius=\"2\"/></filter>");
        svg.Append("<filter id=\"f4\"><feOffset dx=\"3\" result=\"o\"/><feMerge><feMergeNode in=\"o\"/><feMergeNode in=\"SourceGraphic\"/></feMerge></filter>");
        svg.Append("<filter id=\"f5\"><feTurbulence baseFrequency=\"0.2\" numOctaves=\"2\"/><feComposite in2=\"SourceAlpha\" operator=\"in\"/></filter>");
        svg.Append("<filter id=\"f6\"><feGaussianBlur in=\"SourceAlpha\" stdDeviation=\"2\" result=\"b\"/><feSpecularLighting in=\"b\" surfaceScale=\"3\" specularExponent=\"10\"><feDistantLight azimuth=\"45\" elevation=\"40\"/></feSpecularLighting><feComposite in2=\"SourceAlpha\" operator=\"in\"/></filter>");
        svg.Append("</defs>");
        for (int i = 0; i < count; i++)
        {
            float x = 6 + ((i % 16) * 29.5F);
            float y = 6 + ((i / 16) * 46.5F);
            string color = string.Create(CultureInfo.InvariantCulture, $"#{(i * 37) % 256:x2}{(i * 91) % 256:x2}{(i * 53) % 256:x2}");
            string shape = string.Create(CultureInfo.InvariantCulture, $"<rect x=\"{x}\" y=\"{y}\" width=\"20\" height=\"30\" rx=\"4\" fill=\"{color}\" stroke=\"#333\"/>");
            string opacity = (i % 5) == 0 ? " opacity=\"0.6\"" : string.Empty;
            svg.Append(string.Create(CultureInfo.InvariantCulture, $"<g filter=\"url(#f{i % 7})\"{opacity}>"));
            svg.Append(shape);
            if ((i % 9) == 0)
            {
                // A nested filtered element inside the content of a filtered element.
                svg.Append(string.Create(CultureInfo.InvariantCulture, $"<g filter=\"url(#f1)\"><circle cx=\"{x + 10}\" cy=\"{y + 15}\" r=\"6\" fill=\"white\"/></g>"));
            }

            svg.Append("</g>");
        }

        svg.Append("</svg>");
        return svg.ToString();
    }

    /// <summary>
    /// Loads a document without the scene cache, so that every draw records its commands.
    /// </summary>
    private static SvgDocument Load(string path)
        => SvgDocument.Load(
            TestFile.GetInputFileFullPath(path),
            new SvgLoadOptions
            {
                FontCollection = Fonts.Value,
                DefaultFontFamily = "Open Sans",
                ResourceBaseDirectory = IOPath.GetDirectoryName(TestFile.GetInputFileFullPath(path)),
                CacheScenes = false,
            });

    /// <summary>
    /// Draws a document into a transparent square image with a configuration of a degree of parallelism.
    /// </summary>
    private static Image<Rgba32> Draw(SvgDocument document, int width, int threads)
    {
        Configuration configuration = Configuration.Default.Clone();
        configuration.MaxDegreeOfParallelism = threads;
        Image<Rgba32> image = new(configuration, width, width);
        try
        {
            image.Mutate(x => x.Paint(canvas => canvas.DrawSvg(document, new RectangleF(0, 0, width, width))));
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }
}
