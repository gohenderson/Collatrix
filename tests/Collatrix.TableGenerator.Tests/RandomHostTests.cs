// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Collatrix.Tests;

namespace Collatrix.TableGenerator.Tests;

/// <summary>
/// Simulated hosts with random tables: expansions, extra secondary weights, contractions and
/// variable letters in combinations that nobody thought of, and that no collation has. Some of them
/// cannot be told from order alone, or not by the probes there are; DECISIONS.md says which. What
/// is required is that the generator never fails, and that few tables are not conforming.
/// </summary>
internal static class RandomHostTests
{
    // With RANDOM_HOST_FAILURES naming a file, the tables that failed and their reports are written there.

    /// <summary>Of 300 tables, 25 were not conforming when this was written.</summary>
    private const double MostFailing = 0.15;

    private const string Anchors = "0061 ; [.10.20.2]\n0041 ; [.10.20.8]\n0062 ; [.12.20.2]\n";
    private static readonly int[] Letters = { 0x63, 0x43, 0x64, 0x44, 0x65, 0x45, 0x66, 0x67, 0x68, 0xE6, 0xF0, 0xF8, 0x2460, 0x2474, 0xFB01, 0x31, 0x28, 0x2D };
    private static readonly int[] Marks = { 0x300, 0x301, 0x323, 0x327, 0x334 };

    public static void Run(Check check, Workshop workshop, int count)
    {
        check.Test("random hosts", () =>
        {
            var failures = new List<string>();
            for (int seed = 0; seed < count; seed++)
            {
                var setup = Make(new Random(seed));
                string run = workshop.Prepare(setup);
                string folder = workshop.NewFolder();
                if (workshop.Generate(run, folder, workshop.AdapterFor(run), "--processes", "1", "--outside-sample", "50") != 0)
                {
                    string report = File.ReadAllText(Path.Combine(folder, "report.txt"));
                    Check.True(report.Contains("test not conforming"), "the report does not say that seed " + seed + " failed");
                    failures.Add("seed " + seed + "\n" + setup.Table + "\n" + Workshop.Shorten(Path.Combine(folder, "report.txt")));
                }

                Directory.Delete(folder, true);
            }

            Console.WriteLine("random hosts: " + (count - failures.Count) + " of " + count + " tables are conforming");
            if (Environment.GetEnvironmentVariable("RANDOM_HOST_FAILURES") is { Length: > 0 } path)
            {
                File.WriteAllText(path, string.Join("\n\f", failures));
            }

            Check.True(failures.Count <= count * MostFailing, failures.Count + " of " + count + " tables are not conforming: "
                + string.Join(", ", failures.Select(failure => failure.Split('\n')[0])) + "\n" + failures.FirstOrDefault());
        });
    }

    private static Setup Make(Random random)
    {
        var lines = new SortedDictionary<string, string>();
        bool hasVariable = random.Next(2) == 0;

        // Section 5.4 can find a primary that no single has only at the end of an expansion, so the
        // others come from the letters that have one primary.
        var shown = new List<int>();
        var several = new List<int>();
        foreach (int letter in Letters)
        {
            if (random.Next(5) == 0)
            {
                continue;
            }

            if (random.Next(4) == 0)
            {
                several.Add(letter);
            }
            else
            {
                // Of each primary there is a letter without an extra weight, as in any script.
                int primary = AnyPrimary(random, hasVariable);
                lines[letter.ToString("X4")] = Element(random, primary, shown.Contains(primary));
                shown.Add(primary);
            }
        }

        foreach (int letter in several)
        {
            lines[letter.ToString("X4")] = Elements(random, random.Next(2, 4), shown, hasVariable);
        }

        foreach (int mark in Marks)
        {
            lines[mark.ToString("X4")] = random.Next(8) == 0 ? "[.0.0." + random.Next(3, 9) + "]" : "[.0." + random.Next(0x22, 0x30).ToString("X") + ".2]";
        }

        if (random.Next(4) != 0)
        {
            lines["034F"] = "[.0.0.0]";
        }

        // Contractions are of letters; they may begin one another or not.
        var seeds = new List<string>();
        string[] points = lines.Keys.Where(point => point.StartsWith("00") && point != "0028" && point != "002D").ToArray();
        for (int i = random.Next(4); i > 0 && points.Length != 0; i--)
        {
            string left = string.Join(" ", Enumerable.Range(0, random.Next(2, 4)).Select(_ => points[random.Next(points.Length)]));
            lines[left] = Elements(random, random.Next(1, 3), shown, hasVariable);
            seeds.Add(left);
        }

        var table = new StringBuilder(Anchors);
        foreach (var line in lines)
        {
            table.Append(line.Key).Append(" ; ").Append(line.Value).Append('\n');
        }

        table.Append(random.Next(5) == 0 ? "@backwards 2\n" : "");
        return new Setup { Table = table.ToString(), Seeds = seeds.ToArray(), HasShifted = hasVariable, Decomposition = random.Next(3) == 0 ? "none" : "canonical" };
    }

    /// <summary>Primaries 2 to 5 are the variable ones, throughout the table.</summary>
    private static int AnyPrimary(Random random, bool hasVariable) =>
        hasVariable && random.Next(4) == 0 ? random.Next(2, 6) : random.Next(0x10, 0x20);

    private static string Elements(Random random, int count, List<int> shown, bool hasVariable)
    {
        var elements = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            bool isHidden = shown.Count == 0 || (i == count - 1 && random.Next(4) == 0);
            elements.Append(Element(random, isHidden ? AnyPrimary(random, hasVariable) : shown[random.Next(shown.Count)], true));
        }

        return elements.ToString();
    }

    private static string Element(Random random, int primary, bool mayHaveMore)
    {
        string element = (primary < 0x10 ? "[*" : "[.") + primary.ToString("X") + ".20." + new[] { 2, 2, 4, 8 }[random.Next(4)] + "]";
        return mayHaveMore && random.Next(8) == 0 ? element + "[.0." + random.Next(0x22, 0x34).ToString("X") + ".2]" : element;
    }
}
