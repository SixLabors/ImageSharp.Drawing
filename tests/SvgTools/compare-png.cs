// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

// Compares two PNG files and prints difference metrics. See README.md.
// The PNG reader and writer use System.IO.Compression only, so the tool does not depend on ImageSharp,
// which it is used to check.
#:property ImplicitUsings=disable
#:property IsTestProject=false

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

// A file-based app is named after its command, which is not a valid type name.
#pragma warning disable SA1649

/// <summary>
/// The command line tool. It compares two PNG files with the metric of <c>TolerantImageComparer</c>.
/// </summary>
internal static class ComparePng
{
    /// <summary>
    /// The usage text.
    /// </summary>
    private static readonly string Usage = """
        Usage:
          dotnet run tests/SvgTools/compare-png.cs -- [options] <expected.png> <actual.png>

        Options:
          --pixel-threshold <n>  Per-pixel Manhattan threshold in 8-bit units (default 0). A pixel counts
                                 as different, and adds to the total difference, only above it.
          --max-difference <p>   Exit with code 1 when the total difference is above <p> percent.
          --diff <out.png>       Write a difference image: red where pixels differ, gray elsewhere.
        """.ReplaceLineEndings("\n");

    /// <summary>
    /// Runs the tool.
    /// </summary>
    /// <param name="args">The command line arguments.</param>
    /// <returns>0 when compared, 1 above <c>--max-difference</c> or on a read error, 2 on a size mismatch, 3 on a usage error.</returns>
    private static int Main(string[] args)
    {
        ConsoleText.UseUnixLines();
        try
        {
            return Run(args);
        }
        catch (Exception exception)
        {
            // Node.js ended the JavaScript tool with exit code 1 on an uncaught error, for example a file that
            // cannot be read or a PNG file that the reader refuses, and printed "Error: <message>" with a stack
            // trace. This tool prints the message line without the stack trace.
            Console.Error.WriteLine($"Error: {exception.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Compares the two files of the command line and prints the metrics.
    /// </summary>
    /// <param name="args">The command line arguments.</param>
    /// <returns>The process exit code.</returns>
    private static int Run(string[] args)
    {
        Options options = ParseArgs(args);
        PngImage expected = Png.Read(options.Files[0]);
        PngImage actual = Png.Read(options.Files[1]);

        if (expected.Width != actual.Width || expected.Height != actual.Height)
        {
            Console.WriteLine($"size mismatch: expected {expected.Width}x{expected.Height}, actual {actual.Width}x{actual.Height}");
            return 2;
        }

        int pixelCount = expected.Width * expected.Height;
        byte[] a = expected.Data;
        byte[] b = actual.Data;
        byte[]? diffImage = options.Diff is not null ? new byte[pixelCount * 4] : null;

        long differentPixels = 0;
        long totalDifference = 0;
        int maxChannel = 0;
        double maxPremultiplied = 0;
        long[] channelSums = new long[4];

        for (int p = 0; p < pixelCount; p++)
        {
            int o = p * 4;
            int manhattan = 0;
            for (int c = 0; c < 4; c++)
            {
                int d = Math.Abs(a[o + c] - b[o + c]);
                channelSums[c] += d;
                manhattan += d;
                if (d > maxChannel)
                {
                    maxChannel = d;
                }
            }

            // Straight alpha makes the color of a nearly transparent pixel arbitrary. The premultiplied
            // difference shows the visible error: color times alpha, in 8-bit units.
            for (int c = 0; c < 3; c++)
            {
                double d = Math.Abs((a[o + c] * a[o + 3]) - (b[o + c] * b[o + 3])) / 255.0;
                if (d > maxPremultiplied)
                {
                    maxPremultiplied = d;
                }
            }

            bool counted = manhattan > options.PixelThreshold;
            if (counted)
            {
                differentPixels++;
                totalDifference += manhattan;
            }

            if (diffImage is not null)
            {
                // Red marks a counted difference. Elsewhere a light gray copy of the expected luminance.
                // The double arithmetic and its order are those of the JavaScript tool, so the gray levels are equal.
                if (counted)
                {
                    diffImage[o] = 255;
                    diffImage[o + 1] = 0;
                    diffImage[o + 2] = 0;
                }
                else
                {
                    double luma = JsNumber.Round((((0.299 * a[o]) + (0.587 * a[o + 1]) + (0.114 * a[o + 2])) * a[o + 3]) / 255);
                    byte gray = (byte)(255 - JsNumber.Round((255 - luma) * 0.3));
                    diffImage[o] = gray;
                    diffImage[o + 1] = gray;
                    diffImage[o + 2] = gray;
                }

                diffImage[o + 3] = 255;
            }
        }

        // The same normalization as TolerantImageComparer in the test project: the sum of the counted
        // per-pixel Manhattan distances divided by (pixel count * 4 channels * channel maximum).
        // The ratio does not depend on the bit depth, so the 8-bit sums give the same value as Rgba64.
        double normalized = totalDifference / ((double)pixelCount * 4 * 255);
        double percent = normalized * 100;

        string differentPercent = Fixed((differentPixels * 100.0) / pixelCount);
        string threshold = JsNumber.ToString(options.PixelThreshold);
        string meanR = Fixed(channelSums[0] / (double)pixelCount);
        string meanG = Fixed(channelSums[1] / (double)pixelCount);
        string meanB = Fixed(channelSums[2] / (double)pixelCount);
        string meanA = Fixed(channelSums[3] / (double)pixelCount);

        Console.WriteLine($"size                      {expected.Width}x{expected.Height}");
        Console.WriteLine($"different pixels          {differentPixels} ({differentPercent}%), per-pixel threshold {threshold}");
        Console.WriteLine($"total difference          {Fixed(percent)}% (TolerantImageComparer image threshold {JsNumber.ToExponential(normalized, 4)})");
        Console.WriteLine($"max channel difference    {maxChannel} (straight alpha), {JsNumber.ToString(JsNumber.Round(maxPremultiplied))} (premultiplied)");
        Console.WriteLine($"mean channel difference   R {meanR}  G {meanG}  B {meanB}  A {meanA}");

        if (diffImage is not null)
        {
            Png.Write(options.Diff!, expected.Width, expected.Height, diffImage);
            Console.WriteLine($"difference image          {options.Diff}");
        }

        if (options.MaxDifference is double maxDifference && percent > maxDifference)
        {
            Console.WriteLine($"FAIL: total difference {Fixed(percent)}% is above {JsNumber.ToString(maxDifference)}%");
            return 1;
        }

        return 0;
    }

    /// <summary>
    /// Formats a metric with four decimals.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The text of <c>value.toFixed(4)</c> in JavaScript.</returns>
    private static string Fixed(double value) => JsNumber.ToFixed(value, 4);

    /// <summary>
    /// Parses the command line. A usage error ends the process with exit code 3.
    /// </summary>
    /// <param name="args">The command line arguments.</param>
    /// <returns>The parsed options and the two file paths.</returns>
    private static Options ParseArgs(string[] args)
    {
        Options result = new();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--pixel-threshold":
                    result.PixelThreshold = JsNumber.Parse(Value(args, ref i));
                    break;
                case "--max-difference":
                    result.MaxDifference = JsNumber.Parse(Value(args, ref i));
                    break;
                case "--diff":
                    result.Diff = Value(args, ref i);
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

                    result.Files.Add(arg);
                    break;
            }
        }

        if (result.Files.Count != 2)
        {
            Fail("expected two PNG files");
        }

        // The negated comparisons also refuse NaN, as in the JavaScript tool.
        if (!(result.PixelThreshold >= 0) || (result.MaxDifference is double max && !(max >= 0)))
        {
            Fail("thresholds must be non-negative numbers");
        }

        return result;
    }

    /// <summary>
    /// Returns the value of the option at <paramref name="i"/> and moves <paramref name="i"/> to it.
    /// </summary>
    /// <param name="args">The command line arguments.</param>
    /// <param name="i">The index of the option.</param>
    /// <returns>The option value.</returns>
    private static string Value(string[] args, ref int i)
    {
        if (i + 1 >= args.Length)
        {
            Fail($"{args[i]} needs a value");
        }

        return args[++i];
    }

    /// <summary>
    /// Prints an error with the usage text and exits with code 3.
    /// </summary>
    /// <param name="message">The error message.</param>
    private static void Fail(string message)
    {
        Console.Error.WriteLine($"error: {message}\n\n{Usage}");
        Environment.Exit(3);
    }

    /// <summary>
    /// The parsed command line.
    /// </summary>
    private sealed class Options
    {
        /// <summary>
        /// Gets or sets the per-pixel Manhattan threshold in 8-bit units.
        /// </summary>
        public double PixelThreshold { get; set; }

        /// <summary>
        /// Gets or sets the total difference in percent above which the tool fails, or <see langword="null"/>.
        /// </summary>
        public double? MaxDifference { get; set; }

        /// <summary>
        /// Gets or sets the path of the difference image, or <see langword="null"/>.
        /// </summary>
        public string? Diff { get; set; }

        /// <summary>
        /// Gets the file paths of the command line.
        /// </summary>
        public List<string> Files { get; } = [];
    }
}

/// <summary>
/// A decoded image: straight-alpha RGBA, 4 bytes per pixel, row-major.
/// </summary>
internal sealed class PngImage
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PngImage"/> class.
    /// </summary>
    /// <param name="width">The image width.</param>
    /// <param name="height">The image height.</param>
    /// <param name="data">The RGBA pixels.</param>
    public PngImage(int width, int height, byte[] data)
    {
        this.Width = width;
        this.Height = height;
        this.Data = data;
    }

    /// <summary>
    /// Gets the image width.
    /// </summary>
    public int Width { get; }

    /// <summary>
    /// Gets the image height.
    /// </summary>
    public int Height { get; }

    /// <summary>
    /// Gets the RGBA pixels, 4 bytes per pixel, row-major.
    /// </summary>
    public byte[] Data { get; }
}

/// <summary>
/// A small PNG reader and writer. The reader converts every non-interlaced PNG to straight-alpha RGBA
/// with 8 bits per channel.
/// </summary>
internal static class Png
{
    /// <summary>
    /// The eight bytes that start every PNG file.
    /// </summary>
    private static readonly byte[] Signature = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];

    /// <summary>
    /// The CRC-32 table of the PNG specification (polynomial 0xEDB88320).
    /// </summary>
    private static readonly uint[] CrcTable = CreateCrcTable();

    /// <summary>
    /// Reads a PNG file.
    /// </summary>
    /// <param name="path">The file path.</param>
    /// <returns>The decoded image.</returns>
    /// <exception cref="InvalidDataException">The file is not a PNG file that the reader supports.</exception>
    public static PngImage Read(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        if (file.Length < 8 || !file.AsSpan(0, 8).SequenceEqual(Signature))
        {
            throw new InvalidDataException($"{path}: not a PNG file");
        }

        int width = 0;
        int height = 0;
        int bitDepth = 0;
        int colorType = 0;
        int interlace = 0;
        byte[]? palette = null;
        byte[]? transparency = null;
        MemoryStream idat = new();

        // The chunk loop of the JavaScript tool: CRC values are not checked, and a body that runs past the
        // end of the file is cut at the end of the file.
        long offset = 8;
        while (offset + 8 <= file.Length)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan((int)offset, 4));
            string type = Encoding.Latin1.GetString(file, (int)offset + 4, 4);
            int bodyStart = (int)offset + 8;
            int bodyEnd = (int)Math.Min(file.Length, bodyStart + (long)length);
            byte[] body = file[bodyStart..bodyEnd];
            offset += 12 + (long)length;

            if (type == "IHDR")
            {
                width = (int)BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(0, 4));
                height = (int)BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(4, 4));
                bitDepth = body[8];
                colorType = body[9];
                interlace = body[12];
            }
            else if (type == "PLTE")
            {
                palette = body;
            }
            else if (type == "tRNS")
            {
                transparency = body;
            }
            else if (type == "IDAT")
            {
                idat.Write(body);
            }
            else if (type == "IEND")
            {
                break;
            }
        }

        if (interlace != 0)
        {
            throw new InvalidDataException($"{path}: interlaced PNG files are not supported");
        }

        // Samples per pixel for each PNG color type.
        int channels = colorType switch
        {
            0 => 1,
            2 => 3,
            3 => 1,
            4 => 2,
            6 => 4,
            _ => throw new InvalidDataException($"{path}: unknown PNG color type {colorType}"),
        };

        int bitsPerPixel = channels * bitDepth;
        int stride = (int)Math.Ceiling((width * (double)bitsPerPixel) / 8);

        // Filters work on bytes. For bit depths below 8 the filter distance is one byte.
        int bytesPerPixel = Math.Max(1, bitsPerPixel >> 3);
        byte[] raw = Inflate(idat.ToArray());
        byte[] rows = new byte[stride * height];
        Unfilter(raw, rows, stride, height, bytesPerPixel);

        byte[] data = new byte[width * height * 4];
        int maxSample = (1 << bitDepth) - 1;
        Span<int> samples = stackalloc int[channels];

        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> row = rows.AsSpan(y * stride, stride);
            for (int x = 0; x < width; x++)
            {
                for (int c = 0; c < channels; c++)
                {
                    samples[c] = ReadSample(row, (x * channels) + c, bitDepth);
                }

                int o = ((y * width) + x) * 4;
                if (colorType == 3)
                {
                    // Palette index. tRNS holds one alpha value per palette entry; missing entries are opaque.
                    // An index past the end of the palette reads 0, as an undefined value does in the JavaScript tool.
                    if (palette is null)
                    {
                        throw new InvalidDataException($"{path}: the PNG file has no palette");
                    }

                    int index = samples[0];
                    data[o] = ByteAt(palette, index * 3);
                    data[o + 1] = ByteAt(palette, (index * 3) + 1);
                    data[o + 2] = ByteAt(palette, (index * 3) + 2);
                    data[o + 3] = transparency is not null && index < transparency.Length ? transparency[index] : (byte)255;
                    continue;
                }

                // Scale every sample to 8 bits. 16-bit samples keep the high byte after rounding.
                if (colorType is 0 or 4)
                {
                    byte gray = To8(samples[0], maxSample);
                    data[o] = gray;
                    data[o + 1] = gray;
                    data[o + 2] = gray;
                    data[o + 3] = colorType == 4 ? To8(samples[1], maxSample) : (byte)255;

                    // tRNS for grayscale names one fully transparent gray level.
                    if (colorType == 0 && transparency is not null && samples[0] == BinaryPrimitives.ReadUInt16BigEndian(transparency))
                    {
                        data[o + 3] = 0;
                    }
                }
                else
                {
                    data[o] = To8(samples[0], maxSample);
                    data[o + 1] = To8(samples[1], maxSample);
                    data[o + 2] = To8(samples[2], maxSample);
                    data[o + 3] = colorType == 6 ? To8(samples[3], maxSample) : (byte)255;

                    // tRNS for truecolor names one fully transparent color.
                    if (colorType == 2 && transparency is not null &&
                        samples[0] == BinaryPrimitives.ReadUInt16BigEndian(transparency) &&
                        samples[1] == BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(2)) &&
                        samples[2] == BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(4)))
                    {
                        data[o + 3] = 0;
                    }
                }
            }
        }

        return new PngImage(width, height, data);
    }

    /// <summary>
    /// Writes straight-alpha RGBA pixels as an 8-bit RGBA PNG file without row filters.
    /// </summary>
    /// <param name="path">The file path.</param>
    /// <param name="width">The image width.</param>
    /// <param name="height">The image height.</param>
    /// <param name="data">RGBA pixels, 4 bytes per pixel, row-major.</param>
    public static void Write(string path, int width, int height, byte[] data)
    {
        int stride = width * 4;
        byte[] raw = new byte[(stride + 1) * height];
        for (int y = 0; y < height; y++)
        {
            // Filter byte 0 (None) followed by the row.
            Array.Copy(data, y * stride, raw, (y * (stride + 1)) + 1, stride);
        }

        byte[] header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)height);
        header[8] = 8;
        header[9] = 6;

        MemoryStream compressed = new();
        using (ZLibStream zlib = new(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        using FileStream stream = File.Create(path);
        stream.Write(Signature);
        WriteChunk(stream, "IHDR", header);
        WriteChunk(stream, "IDAT", compressed.ToArray());
        WriteChunk(stream, "IEND", []);
    }

    /// <summary>
    /// Inflates the concatenated IDAT data, a zlib stream.
    /// </summary>
    /// <param name="compressed">The zlib data.</param>
    /// <returns>The inflated bytes.</returns>
    private static byte[] Inflate(byte[] compressed)
    {
        using ZLibStream zlib = new(new MemoryStream(compressed), CompressionMode.Decompress);
        MemoryStream result = new();
        zlib.CopyTo(result);
        return result.ToArray();
    }

    /// <summary>
    /// Reads the byte at <paramref name="index"/>, or 0 past the end of <paramref name="bytes"/>.
    /// </summary>
    /// <param name="bytes">The bytes.</param>
    /// <param name="index">The index.</param>
    /// <returns>The byte value.</returns>
    private static byte ByteAt(byte[] bytes, int index) => (uint)index < (uint)bytes.Length ? bytes[index] : (byte)0;

    /// <summary>
    /// Scales a sample to 8 bits with the rounding of JavaScript <c>Math.round</c>.
    /// </summary>
    /// <param name="value">The sample value.</param>
    /// <param name="maxSample">The largest sample value of the bit depth.</param>
    /// <returns>The 8-bit value.</returns>
    private static byte To8(int value, int maxSample) => (byte)JsNumber.Round((value * 255.0) / maxSample);

    /// <summary>
    /// Reads sample number <paramref name="index"/> from a row of packed samples.
    /// </summary>
    /// <param name="row">The unfiltered row.</param>
    /// <param name="index">The sample index in the row.</param>
    /// <param name="bitDepth">The bits per sample: 1, 2, 4, 8, or 16.</param>
    /// <returns>The sample value.</returns>
    private static int ReadSample(ReadOnlySpan<byte> row, int index, int bitDepth)
    {
        if (bitDepth == 8)
        {
            return row[index];
        }

        if (bitDepth == 16)
        {
            return BinaryPrimitives.ReadUInt16BigEndian(row[(index * 2)..]);
        }

        // Sub-byte samples are packed from the most significant bit.
        int bitOffset = index * bitDepth;
        int shift = 8 - bitDepth - (bitOffset & 7);
        return (row[bitOffset >> 3] >> shift) & ((1 << bitDepth) - 1);
    }

    /// <summary>
    /// Reverses the PNG row filters (None, Sub, Up, Average, Paeth).
    /// </summary>
    /// <param name="raw">The inflated data: one filter byte, then the row bytes, for every row.</param>
    /// <param name="output">The destination for the unfiltered rows.</param>
    /// <param name="stride">The row length in bytes, without the filter byte.</param>
    /// <param name="height">The row count.</param>
    /// <param name="bpp">The filter distance in bytes.</param>
    private static void Unfilter(byte[] raw, byte[] output, int stride, int height, int bpp)
    {
        for (int y = 0; y < height; y++)
        {
            int filterIndex = y * (stride + 1);
            if (filterIndex >= raw.Length)
            {
                // Short data: the JavaScript tool read undefined here and reported it as the filter type.
                throw new InvalidDataException("unknown PNG filter type undefined");
            }

            int filter = raw[filterIndex];
            if (filter > 4 && stride > 0)
            {
                throw new InvalidDataException($"unknown PNG filter type {filter}");
            }

            int src = filterIndex + 1;
            int dst = y * stride;
            int prev = dst - stride;
            for (int i = 0; i < stride; i++)
            {
                // Short data: a missing byte becomes 0, as the NaN of the JavaScript tool did after "& 0xff".
                if (src + i >= raw.Length)
                {
                    output[dst + i] = 0;
                    continue;
                }

                int x = raw[src + i];
                int a = i >= bpp ? output[dst + i - bpp] : 0;
                int b = y > 0 ? output[prev + i] : 0;
                int c = i >= bpp && y > 0 ? output[prev + i - bpp] : 0;
                int value;
                switch (filter)
                {
                    case 0:
                        value = x;
                        break;
                    case 1:
                        value = x + a;
                        break;
                    case 2:
                        value = x + b;
                        break;
                    case 3:
                        value = x + ((a + b) >> 1);
                        break;
                    default:
                    {
                        // Paeth: the neighbour closest to a + b - c, with ties in the order a, b, c.
                        int p = a + b - c;
                        int pa = Math.Abs(p - a);
                        int pb = Math.Abs(p - b);
                        int pc = Math.Abs(p - c);
                        value = x + (pa <= pb && pa <= pc ? a : (pb <= pc ? b : c));
                        break;
                    }
                }

                output[dst + i] = (byte)(value & 0xff);
            }
        }
    }

    /// <summary>
    /// Writes one PNG chunk: length, type, body, and the CRC of type and body.
    /// </summary>
    /// <param name="stream">The destination.</param>
    /// <param name="type">The four-letter chunk type.</param>
    /// <param name="body">The chunk data.</param>
    private static void WriteChunk(Stream stream, string type, byte[] body)
    {
        byte[] typeBytes = Encoding.Latin1.GetBytes(type);
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(word, (uint)body.Length);
        stream.Write(word);
        stream.Write(typeBytes);
        stream.Write(body);

        uint crc = Crc(0xFFFFFFFFu, typeBytes);
        crc = Crc(crc, body) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(word, crc);
        stream.Write(word);
    }

    /// <summary>
    /// Updates a running CRC-32 value with <paramref name="bytes"/>.
    /// </summary>
    /// <param name="crc">The running value; start with 0xFFFFFFFF and invert the final value.</param>
    /// <param name="bytes">The bytes to add.</param>
    /// <returns>The updated running value.</returns>
    private static uint Crc(uint crc, byte[] bytes)
    {
        foreach (byte value in bytes)
        {
            crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    /// <summary>
    /// Builds the CRC-32 table of the PNG specification.
    /// </summary>
    /// <returns>The 256 table entries.</returns>
    private static uint[] CreateCrcTable()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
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
    /// Rounds as JavaScript <c>Math.round</c> does: to the nearest integer, and halves toward positive infinity.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The rounded value.</returns>
    public static double Round(double value)
    {
        double floor = Math.Floor(value);
        return value - floor >= 0.5 ? floor + 1 : floor;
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
    /// Formats a number as JavaScript <c>value.toExponential(fractionDigits)</c> does.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="fractionDigits">The number of digits after the decimal point.</param>
    /// <returns>The formatted text, for example <c>1.2345e-3</c>.</returns>
    public static string ToExponential(double value, int fractionDigits)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return ToString(value);
        }

        // .NET writes 1.2345E-003; JavaScript writes 1.2345e-3.
        string text = (value == 0 ? 0 : value).ToString("E" + fractionDigits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        int exponentIndex = text.IndexOf('E', StringComparison.Ordinal);
        int exponent = int.Parse(text[(exponentIndex + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        return text[..exponentIndex] + "e" + (exponent < 0 ? "-" : "+") + Math.Abs(exponent).ToString(CultureInfo.InvariantCulture);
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
