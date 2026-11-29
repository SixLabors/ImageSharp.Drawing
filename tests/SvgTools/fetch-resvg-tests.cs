// Copyright (c) Six Labors.
// Licensed under the Six Labors Split License.

// Fetches the resvg SVG conformance tests into tests/Images/External, which Git ignores.
// The sources are pinned to fixed commits, so every run gets the same files. See README.md.
#:property ImplicitUsings=disable
#:property IsTestProject=false

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

// A file-based app is named after its command, which is not a valid type name.
#pragma warning disable SA1649

/// <summary>
/// The command line tool. It fetches the pinned resvg test sources with git and counts their tests.
/// </summary>
internal static class FetchResvgTests
{
    /// <summary>
    /// The directory that receives the sources: tests/Images/External, next to the directory of this file.
    /// </summary>
    private static readonly string External = Path.GetFullPath(Path.Combine(
        (string?)AppContext.GetData("EntryPointFileDirectoryPath") ?? AppContext.BaseDirectory,
        "..",
        "Images",
        "External"));

    /// <summary>
    /// The sources by name, in the order of the "all" argument.
    /// </summary>
    /// <remarks>
    /// <para>
    /// suite: the test suite repository. Its PNG files are the reference images ("how the SVG files
    /// should be rendered"), 500 pixels wide for the 200 x 200 test viewBox.
    /// </para>
    /// <para>
    /// resvg: the tests inside the resvg repository (tag v0.50.0). More tests, but the PNG files are
    /// resvg's own regression output, 300 pixels wide, not reference images.
    /// </para>
    /// </remarks>
    private static readonly Source[] Sources =
    [
        new(
            "suite",
            "https://github.com/linebender/resvg-test-suite.git",
            "d8e064337faf01bc5a9579187a56dbdbe3eacc72",
            Path.Combine(External, "resvg-test-suite"),
            ["/tests/", "/resources/", "/fonts/", "/LICENSE", "/README.md", "/results.csv"],
            "tests"),
        new(
            "resvg",
            "https://github.com/linebender/resvg.git",
            "5bdbae64eefadc4bf0caa56dcf91702037929086",
            Path.Combine(External, "resvg"),
            [
                "/crates/resvg/tests/tests/", "/crates/resvg/tests/resources/", "/crates/resvg/tests/fonts/",
                "/crates/resvg/tests/README.md", "/LICENSE-MIT", "/LICENSE-APACHE",
            ],
            Path.Combine("crates", "resvg", "tests", "tests")),
    ];

    /// <summary>
    /// The usage text.
    /// </summary>
    private static readonly string Usage = $"""
        Usage:
          dotnet run tests/SvgTools/fetch-resvg-tests.cs -- [suite|resvg|all]

          suite  linebender/resvg-test-suite with reference PNG files (default)
          resvg  the tests in linebender/resvg v0.50.0 with resvg regression PNG files
          all    both

        Files go to {External}.
        """.ReplaceLineEndings("\n");

    /// <summary>
    /// Runs the tool.
    /// </summary>
    /// <param name="args">The command line arguments. Only the first one is read.</param>
    /// <returns>0 on success, 1 on a usage error or when git fails.</returns>
    private static int Main(string[] args)
    {
        ConsoleText.UseUnixLines();
        string arg = args.Length > 0 && args[0].Length > 0 ? args[0] : "suite";
        List<Source> selected = [];
        foreach (Source source in Sources)
        {
            if (arg == "all" || arg == source.Name)
            {
                selected.Add(source);
            }
        }

        if (selected.Count == 0)
        {
            Console.Error.WriteLine(Usage);
            return 1;
        }

        try
        {
            foreach (Source source in selected)
            {
                FetchSource(source);
                Summarize(source);
            }
        }
        catch (Exception exception)
        {
            // The JavaScript tool ended with exit code 1 on an uncaught error and printed "Error: <message>" with
            // a stack trace. This tool prints the message line without the stack trace.
            Console.Error.WriteLine($"Error: {exception.Message}");
            return 1;
        }

        return 0;
    }

    /// <summary>
    /// Runs git and returns its standard output. Standard error goes to the console; standard input is empty.
    /// </summary>
    /// <param name="args">The git arguments.</param>
    /// <returns>The trimmed output.</returns>
    /// <exception cref="InvalidOperationException">git ended with a non-zero exit code.</exception>
    private static string Git(params string[] args)
    {
        ProcessStartInfo startInfo = new("git")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
        };

        foreach (string arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using Process process = Process.Start(startInfo)!;
        process.StandardInput.Close();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            // The message of the Node.js execFileSync error.
            throw new InvalidOperationException($"Command failed: git {string.Join(' ', args)}");
        }

        return output.Trim();
    }

    /// <summary>
    /// Clones one source with a sparse, blob-filtered, depth 1 fetch of the pinned commit.
    /// A destination that is already at the pinned commit is left as it is.
    /// </summary>
    /// <param name="source">The source.</param>
    private static void FetchSource(Source source)
    {
        string dest = source.Dest;
        string dotGit = Path.Combine(dest, ".git");
        if (File.Exists(dotGit) || Directory.Exists(dotGit))
        {
            string head = string.Empty;
            try
            {
                head = Git("-C", dest, "rev-parse", "HEAD");
            }
            catch (Exception)
            {
                // An empty or broken clone has no HEAD. It is fetched again below.
            }

            if (head == source.Commit)
            {
                Console.WriteLine($"{source.Name}: already at {source.Commit}");
                return;
            }
        }
        else
        {
            Directory.CreateDirectory(dest);
            Git("init", "-q", dest);
            Git("-C", dest, "remote", "add", "origin", source.Url);
        }

        Console.WriteLine($"{source.Name}: fetching {source.Url} at {source.Commit}");
        List<string> sparse = ["-C", dest, "sparse-checkout", "set", "--no-cone", .. source.Paths];
        Git([.. sparse]);
        Git("-C", dest, "fetch", "-q", "--depth", "1", "--filter=blob:none", "origin", source.Commit);
        Git("-C", dest, "checkout", "-q", "--detach", "FETCH_HEAD");
    }

    /// <summary>
    /// Counts the tests of one source by category and prints the result.
    /// A test is an SVG file in a feature directory under the test root. It has a reference image when a PNG file
    /// with the same name is next to it.
    /// </summary>
    /// <param name="source">The source.</param>
    private static void Summarize(Source source)
    {
        string root = Path.Combine(source.Dest, source.TestRoot);
        List<KeyValuePair<string, int>> counts = [];
        int total = 0;
        int withoutPng = 0;

        // Ordinal order is the order of the JavaScript sort of the names: by UTF-16 code units.
        string[] categories = Directory.GetFileSystemEntries(root);
        Array.Sort(categories, StringComparer.Ordinal);
        foreach (string categoryPath in categories)
        {
            if (!Directory.Exists(categoryPath))
            {
                continue;
            }

            int categoryTotal = 0;
            foreach (string featurePath in Directory.GetFileSystemEntries(categoryPath))
            {
                if (!Directory.Exists(featurePath))
                {
                    continue;
                }

                foreach (string filePath in Directory.EnumerateFileSystemEntries(featurePath))
                {
                    if (filePath.EndsWith(".svg", StringComparison.Ordinal))
                    {
                        categoryTotal++;
                        string png = filePath[..^4] + ".png";
                        if (!File.Exists(png) && !Directory.Exists(png))
                        {
                            withoutPng++;
                        }
                    }
                }
            }

            counts.Add(new KeyValuePair<string, int>(Path.GetFileName(categoryPath), categoryTotal));
            total += categoryTotal;
        }

        Console.WriteLine($"{source.Name}: {total} tests in {root}");
        foreach (KeyValuePair<string, int> count in counts)
        {
            Console.WriteLine($"  {count.Key.PadRight(16)} {count.Value}");
        }

        if (withoutPng > 0)
        {
            Console.WriteLine($"  {withoutPng} tests have no PNG file");
        }
    }

    /// <summary>
    /// One pinned source of tests.
    /// </summary>
    private sealed class Source
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="Source"/> class.
        /// </summary>
        /// <param name="name">The name on the command line.</param>
        /// <param name="url">The repository URL.</param>
        /// <param name="commit">The pinned commit.</param>
        /// <param name="dest">The destination directory.</param>
        /// <param name="paths">The sparse checkout patterns.</param>
        /// <param name="testRoot">The test directory, relative to <paramref name="dest"/>.</param>
        public Source(string name, string url, string commit, string dest, string[] paths, string testRoot)
        {
            this.Name = name;
            this.Url = url;
            this.Commit = commit;
            this.Dest = dest;
            this.Paths = paths;
            this.TestRoot = testRoot;
        }

        /// <summary>
        /// Gets the name on the command line.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the repository URL.
        /// </summary>
        public string Url { get; }

        /// <summary>
        /// Gets the pinned commit.
        /// </summary>
        public string Commit { get; }

        /// <summary>
        /// Gets the destination directory.
        /// </summary>
        public string Dest { get; }

        /// <summary>
        /// Gets the sparse checkout patterns.
        /// </summary>
        public string[] Paths { get; }

        /// <summary>
        /// Gets the test directory, relative to <see cref="Dest"/>.
        /// </summary>
        public string TestRoot { get; }
    }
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
