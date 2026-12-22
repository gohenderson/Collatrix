// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Collatrix.Tests;

namespace Collatrix.TableGenerator.Tests;

/// <summary>The DUCET result of generator SPEC.md section 11.2.</summary>
internal static class DucetTests
{
    public static void Run(Check check, Workshop workshop, string? keep, bool withoutSeeds)
    {
        check.Test("DUCET, observed and written anew", () =>
        {
            string ducet = Path.Combine(workshop.Data, "ducet-15.1.txt");
            var source = new TableView(File.ReadAllBytes(ducet));
            string seeds = workshop.Write("ducet.seeds", string.Join('\n', source.Mappings.Keys.Where(lhs => lhs.Contains(' '))));
            string run = workshop.Write("ducet.run",
                "config ducet\n  host-tag " + ducet + "\n  host-settings decomposition=canonical shifted=off\n  host-settings-shifted decomposition=canonical shifted=on\n"
                + "  engine-decomposition canonical\n" + (withoutSeeds ? "" : "  seeds " + seeds + "\n") + "end\n");
            string folder = keep ?? workshop.NewFolder();
            int code = workshop.Generate(run, folder, workshop.Simulated(ducet));
            Console.WriteLine(string.Join('\n', File.ReadLines(Path.Combine(folder, "report.txt")).Where(line =>
                line.StartsWith("  contractions") || line.StartsWith("    of these") || line.StartsWith("  check") || line.StartsWith("  probes") || line.StartsWith("  time") || line.StartsWith("  ducet"))));
            var table = CollationTable.Load(Path.Combine(folder, "tables", "ducet.table"));
            int nonIgnorable = Disorder(workshop, "CollationTest_NON_IGNORABLE_SHORT.txt", table.Bind(), 180158);
            int shifted = Disorder(workshop, "CollationTest_SHIFTED_SHORT.txt", table.Bind(new CollationSettings { Shifted = true, Strength = Strength.Quaternary }), 196497);
            if (!withoutSeeds)
            {
                Check.True(code == 0, "the table is not conforming\n" + Workshop.Shorten(Path.Combine(folder, "report.txt")));
                Check.Equal(0, nonIgnorable, "pairs out of order, non-ignorable");
                Check.Equal(0, shifted, "pairs out of order, shifted");
                CheckSize(File.ReadAllBytes(Path.Combine(folder, "tables", "ducet.table")), table.Bind(), CollationTable.Load(ducet).Bind());
            }
        });

        check.Test("DUCET, uppercase first", () =>
        {
            // Every tertiary 0008 made 0001, so that uppercase lies below the common weight.
            string ducet = Path.Combine(workshop.Data, "ducet-15.1.txt");
            string upper = workshop.Write("upper.txt", File.ReadAllText(ducet).Replace(".0008]", ".0001]"));
            var source = new TableView(File.ReadAllBytes(ducet));
            string seeds = workshop.Write("upper.seeds", string.Join('\n', source.Mappings.Keys.Where(lhs => lhs.Contains(' '))));
            string run = workshop.Write("upper.run",
                "config upper\n  host-tag " + upper + "\n  host-settings decomposition=canonical shifted=off\n  host-settings-shifted decomposition=canonical shifted=on\n"
                + "  engine-decomposition canonical\n  seeds " + seeds + "\nend\n");
            string folder = workshop.NewFolder();
            int code = workshop.Generate(run, folder, workshop.Simulated(upper));
            Check.True(code == 0, "the table is not conforming\n" + Workshop.Shorten(Path.Combine(folder, "report.txt")));
            string written = Path.Combine(folder, "tables", "upper.table");
            CheckSize(File.ReadAllBytes(written), CollationTable.Load(written).Bind(), CollationTable.Load(upper).Bind());
        });
    }

    /// <summary>The widths, the implicit ranges and the length of sort keys that 11.2 asks for, against the host's own table.</summary>
    private static void CheckSize(byte[] text, BoundTable table, BoundTable ducet)
    {
        var view = new TableView(text);
        Check.Equal(null, view.Value("@unmapped"), "@unmapped, which is left out when it is that of primaries of 16 bits");
        int ideographs = 0;
        int isImplicit = 0;
        var ranges = view.Directives.FindAll(each => each.Name == "@implicitweights")
            .ConvertAll(each => Array.ConvertAll(each.Value.Split(';')[0].Split(".."), point => Convert.ToInt32(point, 16)));
        foreach (var (first, last) in new[] { (0x3400, 0x4DBF), (0x4E00, 0x9FFF), (0x20000, 0x2A6DF), (0x30000, 0x3134A) })
        {
            for (int point = first; point <= last; point++)
            {
                ideographs++;
                isImplicit += ranges.Exists(range => point >= range[0] && point <= range[^1]) ? 1 : 0;
            }
        }

        // The word list of the benchmark.
        const int Words = 4096;
        var random = new Random(7);
        long made = 0;
        long supplied = 0;
        for (int i = 0; i < Words; i++)
        {
            string word = string.Concat(Enumerable.Range(0, random.Next(3, 13)).Select(_ => (char)('a' + random.Next(26))));
            made += table.Key(word).Length;
            supplied += ducet.Key(word).Length;
        }

        Console.WriteLine("ideographs in implicit ranges: " + isImplicit + " of " + ideographs);
        Console.WriteLine("sort keys: " + (made / (double)Words).ToString("F1") + " bytes on average, " + (supplied / (double)Words).ToString("F1") + " with the supplied table");
        Check.True(isImplicit * 4 >= ideographs * 3, "only " + isImplicit + " of " + ideographs + " ideographs are in implicit ranges");
        Check.True(made * 10 <= supplied * 11, "sort keys have " + made + " bytes, and " + supplied + " with the supplied table");
    }

    /// <summary>ENGINE 8.1: the pairs of neighbouring lines that the table puts in another order.</summary>
    private static int Disorder(Workshop workshop, string file, BoundTable table, int expectedPairs)
    {
        var strings = new List<string>();
        foreach (string line in File.ReadLines(Path.Combine(workshop.Data, file)))
        {
            string points = line.Split(';', '#')[0].Trim();
            if (points.Length != 0)
            {
                strings.Add(Check.Text(points));
            }
        }

        var unicode = UnicodeFiles.Read(Path.Combine(workshop.Data, "15.1"));
        int disorder = 0;
        for (int i = 1; i < strings.Count; i++)
        {
            int order = table.Compare(strings[i - 1], strings[i]);
            disorder += order < 0 || (order == 0 && CodePointText.Compare(Normalize(unicode, strings[i - 1]), Normalize(unicode, strings[i])) <= 0) ? 0 : 1;
        }

        Console.WriteLine("generated table on " + file + ": " + (strings.Count - 1) + " pairs, " + disorder + " out of order");
        Check.Equal(expectedPairs, strings.Count - 1, "pairs in " + file);
        return disorder;
    }

    /// <summary>The conformance files have unpaired surrogates, which stay as they are.</summary>
    private static string Normalize(UnicodeFiles unicode, string text) =>
        text.Any(char.IsSurrogate) && !IsWellFormed(text) ? text : unicode.Normalize(text, false);

    private static bool IsWellFormed(string text) =>
        CodePointText.CodePoints(text).All(point => point is < 0xD800 or > 0xDFFF);
}
