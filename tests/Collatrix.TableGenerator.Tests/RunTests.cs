// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Collatrix.Tests;

namespace Collatrix.TableGenerator.Tests;

/// <summary>Determinism, comparing runs, the probe log as a cache, faulty adapters and bad input.</summary>
internal static class RunTests
{
    private const string Table =
        "0061 ; [.10.20.2]\n0041 ; [.10.20.8]\n0062 ; [.12.20.2]\n0063 ; [.14.20.2]\n0043 ; [.14.20.8]\n0064 ; [.16.20.2]\n00E6 ; [.10.20.4][.16.20.4]\n"
        + "0301 ; [.0.24.2]\n0323 ; [.0.42.2]\n034F ; [.0.0.0]\n0063 0064 ; [.15.20.2]\n0020 ; [*2.20.2]\n";

    public static void Run(Check check, Workshop workshop)
    {
        check.Test("determinism: two runs, and other numbers of processes", () =>
        {
            string run = workshop.Prepare(Setups());
            var folders = new List<string>();
            foreach (string processes in new[] { "4", "4", "1", "7" })
            {
                folders.Add(workshop.NewFolder());
                Check.Equal(0, workshop.Generate(run, folders[^1], workshop.AdapterFor(run), "--processes", processes, "--gzip"), "exit code");
            }

            foreach (string other in folders.Skip(1))
            {
                SameFiles(folders[0], other, "tables", "oracles", "probes");
            }
        });

        check.Test("comparing: the same table, a tailoring and a missing configuration", () =>
        {
            string first = workshop.Conforming(Setups());
            string second = workshop.Conforming(Setups());
            Check.Equal(0, workshop.Run("compare", first, second), "exit code for the same\n" + workshop.Output);
            Check.Equal("root same\ntailored same\n", workshop.Output.Replace("\r\n", "\n"), "output");

            // The same ID for another table: what differs is what the tailoring changes.
            var changed = Setups()[1];
            string third = workshop.Conforming(new Setup { Id = "root", Table = changed.Table, HasShifted = true });
            Check.Equal(1, workshop.Run("compare", first, third), "exit code for different runs");
            var lines = workshop.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Check.True(lines.Length == 2 && lines[0].StartsWith("root different: ") && lines[1].StartsWith("tailored only in "), workshop.Output);
            string[] words = lines[0].Split(' ');
            Check.True(int.Parse(words[2]) > 0 && int.Parse(words[4]) > 0, "the counts are " + lines[0]);
        });

        check.Test("the probe log: a model is rebuilt without the host", () =>
        {
            string run = workshop.Prepare(Setups());
            string folder = workshop.NewFolder();
            Check.Equal(0, workshop.Generate(run, folder, workshop.AdapterFor(run)), "exit code");
            string copy = Copy(workshop, folder);
            foreach (string part in new[] { "tables", "oracles" })
            {
                Directory.Delete(Path.Combine(copy, part), true);
            }

            Check.Equal(0, workshop.Generate(run, copy, null), "exit code without an adapter\n" + workshop.Output);
            SameFiles(folder, copy, "tables", "oracles", "probes");
        });

        check.Test("the probe log: a run that stopped part way goes on", () =>
        {
            string run = workshop.Prepare(Setups());
            string folder = workshop.NewFolder();
            Check.Equal(0, workshop.Generate(run, folder, workshop.AdapterFor(run)), "exit code");
            string log = Path.Combine(folder, "probes", "root.log");
            long length = new FileInfo(log).Length;
            foreach (long cut in new[] { length / 3, (length / 2) + 1, length - 1, 1L, 0L })
            {
                string copy = Copy(workshop, folder);
                using (var file = File.OpenWrite(Path.Combine(copy, "probes", "root.log")))
                {
                    file.SetLength(cut);
                }

                Check.Equal(0, workshop.Generate(run, copy, workshop.AdapterFor(run)), "exit code after a cut at " + cut);
                SameFiles(folder, copy, "tables", "oracles", "probes");
            }
        });

        check.Test("the probe log of another run file or host is not used", () =>
        {
            string run = workshop.Prepare(Setups());
            string folder = workshop.NewFolder();
            Check.Equal(0, workshop.Generate(run, folder, workshop.AdapterFor(run)), "exit code");
            string other = workshop.Prepare(new Setup { Id = "root", Table = Table.Replace("[.12.", "[.18."), HasShifted = true });
            string fresh = workshop.NewFolder();
            Check.Equal(0, workshop.Generate(other, folder, workshop.AdapterFor(other)), "exit code in the used folder");
            Check.Equal(0, workshop.Generate(other, fresh, workshop.AdapterFor(other)), "exit code in a new folder");
            Check.True(File.ReadAllBytes(Path.Combine(folder, "tables", "root.table")).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(fresh, "tables", "root.table"))), "the tables differ");
        });

        foreach (var (mode, code, words) in new[]
        {
            ("sound", 0, "root conforming"),
            ("error-once", 0, "root conforming"),
            ("error", 1, "with an error twice"),
            ("malformed", 1, "malformed line"),
            ("bad-index", 1, "malformed line"),
            ("changing", 1, "and later with"),
            ("dying", 1, "the adapter ended without answering"),
            ("open-error", 1, "this configuration cannot be opened"),
            ("old-protocol", 2, ""),
            ("bad-identity", 2, ""),
        })
        {
            check.Test("adapter: " + mode, () =>
            {
                string run = workshop.Prepare(new Setup { Id = "root", Table = Table });
                string table = File.ReadLines(run).First(line => line.StartsWith("  host-tag ")).Substring(11);
                string folder = workshop.NewFolder();
                int actual = workshop.Generate(run, folder, workshop.Faulty(mode, table), "--processes", "1", "--repeat-every", "3");
                Check.Equal(code, actual, "exit code\n" + workshop.Output);
                if (words.Length != 0)
                {
                    string report = File.ReadAllText(Path.Combine(folder, "report.txt"));
                    Check.True(report.Contains(words), "the report does not say \"" + words + "\":\n" + report);
                }
            });
        }

        check.Test("a failed configuration ends neither the run nor the others", () =>
        {
            var setups = Setups();
            string run = workshop.Prepare(setups[0], new Setup { Id = "broken", Table = Table, More = "  anchors 0301 0062\n" }, setups[1]);
            string folder = workshop.NewFolder();
            Check.Equal(1, workshop.Generate(run, folder, workshop.AdapterFor(run)), "exit code");
            string manifest = File.ReadAllText(Path.Combine(folder, "manifest.tsv"));
            Check.True(manifest.Contains("\nroot\tyes\t") && manifest.Contains("\nbroken\tno\t") && manifest.Contains("\ntailored\tyes\t"), manifest);
        });

        check.Test("anchors that contract or have no primary of their own are reported", () =>
        {
            foreach (string anchors in new[] { "0064 0062", "00E6 0062" })
            {
                string run = workshop.Prepare(new Setup { Id = "root", Table = Table, More = "  anchors " + anchors + "\n" });
                string folder = workshop.NewFolder();
                Check.Equal(1, workshop.Generate(run, folder, workshop.AdapterFor(run)), "exit code");
                Check.True(File.ReadAllText(Path.Combine(folder, "report.txt")).Contains("3: the anchor"), "the report does not list the anchor " + anchors + ":\n" + Workshop.Shorten(Path.Combine(folder, "report.txt")));
            }
        });

        check.Test("run files at fault", () =>
        {
            string good = File.ReadAllText(workshop.Prepare(Setups()));
            foreach (string bad in new[]
            {
                "", "end\n", "config\nend\n", "config a b\nend\n", "config a\n", good + "config root\nend\n", good.Replace("host-tag", "host-tags"),
                good.Replace("  host-settings ", "  #"), good.Replace("engine-decomposition canonical", "engine-decomposition nfd"), good.Replace("  base root\n", "  base other\n"),
                good.Replace("  base root\n", "  base tailored\n"), good.Replace("  base root\n", "  seeds missing.txt\n"), good.Replace("  base root\n", "  verify 4\n"),
                good.Replace("  base root\n", "  anchors 0061\n"), good.Replace("  base root\n", "  anchors 0061 0061\n"), good.Replace("  base root\n", "  anchors 0061 D800\n"),
                good.Replace("  base root\n", "  base root\n  base root\n"), good.Replace("  base root\n", "  colour red\n"),
                good.Replace("  base root\n", "  base root\n  primary-width 16\n"), good.Replace("  base root\n", "  primary-width 24\n"), good.Replace("  base root\n", "  ignorable D800\n"),
            })
            {
                Check.True(bad != good, "a fault was not put in");
                string path = workshop.Write("bad.run", bad);
                Check.Equal(2, workshop.Generate(path, workshop.NewFolder(), "missing"), "exit code for:\n" + bad);
                Check.True(workshop.Output.Contains("bad.run"), "the message does not name the file: " + workshop.Output);
            }
        });

        check.Test("wrong use of the command line", () =>
        {
            string run = workshop.Prepare(Setups());
            foreach (string[] arguments in new[]
            {
                Array.Empty<string>(), new[] { "generate" }, new[] { "generate", run }, new[] { "generate", run, "x" }, new[] { "make", run, "x" },
                new[] { "check" }, new[] { "check", "missing" }, new[] { "compare", "missing" }, new[] { "compare", "missing", "missing" },
                new[] { "generate", run, "x", "--unicode", "missing" }, new[] { "generate", run, "x", "--unicode" },
                new[] { "generate", run, "x", "--processes", "0" }, new[] { "generate", run, "x", "--colour", "red" },
            })
            {
                Check.Equal(2, workshop.Run(arguments), "exit code of " + string.Join(" ", arguments));
                Check.True(workshop.Output.Length != 0, "no message");
            }
        });

        check.Test("the common order of two lists", () =>
        {
            Check.Equal("0 1 2", string.Join(" ", CommonOrder.Longest(new[] { 0, 1, 2 })), "in order");
            Check.Equal("", string.Join(" ", CommonOrder.Longest(new[] { -1, -1 })), "nothing in common");
            Check.Equal("1 3 4", string.Join(" ", CommonOrder.Longest(new[] { 5, 0, -1, 1, 2 })), "one moved");

            // Two of the same length: positions 0 1 and not 2 3, or any mix.
            Check.Equal("2 3", string.Join(" ", CommonOrder.Longest(new[] { 2, 3, 0, 1 })), "the least positions");
            var random = new Random(5);
            for (int round = 0; round < 2000; round++)
            {
                int[] order = Enumerable.Range(0, 8).OrderBy(_ => random.Next()).Select(place => random.Next(5) == 0 ? -1 : place).ToArray();
                Check.Equal(BestByTrying(order), string.Join(" ", CommonOrder.Longest(order).Select(index => order[index])), "for " + string.Join(" ", order));
            }
        });
    }

    private static Setup[] Setups() => new[]
    {
        new Setup { Id = "root", Table = Table, HasShifted = true },
        new Setup
        {
            Id = "tailored",
            Table = Table.Replace("0062 ; [.12.20.2]", "0062 ; [.15.21.2]") + "0064 0063 ; [.18.20.2]\n",
            HasShifted = true,
            Base = "root",
        },
    };

    private static string BestByTrying(int[] order)
    {
        var best = new List<int>();
        for (int mask = 0; mask < 1 << order.Length; mask++)
        {
            var chosen = Enumerable.Range(0, order.Length).Where(i => (mask >> i & 1) != 0).Select(i => order[i]).ToList();
            bool ascends = chosen.TrueForAll(place => place >= 0) && chosen.Zip(chosen.Skip(1)).All(pair => pair.First < pair.Second);
            if (ascends && (chosen.Count > best.Count || (chosen.Count == best.Count && chosen.Zip(best).FirstOrDefault(pair => pair.First != pair.Second) is var first && first.First < first.Second)))
            {
                best = chosen;
            }
        }

        return string.Join(" ", best);
    }

    private static string Copy(Workshop workshop, string folder)
    {
        string copy = workshop.NewFolder();
        foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(copy, Path.GetRelativePath(folder, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        return copy;
    }

    private static void SameFiles(string first, string second, params string[] parts)
    {
        foreach (string part in parts)
        {
            string[] names = Directory.GetFiles(Path.Combine(first, part)).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal).ToArray();
            Check.True(names.Length != 0, "there is nothing in " + part);
            foreach (string name in names)
            {
                Check.True(
                    File.ReadAllBytes(Path.Combine(first, part, name)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(second, part, name))),
                    part + "/" + name + " differs");
            }
        }
    }
}
