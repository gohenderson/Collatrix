// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
#if !NET462
using System.Runtime.InteropServices;
#endif
using System.Text;

namespace Collatrix.Benchmark;

/// <summary>
/// Measures the engine on DUCET (SPEC.md section 10, Build): compares and keys per second on
/// several kinds of text, the cost per code point when strings differ only near their end, and
/// the two timings of section 8.2. "--data DIR" names the folder spec/data.
/// </summary>
internal static class Program
{
    private const int Words = 4096;

    /// <summary>Keeps results in use, so that no measured call can be left out.</summary>
    private static int s_sink;

    private static int Main(string[] args)
    {
        string? data = args.Length == 2 && args[0] == "--data" ? args[1] : FindData();
        if (data is null)
        {
            Console.Error.WriteLine("The folder spec/data was not found; name it with --data.");
            return 2;
        }

        Console.WriteLine(Platform);
        byte[] file = File.ReadAllBytes(Path.Combine(data, "unicode", "ducet-15.1.txt"));
        var clock = Stopwatch.StartNew();
        var ducet = CollationTable.Load(file);
        Console.WriteLine("DUCET loaded in " + clock.ElapsedMilliseconds + " ms, first time");

        var plain = ducet.Bind();
        var shifted = ducet.Bind(new CollationSettings { Shifted = true, Strength = Strength.Quaternary });

        Console.WriteLine();
        Console.WriteLine("Corpus                                  compares/s     keys/s   key bytes");
        Report("random ASCII words", plain, RandomWords("abcdefghijklmnopqrstuvwxyz"), null);
        Report("random ASCII words, shifted", shifted, RandomWords("abcdefghijklmnopqrstuvwxyz"), null);
        Report("random French-like words", plain, RandomWords("abcdefghilmnoprstuv\u00E9\u00E8\u00E0\u00E7"), null);
        Report("random Greek words", plain, RandomWords("\u03B1\u03B2\u03B3\u03B4\u03B5\u03B6\u03B7\u03B8\u03B9\u03BA\u03BB\u03BC"), null);
        Report("random Han words", plain, RandomWords("\u4E00\u4E8C\u4E09\u56DB\u4E94\u516D\u4E03\u516B\u4E5D\u5341"), null);
        Report("random Hangul words", plain, RandomWords("\uAC00\uB098\uB2E4\uB77C\uB9C8\uBC14\uC0AC\uC544"), null);
        string[] paths = Paths();
        Report("sorted paths, neighbours", plain, paths, null);
        Report("sorted paths, neighbours, shifted", shifted, paths, null);
        Report("words against copies, last letter changed", plain, paths, ChangeLast(paths));

        Console.WriteLine();
        Console.WriteLine("Two long strings that differ at the end     ns per code point of each");
        PerCodePoint("the same units up to there", plain, "the quick brown fox ", "the quick brown fox ");
        PerCodePoint("ASCII, lower against upper case", plain, "thequickbrownfox", "THEQUICKBROWNFOX");
        PerCodePoint("ASCII with spaces, lower against upper", plain, "the quick brown fox ", "THE QUICK BROWN FOX ");
        PerCodePoint("the same, shifted", shifted, "the quick brown fox ", "THE QUICK BROWN FOX ");
        PerCodePoint("French, lower against upper", plain, "\u00E9t\u00E9 \u00E0 la mer ", "\u00C9T\u00C9 \u00C0 LA MER ");
        PerCodePoint("Greek, lower against upper", plain, "\u03B1\u03B2\u03B3\u03B4\u03B5\u03B6\u03B7\u03B8", "\u0391\u0392\u0393\u0394\u0395\u0396\u0397\u0398");
        PerCodePoint("Hangul, syllables against jamo", plain, "\uAC00\uB098", "\u1100\u1161\u1102\u1161");
        PerCodePoint("marks, two orders of the same", plain, "a\u0323\u0301", "a\u0301\u0323");

        Console.WriteLine();
        Console.WriteLine("Deciding early (section 8.2)                          (a)          (b)      ratio");
        foreach (bool hasMarks in new[] { false, true })
        {
            foreach (var decomposition in new[] { Decomposition.Canonical, Decomposition.None })
            {
                EarlyDecision(ducet.Bind(new CollationSettings { Decomposition = decomposition }), hasMarks, decomposition);
            }
        }

        return s_sink == int.MinValue ? 1 : 0;
    }

    // .NET Framework 4.6.2 has no RuntimeInformation.
    private static string Platform =>
#if NET462
        "CLR " + Environment.Version + ", " + Environment.OSVersion;
#else
        RuntimeInformation.FrameworkDescription + ", " + RuntimeInformation.OSDescription.Trim() + " " + RuntimeInformation.ProcessArchitecture;
#endif

    private static void Report(string name, BoundTable table, string[] first, string[]? second)
    {
        double compare = SecondsEach(first.Length - 1, () =>
        {
            int sum = 0;
            for (int i = 1; i < first.Length; i++)
            {
                sum += second is null ? table.Compare(first[i - 1], first[i]) : table.Compare(first[i], second[i]);
            }

            s_sink += sum & 1;
        });

        var room = new byte[4096];
        long bytes = 0;
        foreach (string text in first)
        {
            bytes += table.WriteKey(text.AsSpan(), room);
        }

        double key = SecondsEach(first.Length, () =>
        {
            int sum = 0;
            foreach (string text in first)
            {
                sum += table.WriteKey(text.AsSpan(), room);
            }

            s_sink += sum & 1;
        });

        Console.WriteLine(name.PadRight(42) + Millions(compare) + Millions(key) + ((double)bytes / first.Length).ToString("F1").PadLeft(12));
    }

    private static void PerCodePoint(string name, BoundTable table, string first, string second)
    {
        const int Repeats = 2000;
        string left = Repeat(first, Repeats) + "a";
        string right = Repeat(second, Repeats) + "b";
        double seconds = SecondsEach(1, () => s_sink += table.Compare(left, right) & 1);
        Console.WriteLine(name.PadRight(44) + (seconds * 1e9 / left.Length).ToString("F2").PadLeft(8));
    }

    private static void EarlyDecision(BoundTable table, bool hasMarks, Decomposition decomposition)
    {
        var lower = new StringBuilder();
        for (int i = 0; i < 200000; i++)
        {
            lower.Append((char)('a' + (i % 26))).Append(hasMarks ? "\u0301" : "");
        }

        string x = lower.ToString();
        string y = x.ToUpperInvariant();
        string ax = "a" + x;
        string by = "b" + y;
        double early = SecondsEach(1, () => s_sink += table.Compare(ax, by) & 1);
        double full = SecondsEach(1, () => s_sink += table.Compare(x, y) & 1);
        Console.WriteLine(("decomposition " + decomposition + (hasMarks ? ", with marks" : "")).PadRight(44)
            + ((early * 1e9).ToString("F1") + " ns").PadLeft(13) + ((full * 1e6).ToString("F0") + " us").PadLeft(13)
            + (full / early).ToString("F0").PadLeft(11));
    }

    /// <summary>The best of several timings of a body, divided by the operations it makes.</summary>
    private static double SecondsEach(int operations, Action body)
    {
        double best = double.MaxValue;
        for (int round = 0; round < 8; round++)
        {
            int count = 0;
            var clock = Stopwatch.StartNew();
            for (int batch = 1; clock.ElapsedMilliseconds < 50; batch *= 2)
            {
                for (int i = 0; i < batch; i++)
                {
                    body();
                }

                count += batch;
            }

            best = Math.Min(best, clock.Elapsed.TotalSeconds / count / operations);
        }

        return best;
    }

    private static string Millions(double seconds) => (1e-6 / seconds).ToString("F2").PadLeft(7) + " M ";

    private static string[] RandomWords(string letters)
    {
        var random = new Random(7);
        var words = new string[Words];
        for (int i = 0; i < words.Length; i++)
        {
            var word = new char[random.Next(3, 13)];
            for (int at = 0; at < word.Length; at++)
            {
                word[at] = letters[random.Next(letters.Length)];
            }

            words[i] = new string(word);
        }

        return words;
    }

    private static string[] Paths()
    {
        string[] names = { "archive", "backup", "client", "data", "engine", "files", "images", "library", "models", "reports", "source", "tests" };
        var random = new Random(8);
        var paths = new List<string>();
        for (int i = 0; i < Words; i++)
        {
            var path = new StringBuilder("/home/projects");
            for (int depth = random.Next(2, 5); depth > 0; depth--)
            {
                path.Append('/').Append(names[random.Next(names.Length)]);
            }

            paths.Add(path.Append('/').Append(names[random.Next(names.Length)]).Append(random.Next(1000)).Append(".txt").ToString());
        }

        paths.Sort(string.CompareOrdinal);
        return paths.ToArray();
    }

    private static string[] ChangeLast(string[] words)
    {
        var changed = new string[words.Length];
        for (int i = 0; i < words.Length; i++)
        {
            changed[i] = words[i].Substring(0, words[i].Length - 1) + "z";
        }

        return changed;
    }

    private static string Repeat(string text, int times)
    {
        var repeated = new StringBuilder(text.Length * times);
        for (int i = 0; i < times; i++)
        {
            repeated.Append(text);
        }

        return repeated.ToString();
    }

    private static string? FindData()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            string data = Path.Combine(folder.FullName, "spec", "data");
            if (Directory.Exists(data))
            {
                return data;
            }
        }

        return null;
    }
}
