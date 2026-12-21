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
            }
        });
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
