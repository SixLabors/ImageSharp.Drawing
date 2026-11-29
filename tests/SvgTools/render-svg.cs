// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

// Renders SVG files to PNG files in headless Chromium through Playwright.
// The output is the independent oracle for SVG render tests. See README.md.
#:package Microsoft.Playwright@1.63.0
#:property ImplicitUsings=disable
#:property IsTestProject=false
#:property PublishAot=false

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Playwright;

// A file-based app is named after its command, which is not a valid type name.
#pragma warning disable SA1649

/// <summary>
/// The command line tool. It renders SVG files to PNG files with one Chromium instance.
/// </summary>
internal static class RenderSvg
{
    /// <summary>
    /// The usage text.
    /// </summary>
    private static readonly string Usage = """
        Usage:
          dotnet run tests/SvgTools/render-svg.cs -- [size options] <input.svg> <output.png>
          dotnet run tests/SvgTools/render-svg.cs -- [size options] --out-dir <dir> <input.svg>...

        Size options (all optional):
          --width <px>          Output width. Without --height, the height keeps the aspect ratio.
          --height <px>         Output height. Without --width, the width keeps the aspect ratio.
          --long-edge <px>      Scale the intrinsic size so that its longer side is this length.
          --view-box "<x y w h>" Use this viewBox instead of the one in the file.

        Font options (all optional):
          --font-dir <dir>      Render with the fonts of this directory only. Repeat for more directories.
          --generic-family <generic>=<family>
                                Map a CSS generic family (serif, sans-serif, monospace, cursive, fantasy) to a family.
          --resvg-fonts <dir>   --font-dir <dir> with the generic families of the resvg test harness.

        Setup:
          --install-browser     Download the Chromium build of Playwright for .NET, then exit.

        Without size options the output has the intrinsic size of the document.
        """.ReplaceLineEndings("\n");

    /// <summary>
    /// The page that shows the SVG document as an image.
    /// </summary>
    private const string PageHtml =
        "<!doctype html><html><head><style>html,body{margin:0;padding:0;background:transparent;overflow:hidden}" +
        "img{display:block}</style></head><body><img id=\"image\" alt=\"\"></body></html>";

    /// <summary>
    /// The CSS generic families, in the order in which the fontconfig configuration lists them.
    /// </summary>
    private static readonly string[] GenericNames = ["serif", "sans-serif", "monospace", "cursive", "fantasy"];

    /// <summary>
    /// The function that runs in the page. It parses the SVG, fixes the output size, and loads it into the image element.
    /// The document is rendered as an image, as with an HTML &lt;img&gt; element: scripts do not run and
    /// external resources do not load, which matches the default security model of the renderer.
    /// It takes <c>{ base64, options }</c>, the SVG bytes and the size options, and returns the output size and the
    /// intrinsic size, or an error message.
    /// </summary>
    /// <remarks>
    /// This is the JavaScript of the earlier Node.js tool, unchanged: its behaviour defines the oracle.
    /// </remarks>
    private const string PrepareInPage = """
    async function prepareInPage({ base64, options }) {
        const bytes = Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));

        // An XML document request honors the encoding declaration of the file, unlike a text decode.
        const sourceUrl = URL.createObjectURL(new Blob([bytes], { type: 'image/svg+xml' }));
        const doc = await new Promise((resolve, reject) => {
            const request = new XMLHttpRequest();
            request.open('GET', sourceUrl);
            request.responseType = 'document';
            request.overrideMimeType('image/svg+xml');
            request.onload = () => resolve(request.responseXML);
            request.onerror = () => reject(new Error('cannot read the SVG bytes'));
            request.send();
        });
        URL.revokeObjectURL(sourceUrl);

        if (!doc || doc.getElementsByTagName('parsererror').length > 0) {
            return { error: 'XML parse error' };
        }

        const root = doc.documentElement;
        if (root.localName !== 'svg' || root.namespaceURI !== 'http://www.w3.org/2000/svg') {
            return { error: 'the root element is not an SVG svg element' };
        }

        // Absolute lengths in CSS pixels. em and ex use the initial font size of 16px.
        const units = { '': 1, px: 1, in: 96, cm: 96 / 2.54, mm: 96 / 25.4, pt: 96 / 72, pc: 16, em: 16, ex: 8 };
        const length = (value) => {
            const match = /^\s*([+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?)\s*([a-z]*)\s*$/i.exec(value || '');
            if (!match || !(match[2].toLowerCase() in units)) {
                return 0;
            }

            const n = parseFloat(match[1]) * units[match[2].toLowerCase()];
            return n > 0 ? n : 0;
        };

        const parseViewBox = (value) => {
            const parts = (value || '').trim().split(/[\s,]+/).map(Number);
            return parts.length === 4 && parts.every(Number.isFinite) && parts[2] > 0 && parts[3] > 0 ? parts : null;
        };

        const viewBox = options.viewBox !== null ? parseViewBox(options.viewBox) : parseViewBox(root.getAttribute('viewBox'));
        if (options.viewBox !== null && !viewBox) {
            return { error: `invalid --view-box value "${options.viewBox}"` };
        }

        // Intrinsic size: absolute width and height; a missing side follows the viewBox aspect ratio;
        // without a viewBox the browser fallback of 300 x 150 applies.
        let w = length(root.getAttribute('width'));
        let h = length(root.getAttribute('height'));
        if (viewBox) {
            if (!w && !h) {
                w = viewBox[2];
                h = viewBox[3];
            } else if (!w) {
                w = (h * viewBox[2]) / viewBox[3];
            } else if (!h) {
                h = (w * viewBox[3]) / viewBox[2];
            }
        } else {
            w = w || 300;
            h = h || 150;
        }

        let outW;
        let outH;
        if (options.longEdge) {
            const scale = options.longEdge / Math.max(w, h);
            outW = Math.round(w * scale);
            outH = Math.round(h * scale);
        } else if (options.width && options.height) {
            outW = options.width;
            outH = options.height;
        } else if (options.width) {
            outW = options.width;
            outH = Math.round((options.width * h) / w);
        } else if (options.height) {
            outH = options.height;
            outW = Math.round((options.height * w) / h);
        } else {
            outW = Math.round(w);
            outH = Math.round(h);
        }

        outW = Math.max(1, outW);
        outH = Math.max(1, outH);

        // Map the document viewport onto the output rectangle. A document without a viewBox gets the
        // viewBox "0 0 <intrinsic width> <intrinsic height>", so it scales like one that has it.
        // preserveAspectRatio stays as written in the file.
        root.setAttribute('viewBox', (viewBox || [0, 0, w, h]).join(' '));
        root.setAttribute('width', String(outW));
        root.setAttribute('height', String(outH));

        const svgText = new XMLSerializer().serializeToString(doc);
        const image = document.getElementById('image');
        image.style.width = `${outW}px`;
        image.style.height = `${outH}px`;
        image.src = URL.createObjectURL(new Blob([svgText], { type: 'image/svg+xml' }));

        try {
            await image.decode();
        } catch (e) {
            return { error: 'Chromium could not render the SVG as an image' };
        }

        return { width: outW, height: outH, intrinsicWidth: w, intrinsicHeight: h };
    }
    """;

    /// <summary>
    /// Runs the tool.
    /// </summary>
    /// <param name="args">The command line arguments.</param>
    /// <returns>0 when every file rendered, 1 on a usage error, 2 when a file did not render or on another error.</returns>
    private static async Task<int> Main(string[] args)
    {
        ConsoleText.UseUnixLines();
        try
        {
            return await Run(args);
        }
        catch (Exception exception)
        {
            // The JavaScript tool printed the error object, which is "Error: <message>" and a stack trace.
            Console.Error.WriteLine($"Error: {exception.Message}");
            return 2;
        }
    }

    /// <summary>
    /// Renders every job with one browser instance.
    /// </summary>
    /// <param name="args">The command line arguments.</param>
    /// <returns>The process exit code.</returns>
    private static async Task<int> Run(string[] args)
    {
        (Options options, List<Job> jobs) = ParseArgs(args);

        // sRGB output without a monitor color profile keeps the pixels independent of the machine. With --font-dir, Chromium
        // sees only the given fonts, through a fontconfig configuration of its own (see WriteFontConfig).
        BrowserTypeLaunchOptions launchOptions = new() { Args = ["--force-color-profile=srgb"] };
        string? fontConfigDir = null;
        if (options.FontDirs.Count > 0)
        {
            fontConfigDir = WriteFontConfig(options);
            Dictionary<string, string> environment = [];
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                environment[(string)entry.Key] = (string?)entry.Value ?? string.Empty;
            }

            environment["FONTCONFIG_FILE"] = Path.Combine(fontConfigDir, "fonts.conf");
            launchOptions.Env = environment;
        }

        using IPlaywright playwright = await Playwright.CreateAsync();
        IBrowser browser = await playwright.Chromium.LaunchAsync(launchOptions);
        int exitCode = 0;
        try
        {
            IBrowserContext context = await browser.NewContextAsync(new BrowserNewContextOptions
            {
                DeviceScaleFactor = 1,
                ViewportSize = new ViewportSize { Width = 100, Height = 100 },
            });
            IPage page = await context.NewPageAsync();

            Dictionary<string, object?> pageOptions = new()
            {
                ["width"] = options.Width,
                ["height"] = options.Height,
                ["longEdge"] = options.LongEdge,
                ["viewBox"] = options.ViewBox,
                ["fontDirs"] = options.FontDirs,
                ["genericFamilies"] = options.GenericFamilies,
            };

            foreach (Job job in jobs)
            {
                await page.SetContentAsync(PageHtml);

                string base64 = Convert.ToBase64String(File.ReadAllBytes(job.Input));
                JsonElement result = await page.EvaluateAsync<JsonElement>(
                    PrepareInPage,
                    new Dictionary<string, object?> { ["base64"] = base64, ["options"] = pageOptions });

                if (result.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.String && error.GetString()!.Length > 0)
                {
                    Console.Error.WriteLine($"{job.Input}: {error.GetString()}");
                    exitCode = 2;
                    continue;
                }

                double width = result.GetProperty("width").GetDouble();
                double height = result.GetProperty("height").GetDouble();
                double intrinsicWidth = result.GetProperty("intrinsicWidth").GetDouble();
                double intrinsicHeight = result.GetProperty("intrinsicHeight").GetDouble();

                await page.SetViewportSizeAsync((int)width, (int)height);
                await page.ScreenshotAsync(new PageScreenshotOptions
                {
                    Path = job.Output,
                    OmitBackground = true,
                    Clip = new Clip { X = 0, Y = 0, Width = (float)width, Height = (float)height },
                });

                // The intrinsic size prints as +value.toFixed(3) did in JavaScript: three decimals, without trailing zeros.
                string intrinsic = $"{Fixed3(intrinsicWidth)}x{Fixed3(intrinsicHeight)}";
                Console.WriteLine($"{job.Input} -> {job.Output} ({JsNumber.ToString(width)}x{JsNumber.ToString(height)}, intrinsic {intrinsic})");
            }
        }
        finally
        {
            await browser.CloseAsync();
            if (fontConfigDir is not null)
            {
                Directory.Delete(fontConfigDir, true);
            }
        }

        return exitCode;
    }

    /// <summary>
    /// Formats a number as JavaScript <c>+value.toFixed(3)</c> does when it is printed.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The value rounded to three decimals, without trailing zeros.</returns>
    private static string Fixed3(double value)
        => JsNumber.ToString(double.Parse(JsNumber.ToFixed(value, 3), CultureInfo.InvariantCulture));

    /// <summary>
    /// Parses the command line. A usage error ends the process with exit code 1.
    /// </summary>
    /// <param name="args">The command line arguments.</param>
    /// <returns>The options and the files to render.</returns>
    private static (Options Options, List<Job> Jobs) ParseArgs(string[] args)
    {
        Options options = new();
        List<string> files = [];
        string? outDir = null;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--width":
                    options.Width = PositiveInt(arg, Next(args, ref i));
                    break;
                case "--height":
                    options.Height = PositiveInt(arg, Next(args, ref i));
                    break;
                case "--long-edge":
                    options.LongEdge = PositiveInt(arg, Next(args, ref i));
                    break;
                case "--view-box":
                    options.ViewBox = Next(args, ref i);
                    break;
                case "--font-dir":
                    options.FontDirs.Add(Next(args, ref i));
                    break;
                case "--generic-family":
                {
                    string value = Next(args, ref i);
                    int separator = value.IndexOf('=', StringComparison.Ordinal);
                    if (separator <= 0 || separator == value.Length - 1)
                    {
                        Fail("--generic-family needs <generic>=<family>");
                    }

                    SetGenericFamily(options, value[..separator], value[(separator + 1)..]);
                    break;
                }

                case "--resvg-fonts":
                    // The fonts of the resvg suite with the generic families of the resvg test harness.
                    options.FontDirs.Add(Next(args, ref i));
                    SetGenericFamily(options, "serif", "Noto Serif");
                    SetGenericFamily(options, "sans-serif", "Noto Sans");
                    SetGenericFamily(options, "cursive", "Yellowtail");
                    SetGenericFamily(options, "fantasy", "Sedgwick Ave Display");
                    SetGenericFamily(options, "monospace", "Noto Mono");
                    break;
                case "--out-dir":
                    outDir = Next(args, ref i);
                    break;
                case "--install-browser":
                    // Playwright for .NET carries its own driver, so the install needs no Node.js.
                    // It downloads the Chromium build that this package version uses.
                    Environment.Exit(Microsoft.Playwright.Program.Main(["install", "chromium"]));
                    break;
                case "-h":
                case "--help":
                    Console.WriteLine(Usage);
                    Environment.Exit(0);
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        Fail($"unknown option {arg}");
                    }

                    files.Add(arg);
                    break;
            }
        }

        if (options.LongEdge != 0 && (options.Width != 0 || options.Height != 0))
        {
            Fail("--long-edge cannot be combined with --width or --height");
        }

        List<Job> jobs = [];

        // An empty --out-dir value counts as no value, as in the JavaScript tool.
        if (!string.IsNullOrEmpty(outDir))
        {
            if (files.Count == 0)
            {
                Fail("no input files");
            }

            Directory.CreateDirectory(outDir);
            foreach (string input in files)
            {
                string name = NodePath.Basename(input);
                if (name.Length >= 4 && name.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) && IsAscii(name[^4..]))
                {
                    name = name[..^4];
                }

                jobs.Add(new Job(input, NodePath.Join(outDir, name + ".png")));
            }
        }
        else
        {
            if (files.Count != 2)
            {
                Fail("expected <input.svg> <output.png>, or --out-dir with input files");
            }

            jobs.Add(new Job(files[0], files[1]));
        }

        return (options, jobs);
    }

    /// <summary>
    /// Returns the value of the option at <paramref name="i"/> and moves <paramref name="i"/> to it.
    /// </summary>
    /// <param name="args">The command line arguments.</param>
    /// <param name="i">The index of the option.</param>
    /// <returns>The option value.</returns>
    private static string Next(string[] args, ref int i)
    {
        if (i + 1 >= args.Length)
        {
            Fail($"{args[i]} needs a value");
        }

        return args[++i];
    }

    /// <summary>
    /// Parses a positive integer option value with the rules of JavaScript <c>Number</c>.
    /// </summary>
    /// <param name="name">The option name, for the error message.</param>
    /// <param name="value">The option value.</param>
    /// <returns>The parsed value.</returns>
    private static double PositiveInt(string name, string value)
    {
        double n = JsNumber.Parse(value);
        if (!double.IsFinite(n) || Math.Floor(n) != n || n <= 0)
        {
            Fail($"{name} must be a positive integer");
        }

        return n;
    }

    /// <summary>
    /// Sets the family of a generic family name. A name that is set again keeps its place in the order.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <param name="generic">The generic family name.</param>
    /// <param name="family">The family name.</param>
    private static void SetGenericFamily(Options options, string generic, string family)
    {
        // The JavaScript tool stored the names as object properties; "__proto__" set the object prototype instead.
        if (generic == "__proto__")
        {
            return;
        }

        int index = options.GenericFamilies.FindIndex(pair => pair.Key == generic);
        if (index >= 0)
        {
            options.GenericFamilies[index] = new KeyValuePair<string, string>(generic, family);
        }
        else
        {
            options.GenericFamilies.Add(new KeyValuePair<string, string>(generic, family));
        }
    }

    /// <summary>
    /// Prints an error with the usage text and exits with code 1.
    /// </summary>
    /// <param name="message">The error message.</param>
    private static void Fail(string message)
    {
        Console.Error.WriteLine($"error: {message}\n\n{Usage}");
        Environment.Exit(1);
    }

    /// <summary>
    /// Returns whether every character of <paramref name="text"/> is ASCII.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> when the text is ASCII.</returns>
    /// <remarks>The case-insensitive match of the JavaScript tool, /\.svg$/i, matches ASCII letters only.</remarks>
    private static bool IsAscii(string text) => Ascii.IsValid(text);

    /// <summary>
    /// Writes a fontconfig configuration that offers Chromium only the fonts of the --font-dir directories, maps the CSS
    /// generic families as --generic-family says, and maps every other family name that no font has to the serif family,
    /// which is also what Chromium's default font (Times New Roman) becomes.
    /// </summary>
    /// <param name="options">The parsed options.</param>
    /// <returns>The temporary directory that holds fonts.conf and the font cache.</returns>
    private static string WriteFontConfig(Options options)
    {
        string dir = Directory.CreateTempSubdirectory("render-svg-fonts-").FullName;
        List<string> lines = ["<?xml version=\"1.0\"?>", "<!DOCTYPE fontconfig SYSTEM \"urn:fontconfig:fonts.dtd\">", "<fontconfig>"];
        foreach (string fontDir in options.FontDirs)
        {
            lines.Add($"  <dir>{Escape(Path.TrimEndingDirectorySeparator(Path.GetFullPath(fontDir)))}</dir>");
        }

        lines.Add($"  <cachedir>{Escape(Path.Combine(dir, "cache"))}</cachedir>");

        // The order of the JavaScript object { serif, sans-serif, monospace, cursive, fantasy, ...genericFamilies }:
        // names that are array indexes first in numeric order, then the five generic names, then the other names.
        List<KeyValuePair<string, string?>> generic = [];
        List<KeyValuePair<string, string>> indexNames = options.GenericFamilies.FindAll(pair => IsArrayIndex(pair.Key));
        indexNames.Sort((x, y) => uint.Parse(x.Key, CultureInfo.InvariantCulture).CompareTo(uint.Parse(y.Key, CultureInfo.InvariantCulture)));
        foreach (KeyValuePair<string, string> pair in indexNames)
        {
            generic.Add(new KeyValuePair<string, string?>(pair.Key, pair.Value));
        }

        foreach (string name in GenericNames)
        {
            generic.Add(new KeyValuePair<string, string?>(name, options.GenericFamilies.Find(pair => pair.Key == name).Value));
        }

        foreach (KeyValuePair<string, string> pair in options.GenericFamilies)
        {
            if (!IsArrayIndex(pair.Key) && Array.IndexOf(GenericNames, pair.Key) < 0)
            {
                generic.Add(new KeyValuePair<string, string?>(pair.Key, pair.Value));
            }
        }

        foreach (KeyValuePair<string, string?> pair in generic)
        {
            if (!string.IsNullOrEmpty(pair.Value))
            {
                lines.Add($"  <alias binding=\"same\"><family>{Escape(pair.Key)}</family><prefer><family>{Escape(pair.Value)}</family></prefer></alias>");
            }
        }

        string? serif = options.GenericFamilies.Find(pair => pair.Key == "serif").Value;
        if (!string.IsNullOrEmpty(serif))
        {
            lines.Add($"  <alias binding=\"same\"><family>Times New Roman</family><prefer><family>{Escape(serif)}</family></prefer></alias>");
            lines.Add("  <match target=\"pattern\"><edit name=\"family\" mode=\"append_last\"><string>serif</string></edit></match>");
        }

        lines.Add("</fontconfig>");
        lines.Add(string.Empty);
        File.WriteAllText(Path.Combine(dir, "fonts.conf"), string.Join('\n', lines));
        return dir;
    }

    /// <summary>
    /// Escapes the XML markup characters of a text node.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The escaped text.</returns>
    private static string Escape(string text)
        => text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>
    /// Returns whether a property name is a JavaScript array index, which orders before the other names of an object.
    /// </summary>
    /// <param name="name">The property name.</param>
    /// <returns><see langword="true"/> for the canonical decimal text of an integer from 0 to 2^32 - 2.</returns>
    private static bool IsArrayIndex(string name)
        => uint.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out uint value)
            && value != uint.MaxValue
            && value.ToString(CultureInfo.InvariantCulture) == name;

    /// <summary>
    /// The parsed options.
    /// </summary>
    private sealed class Options
    {
        /// <summary>
        /// Gets or sets the output width, or 0.
        /// </summary>
        public double Width { get; set; }

        /// <summary>
        /// Gets or sets the output height, or 0.
        /// </summary>
        public double Height { get; set; }

        /// <summary>
        /// Gets or sets the length of the longer output side, or 0.
        /// </summary>
        public double LongEdge { get; set; }

        /// <summary>
        /// Gets or sets the viewBox that replaces the one of the file, or <see langword="null"/>.
        /// </summary>
        public string? ViewBox { get; set; }

        /// <summary>
        /// Gets the font directories.
        /// </summary>
        public List<string> FontDirs { get; } = [];

        /// <summary>
        /// Gets the generic family mappings, in the order in which they were first set.
        /// </summary>
        public List<KeyValuePair<string, string>> GenericFamilies { get; } = [];
    }

    /// <summary>
    /// One file to render.
    /// </summary>
    private sealed class Job
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="Job"/> class.
        /// </summary>
        /// <param name="input">The SVG file.</param>
        /// <param name="output">The PNG file.</param>
        public Job(string input, string output)
        {
            this.Input = input;
            this.Output = output;
        }

        /// <summary>
        /// Gets the SVG file.
        /// </summary>
        public string Input { get; }

        /// <summary>
        /// Gets the PNG file.
        /// </summary>
        public string Output { get; }
    }
}

/// <summary>
/// The POSIX path functions of Node.js that build the output names, so that the printed paths stay equal.
/// </summary>
internal static class NodePath
{
    /// <summary>
    /// Returns the last part of a path, as Node.js <c>path.basename(path)</c> does.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The part after the last '/', with trailing '/' characters ignored.</returns>
    public static string Basename(string path)
    {
        int end = path.Length;
        while (end > 0 && path[end - 1] == '/')
        {
            end--;
        }

        int start = path.LastIndexOf('/', Math.Max(0, end - 1)) + 1;
        return end == 0 ? string.Empty : path[start..end];
    }

    /// <summary>
    /// Joins two paths and normalizes the result, as Node.js <c>path.join(first, second)</c> does.
    /// </summary>
    /// <param name="first">The first path, not empty.</param>
    /// <param name="second">The second path, not empty.</param>
    /// <returns>The normalized path.</returns>
    public static string Join(string first, string second) => Normalize(first + "/" + second);

    /// <summary>
    /// Normalizes a path as Node.js <c>path.normalize</c> does: it removes empty and '.' segments and resolves '..'
    /// segments, and keeps a leading and a trailing '/'.
    /// </summary>
    /// <param name="path">The path, not empty.</param>
    /// <returns>The normalized path.</returns>
    private static string Normalize(string path)
    {
        bool isAbsolute = path[0] == '/';
        bool trailingSeparator = path[^1] == '/';
        List<string> segments = [];
        foreach (string segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count > 0 && segments[^1] != "..")
                {
                    segments.RemoveAt(segments.Count - 1);
                }
                else if (!isAbsolute)
                {
                    segments.Add(segment);
                }

                continue;
            }

            segments.Add(segment);
        }

        string result = string.Join('/', segments);
        if (result.Length == 0)
        {
            return isAbsolute ? "/" : trailingSeparator ? "./" : ".";
        }

        if (trailingSeparator)
        {
            result += "/";
        }

        return isAbsolute ? "/" + result : result;
    }
}

/// <summary>
/// The JavaScript number conversions of the JavaScript tool, so that the parsed options and the printed text stay equal.
/// </summary>
internal static class JsNumber
{
    /// <summary>
    /// Converts a string to a number as JavaScript <c>Number(text)</c> does.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The number, or <see cref="double.NaN"/>.</returns>
    public static double Parse(string text)
    {
        int start = 0;
        int end = text.Length;
        while (start < end && IsWhiteSpace(text[start]))
        {
            start++;
        }

        while (end > start && IsWhiteSpace(text[end - 1]))
        {
            end--;
        }

        string value = text[start..end];
        if (value.Length == 0)
        {
            return 0;
        }

        // Binary, octal, and hexadecimal integers, without a sign.
        if (value.Length > 2 && value[0] == '0')
        {
            int radix = char.ToLowerInvariant(value[1]) switch
            {
                'b' => 2,
                'o' => 8,
                'x' => 16,
                _ => 0,
            };

            if (radix != 0)
            {
                double result = 0;
                for (int i = 2; i < value.Length; i++)
                {
                    int digit = HexDigit(value[i]);
                    if (digit < 0 || digit >= radix)
                    {
                        return double.NaN;
                    }

                    result = (result * radix) + digit;
                }

                return result;
            }
        }

        // A decimal literal: an optional sign, then Infinity, or digits with an optional fraction and exponent.
        int position = 0;
        bool negative = false;
        if (value[0] is '+' or '-')
        {
            negative = value[0] == '-';
            position = 1;
        }

        if (string.CompareOrdinal(value, position, "Infinity", 0, int.MaxValue) == 0)
        {
            return negative ? double.NegativeInfinity : double.PositiveInfinity;
        }

        int integerDigits = CountDigits(value, position);
        position += integerDigits;
        int fractionDigits = 0;
        if (position < value.Length && value[position] == '.')
        {
            position++;
            fractionDigits = CountDigits(value, position);
            position += fractionDigits;
        }

        if (integerDigits == 0 && fractionDigits == 0)
        {
            return double.NaN;
        }

        if (position < value.Length && value[position] is 'e' or 'E')
        {
            position++;
            if (position < value.Length && value[position] is '+' or '-')
            {
                position++;
            }

            int exponentDigits = CountDigits(value, position);
            if (exponentDigits == 0)
            {
                return double.NaN;
            }

            position += exponentDigits;
        }

        if (position != value.Length)
        {
            return double.NaN;
        }

        // The grammar above is a subset of what double.Parse accepts, and double.Parse rounds correctly.
        return double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Formats a number as JavaScript <c>String(value)</c> does.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The shortest text that reads back as the same number, in the JavaScript layout.</returns>
    public static string ToString(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (value == 0)
        {
            return "0";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "Infinity" : "-Infinity";
        }

        if (value < 0)
        {
            return "-" + ToString(-value);
        }

        // "R" gives the shortest round-trip digits. Split them into the digit string and the decimal exponent n,
        // so that value = 0.digits * 10^n, then lay them out with the rules of Number::toString.
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        int exponentIndex = text.IndexOf('E', StringComparison.Ordinal);
        string mantissa = exponentIndex < 0 ? text : text[..exponentIndex];
        int exponent = exponentIndex < 0 ? 0 : int.Parse(text[(exponentIndex + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        int point = mantissa.IndexOf('.', StringComparison.Ordinal);
        string digits = point < 0 ? mantissa : mantissa.Remove(point, 1);
        int n = (point < 0 ? mantissa.Length : point) + exponent;
        int leadingZeros = 0;
        while (digits[leadingZeros] == '0')
        {
            leadingZeros++;
        }

        digits = digits[leadingZeros..].TrimEnd('0');
        n -= leadingZeros;
        int k = digits.Length;

        if (k <= n && n <= 21)
        {
            return digits + new string('0', n - k);
        }

        if (n > 0 && n <= 21)
        {
            return digits[..n] + "." + digits[n..];
        }

        if (n > -6 && n <= 0)
        {
            return "0." + new string('0', -n) + digits;
        }

        int e = n - 1;
        string sign = e < 0 ? "-" : "+";
        string head = k == 1 ? digits : digits[..1] + "." + digits[1..];
        return head + "e" + sign + Math.Abs(e).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Formats a number as JavaScript <c>value.toFixed(fractionDigits)</c> does.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="fractionDigits">The number of digits after the decimal point.</param>
    /// <returns>The formatted text.</returns>
    public static string ToFixed(double value, int fractionDigits)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (Math.Abs(value) >= 1e21)
        {
            return ToString(value);
        }

        // .NET formats the exact binary value and rounds halves away from zero, which is the JavaScript rule
        // for the positive values of this tool. JavaScript prints negative zero without a sign.
        return (value == 0 ? 0 : value).ToString("F" + fractionDigits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Returns whether <paramref name="c"/> is white space or a line terminator for JavaScript <c>Number</c>.
    /// </summary>
    /// <param name="c">The character.</param>
    /// <returns><see langword="true"/> for the StrWhiteSpaceChar characters of ECMAScript.</returns>
    private static bool IsWhiteSpace(char c)
        => (int)c is 0x09 or 0x0A or 0x0B or 0x0C or 0x0D or 0x20 or 0xA0 or 0x1680 or (>= 0x2000 and <= 0x200A)
            or 0x2028 or 0x2029 or 0x202F or 0x205F or 0x3000 or 0xFEFF;

    /// <summary>
    /// Counts the ASCII digits at <paramref name="start"/>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The first index.</param>
    /// <returns>The number of consecutive digits.</returns>
    private static int CountDigits(string text, int start)
    {
        int i = start;
        while (i < text.Length && char.IsAsciiDigit(text[i]))
        {
            i++;
        }

        return i - start;
    }

    /// <summary>
    /// Returns the value of a hexadecimal digit.
    /// </summary>
    /// <param name="c">The character.</param>
    /// <returns>The digit value, or -1.</returns>
    private static int HexDigit(char c)
        => char.IsAsciiDigit(c) ? c - '0' : char.IsAsciiHexDigitLower(c) ? c - 'a' + 10 : char.IsAsciiHexDigitUpper(c) ? c - 'A' + 10 : -1;
}

/// <summary>
/// Sets up standard output and standard error as the JavaScript tool wrote them.
/// </summary>
internal static class ConsoleText
{
    /// <summary>
    /// Makes standard output and standard error write UTF-8 with "\n" line ends on every system, as Node.js does.
    /// </summary>
    public static void UseUnixLines()
    {
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true, NewLine = "\n" });
        Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true, NewLine = "\n" });
    }
}
