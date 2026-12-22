// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;
using Collatrix.Tests;

namespace Collatrix.TableGenerator.Tests;

/// <summary>The hand-made tables of generator SPEC.md section 11.2, each in a simulated host.</summary>
internal static class HandMadeTests
{
    /// <summary>Letters a to e in two cases, o with a stroke, marks, and an ignorable code point.</summary>
    private const string Letters =
        """
        0061 ; [.10.20.2]
        0041 ; [.10.20.8]
        0062 ; [.12.20.2]
        0042 ; [.12.20.8]
        0063 ; [.14.20.2]
        0043 ; [.14.20.8]
        0064 ; [.16.20.2]
        0065 ; [.18.20.2]
        006F ; [.20.20.2]
        004F ; [.20.20.8]
        00F8 ; [.20.20.2][.0.2F.2]
        0300 ; [.0.25.2]
        0301 ; [.0.24.2]
        0323 ; [.0.42.2]
        034F ; [.0.0.0]

        """;

    /// <summary>The same without anything that is completely ignorable.</summary>
    private static readonly string Solid = Letters.Replace("034F ; [.0.0.0]\n", "");

    public static void Run(Check check, Workshop workshop)
    {
        check.Test("letters, cases and marks", () => Recovers(workshop, new Setup { Table = Letters }));

        check.Test("extra secondary weights: between, below and above the marks", () =>
        {
            string folder = Recovers(workshop, new Setup
            {
                Table = Letters + "0111 ; [.16.20.2][.0.30.2]\n0256 ; [.16.20.2][.0.24.2][.0.42.2]\n0257 ; [.16.20.2][.0.22.2]\n0268 ; [.18.20.2][.0.50.2]\n"
                    + "00E6 ; [.10.20.4][.0.50.4][.18.20.4]\n0153 ; [.20.20.4][.0.2F.4][.18.20.4]\n01DF ; [.16.20.2][.0.24.2]",
            });
            var mappings = TableView.Of(folder).Mappings;
            Check.Equal(2, mappings["00F8"].Length, "elements of 00F8");
            Check.Equal(3, mappings["0256"].Length, "elements of 0256");
            Check.True(!TableView.HasPrimary(mappings["00E6"][1]), "00E6 has its extra weight in another place");
        });

        check.Test("marks worth two, and marks that differ at level 3", () =>
        {
            string folder = Recovers(workshop, new Setup { Table = Letters + "FC5E ; [.0.24.1A][.0.42.1A]\n0341 ; [.0.24.4]\n0342 ; [.0.60.2]" });
            Check.Equal(2, TableView.Of(folder).Mappings["FC5E"].Length, "elements of FC5E");
        });

        check.Test("expansions of two and three primaries", () => Recovers(workshop, new Setup
        {
            Table = Letters + "00E6 ; [.10.20.4][.18.20.4]\n00C6 ; [.10.20.A][.18.20.A]\n01C6 ; [.16.20.4][.10.20.4][.18.20.4]\n"
                + "A733 ; [.10.20.4][.10.20.4]\n01F3 ; [.14.20.2][.12.20.8]",
        }));

        check.Test("a primary that only an expansion has", () =>
        {
            string folder = Recovers(workshop, new Setup { Table = Letters + "00E6 ; [.10.20.4][.13.20.4]\n01C6 ; [.10.20.4][.19.20.4]\n01F3 ; [.14.20.4][.8.20.4]" });
            Check.True(File.ReadAllText(Path.Combine(folder, "report.txt")).Contains("hidden atoms: 3"), "not three hidden atoms");
        });

        check.Test("contractions of two and three code points", () => Recovers(workshop, new Setup
        {
            // 0063 0064 begins one of three code points and is none itself; only the seed finds it.
            Table = Letters + "0063 006F ; [.15.20.2]\n0043 006F ; [.15.20.8]\n0063 006F 0065 ; [.15.20.2][.10.20.2]\n0064 0064 ; [.16.20.2][.0.2F.2]\n"
                + "0063 0064 0065 ; [.11.20.2]",
            Seeds = new[] { "0063 0064 0065" },
        }));

        check.Test("contractions on a host without an ignorable code point", () => Recovers(workshop, new Setup
        {
            Table = Solid + "0063 006F ; [.15.20.2]\n0043 006F ; [.15.20.8]\n0063 006F 0065 ; [.11.20.2]\n0064 0065 ; [.21.20.2]",
        }));

        check.Test("a composed letter with a primary of its own", () =>
        {
            string folder = Recovers(workshop, new Setup { Table = Letters + "006F 0308 ; [.22.20.2]\n004F 0308 ; [.22.20.8]\n0308 ; [.0.29.2]", Extra = "00F6 00D6" });
            Check.True(!TableView.Of(folder).Mappings.ContainsKey("00F6"), "00F6 is mapped, though the engine never looks it up");
        });

        check.Test("discontiguous contractions", () => Recovers(workshop, new Setup
        {
            Table = Letters + "@contractions discontiguous\n006F 0301 ; [.11.20.2]\n004F 0301 ; [.11.20.8]\n0327 ; [.0.30.2]",
            Seeds = new[] { "006F 0301", "004F 0301" },
        }));

        check.Test("contiguous contractions that end in a mark", () => Recovers(workshop, new Setup
        {
            Table = Letters + "006F 0301 ; [.11.20.2]\n004F 0301 ; [.11.20.8]\n0327 ; [.0.30.2]",
            Seeds = new[] { "006F 0301", "004F 0301" },
        }));

        check.Test("a prefix context", () => Recovers(workshop, new Setup { Table = Letters + "0064 | 0065 ; [.15.20.2]\n006F | 0063 ; [.14.20.2][.0.2F.2]" }));

        check.Test("a prefix context where the contraction form fails", () =>
        {
            // After d, e has another primary and can still begin the contraction e c.
            const string Table = Letters + "0064 | 0065 ; [.18.20.2][.0.2F.2]\n0065 0063 ; [.30.20.2]\n0064 0065 0063 ; [.16.20.2][.31.20.2]";
            var setup = new Setup { Table = Table };
            string run = workshop.Prepare(setup);
            string folder = workshop.NewFolder();
            Check.Equal(0, workshop.Generate(run, folder, workshop.AdapterFor(run)), "exit code\n" + Workshop.Shorten(Path.Combine(folder, "report.txt")));
        });

        check.Test("@backwards 2", () =>
        {
            string folder = Recovers(workshop, new Setup { Table = Letters + "@backwards 2\n00E6 ; [.10.20.4][.18.20.4]\n0153 ; [.20.20.4][.0.2F.4][.18.20.4]" });
            Check.Equal("2", TableView.Of(folder).Value("@backwards"), "@backwards");
        });

        check.Test("@backwards 2 when only marks have secondary weights", () =>
        {
            string folder = Recovers(workshop, new Setup { Table = Letters.Replace("00F8 ; [.20.20.2][.0.2F.2]\n", "") + "@backwards 2" });
            Check.Equal("2", TableView.Of(folder).Value("@backwards"), "@backwards");
        });

        check.Test("@backwards-chars 2 on one script", () =>
        {
            const string Greek = "03B1 ; [.40.20.2]\n03AC ; [.40.28.2]\n03B2 ; [.41.20.2]\n03D0 ; [.41.28.2]\n03B3 ; [.42.20.2]\n03D2 ; [.42.28.2]\n";
            string folder = Recovers(workshop, new Setup
            {
                Table = Letters + Greek + "@backwards-chars 2 03AC 03B1..03B3 03D0 03D2",
                Decomposition = "none",
            });
            Check.Equal("2 03AC 03B1..03B3 03D0 03D2", TableView.Of(folder).Value("@backwards-chars"), "@backwards-chars");
        });

        check.Test("@reorder-prevowels with followers", () =>
        {
            string folder = Recovers(workshop, new Setup { Table = Letters + Thai + "@reorder-prevowels 0E40..0E41 ; 0E01..0E03" });
            Check.Equal("0E40..0E41 ; 0E01..0E03", TableView.Of(folder).Value("@reorder-prevowels"), "@reorder-prevowels");
        });

        check.Test("@reorder-prevowels before anything else", () =>
        {
            string folder = Recovers(workshop, new Setup { Table = Letters + Thai + "@reorder-prevowels 0E40..0E41" });
            Check.Equal("0E40..0E41", TableView.Of(folder).Value("@reorder-prevowels"), "@reorder-prevowels");
        });

        check.Test("pre-vowels of two scripts become contractions", () =>
        {
            const string Table = Letters + Thai + "0E81 ; [.60.20.2]\n0E82 ; [.61.20.2]\n0EC0 ; [.62.20.2]\n"
                + "0E40 0E01 ; [.50.20.2][.53.20.2]\n0E40 0E02 ; [.51.20.2][.53.20.2]\n0EC0 0E81 ; [.60.20.2][.62.20.2]\n0EC0 0E82 ; [.61.20.2][.62.20.2]";
            string folder = Recovers(workshop, new Setup { Table = Table });
            Check.True(TableView.Of(folder).Value("@reorder-prevowels") is null, "there is a directive");
            Check.True(File.ReadAllText(Path.Combine(folder, "report.txt")).Contains("pre-vowel pairs mapped as contractions: 4\n"), "the report does not count four pairs");
        });

        check.Test("implicit ranges", () =>
        {
            // 4F00 is part of an expansion, 4F10 has a variant with a lesser code point, 4F20 is not in the
            // repertoire, 4F30 is out of order. Only the last two leave gaps.
            string folder = workshop.Conforming(new Setup
            {
                HasShifted = true,
                Table = Letters + Row(0x4E00, 900, 0x400, 0x4F00, 0x4F10, 0x4F20, 0x4F30)
                    + "4F00 ; [.500.20.2]\n3220 ; [.10.20.4][.500.20.4]\n4F10 ; [.510.20.2]\n2F00 ; [.510.20.4]\n4F30 ; [.200.20.2]\nFFFD ; [.FFFD.20.2]",
            });
            var table = TableView.Of(folder);
            var ranges = table.Directives.FindAll(each => each.Name == "@implicitweights").ConvertAll(each => each.Value.Split("; "));
            // FFFD is the only code point of the repertoire in its block, so it fills it (6.4).
            Check.Equal("4E00..4F1F, 4F21..4F2F, 4F31..5183, FFFD", string.Join(", ", ranges.ConvertAll(each => each[0])), "ranges");
            Check.Equal(2, ranges.Select(each => each[1]).Distinct().Count(), "parts");
            Check.True(!table.Mappings.ContainsKey("4E01") && !table.Mappings.ContainsKey("4F00") && !table.Mappings.ContainsKey("4F10"), "the wrong code points are mapped");
            string base_ = ranges[0][1];
            Check.Equal("." + base_ + ".0020.0006 .8110.0000.0000", string.Join(" ", table.Mappings["2F00"]), "2F00, a variant of 4F10");
            string written = string.Join(" ", table.Mappings["3220"]);
            Check.True(written.Contains(" ." + base_ + ".0020.") && written.EndsWith(" .8100.0000.0000", StringComparison.Ordinal), "3220, which uses the primary of 4F00: " + written);
            Check.True(table.Mappings["0061"][0].EndsWith(".0020.0002", StringComparison.Ordinal), "the common weights are not those of the implicit ranges: " + table.Mappings["0061"][0]);
        });

        check.Test("an implicit part ends 8000 code points after its first", () =>
        {
            string folder = workshop.Conforming(new Setup { Table = Letters + Row(0x20000, 300, 0x400) + Row(0x28000, 300, 0x600), More = "  primary-width 32\n" });
            var ranges = TableView.Of(folder).Directives.FindAll(each => each.Name == "@implicitweights").ConvertAll(each => each.Value.Split("; "));
            Check.Equal("20000..2012B, 28000..2812B", string.Join(", ", ranges.ConvertAll(each => each[0])), "ranges");
            Check.True(ranges[0][1] != ranges[1][1], "both parts have the base " + ranges[0][1]);
            Check.True(Convert.ToUInt32(ranges[0][1], 16) >= 0x100000, "the base " + ranges[0][1] + " is not one of 32 bits");
        });

        check.Test("no room below the common weight for implicit ranges", () =>
        {
            // The implicit weight of level 3 is 2, which leaves room for one value below it, and two
            // weights lie below that of 0061.
            string table = (Letters + Row(0x4E00, 300, 0x400)).Replace(".2]", ".9]") + "FF41 ; [.10.20.4]\n24D0 ; [.10.20.3]";
            string folder = workshop.Conforming(new Setup { Table = table });
            Check.True(!TableView.Of(folder).Directives.Exists(each => each.Name == "@implicitweights"), "there are implicit ranges");
            Check.True(File.ReadAllText(Path.Combine(folder, "report.txt")).Contains("so there are no implicit ranges"), "the report does not say why");
        });

        check.Test("letters that no fact orders join the common weight, whatever lies below it", () =>
        {
            // FF41 lies below 0061 at level 3, and uppercase above it. The ideographs are ordered against
            // neither, so they join the common weight of 0061 and qualify for 6.4.
            string table = (Letters + Row(0x4E00, 300, 0x400)).Replace(".2]", ".5]") + "FF41 ; [.10.20.4]";
            var view = TableView.Of(workshop.Conforming(new Setup { Table = table }));
            Check.Equal("4E00..4F2B", string.Join(", ", view.Directives.FindAll(each => each.Name == "@implicitweights").ConvertAll(each => each.Value.Split("; ")[0])), "ranges");
            Check.True(view.Mappings["0061"][0].EndsWith(".0020.0002", StringComparison.Ordinal), "the common weights of 0061 are " + view.Mappings["0061"][0]);
            Check.True(view.Mappings["FF41"][0].EndsWith(".0020.0001", StringComparison.Ordinal), "FF41 is not below the common weight: " + view.Mappings["FF41"][0]);
        });

        check.Test("a part that fills its block is implicit at any size", () =>
        {
            // Extension D, 2B740 to 2B81D: 222 code points.
            var whole = TableView.Of(workshop.Conforming(new Setup { Table = Letters + Row(0x2B740, 222, 0x400) }));
            Check.Equal("2B740..2B81D", string.Join(", ", whole.Directives.FindAll(each => each.Name == "@implicitweights").ConvertAll(each => each.Value.Split("; ")[0])), "ranges");

            // With 2B750 out of order, neither part fills the block, and both are shorter than 256.
            var broken = TableView.Of(workshop.Conforming(new Setup { Table = Letters + Row(0x2B740, 222, 0x400, 0x2B750) + "2B750 ; [.300.20.2]" }));
            Check.True(!broken.Directives.Exists(each => each.Name == "@implicitweights"), "there are implicit ranges");
        });

        check.Test("a run stays within one block", () =>
        {
            // 0061 to 006F come just before the ideographs in the primary order, with lesser code points.
            var table = TableView.Of(workshop.Conforming(new Setup { Table = Letters + Row(0x4E00, 300, 0x400) }));
            Check.True(table.Mappings.ContainsKey("0061") && !table.Mappings.ContainsKey("4E00"), "0061 is not mapped, or 4E00 is");
        });

        check.Test("a tailoring of a base with implicit ranges", () =>
        {
            // From 20000 on, so that the letters, whose code points also increase, are not in the part.
            string root = Letters + Row(0x20000, 900, 0x400);
            string folder = workshop.Conforming(
                new Setup { Id = "root", Table = root },
                new Setup { Id = "tailored", Table = root.Replace("20200 ; [.600.20.2]", "20200 ; [.11.20.2]"), Base = "root" });
            var delta = TableView.Of(folder, "tailored", ".delta");
            Check.Equal("20200", string.Join(", ", delta.Mappings.Keys), "mappings of the delta");
            Check.Equal("20000..201FF, 20201..20383", string.Join(", ", delta.Directives.FindAll(each => each.Name == "@implicitweights").ConvertAll(each => each.Value.Split("; ")[0])), "ranges");
        });

        check.Test("letters without variants share the common weights", () =>
        {
            string folder = Recovers(workshop, new Setup { Table = Letters + "0066 ; [.19.20.2]\n0046 ; [.19.20.8]\nFF46 ; [.19.20.3]" });
            var table = TableView.Of(folder);
            string Lower(string lhs) => table.Mappings[lhs][0].TrimStart('.').Split('.', 2)[1];
            Check.Equal(Lower("0061"), Lower("0065"), "weights of 0061 and 0065");
            Check.Equal(Lower("0061"), Lower("0066"), "weights of 0061 and 0066");
            Check.True(Lower("0066") != Lower("FF46") && Lower("FF46") != Lower("0046"), "variants are merged");
            Check.Equal(3, table.Mappings.Values.SelectMany(each => each).Select(each => each.Split('.')[^1]).Where(each => each.Trim('0').Length != 0).Distinct().Count(), "tertiary weights");
        });

        check.Test("the ignorable code point of the contraction test", () =>
        {
            string Used(string table, string more = "")
            {
                string report = File.ReadAllText(Path.Combine(Recovers(workshop, new Setup { Table = table, More = more }), "report.txt"));
                return report.Substring(report.IndexOf("kept apart by ", StringComparison.Ordinal) + 14, 4);
            }

            string both = Letters + "0000 ; [.0.0.0]\n0001 ; [.0.0.0]\n";
            Check.Equal("0001", Used(both), "with 0000 and others");
            Check.Equal("0000", Used(Solid + "0000 ; [.0.0.0]\n"), "with 0000 alone");
            Check.Equal("034F", Used(both, "  ignorable 034F\n"), "named");
            foreach (var (point, reason) in new[] { ("0302", "is not of combining class 0"), ("0062", "is not completely ignorable") })
            {
                string run = workshop.Prepare(new Setup { Table = both + "0302 ; [.0.0.0]", More = "  ignorable " + point + "\n" });
                string folder = workshop.NewFolder();
                Check.Equal(1, workshop.Generate(run, folder, workshop.AdapterFor(run)), "exit code for " + point);
                Check.True(File.ReadAllText(Path.Combine(folder, "report.txt")).Contains(reason), point + " is not reported as one that " + reason);
            }
        });

        check.Test("U+0000 reaches the host", () =>
        {
            var table = TableView.Of(Recovers(workshop, new Setup { Table = Letters + "0000 ; [.11.20.2]" }));
            Check.True(table.Mappings["0000"][0].Split('.')[1] != "0000", "0000 has no primary");
        });

        check.Test("primary-width", () =>
        {
            // FBC0 is what a table without the directive has.
            Check.Equal(null, TableView.Of(Recovers(workshop, new Setup { Table = Letters, More = "  primary-width 16\n" })).Value("@unmapped"), "@unmapped");
            Check.Equal("uca FBC00000", TableView.Of(Recovers(workshop, new Setup { Table = Letters, More = "  primary-width 32\n" })).Value("@unmapped"), "@unmapped");
        });

        check.Test("variable code points under shifted", () =>
        {
            string folder = Recovers(workshop, new Setup
            {
                HasShifted = true,
                Table = Letters + "0020 ; [*2.20.2]\n0028 ; [*3.20.2]\n0029 ; [*4.20.2]\n0031 ; [.8.20.2]\n2474 ; [*3.20.4][.8.20.4][*4.20.4]\n2488 ; [.8.20.4][*5.20.4]\n"
                    + "2475 ; [*3.20.4][.10.20.4][*4.20.4]\n249C ; [.10.20.4][.18.20.4]\n2026 ; [*2.20.4][*2.20.4]\n0028 0029 ; [*6.20.2]",
            });
            var table = TableView.Of(folder);
            Check.Equal("*.*", string.Concat(table.Mappings["2474"].Select(element => element[0])), "flags of 2474");
            Check.Equal(".*", string.Concat(table.Mappings["2488"].Select(element => element[0])), "flags of 2488, whose last primary is hidden");
            Check.True(table.Value("@variable-top") is not null, "there is no @variable-top");
        });

        check.Test("ignorable and tertiary-only code points", () => Recovers(workshop, new Setup
        {
            Table = Letters + "0001 ; [.0.0.0]\n0302 ; [.0.0.3]\n0303 ; [.0.0.5]\n0304 ; [.0.0.1]\n0305 ; [.0.0.0]",
        }));

        check.Test("engine-decomposition none maps composed letters", () =>
        {
            string folder = Recovers(workshop, new Setup { Table = Letters + "00E1 ; [.10.20.2][.0.24.2]\n00C1 ; [.10.28.8]", Decomposition = "none" });
            Check.True(TableView.Of(folder).Mappings.ContainsKey("00E1"), "00E1 is not mapped");
        });

        check.Test("engine-decomposition full", () => Recovers(workshop, new Setup { Table = Letters, Extra = "00AA 00BA 24D0 00E1", Decomposition = "full" }));

        check.Test("verify I", () =>
        {
            string folder = Recovers(workshop, new Setup { Table = Letters + "0066 ; [.10.20.2]", More = "  verify I\n" });
            Check.True(File.ReadAllText(Path.Combine(folder, "oracles", "test.oracle")).Contains("\n<I "), "nothing differs at level I");
        });

        check.Test("primaries above the unmapped code points", () => Recovers(workshop, new Setup { Table = Letters + "FFFD ; [.FFFD.20.2]" }));

        check.Test("a decomposition that the host orders otherwise is reported", () =>
        {
            string run = workshop.Prepare(new Setup { Table = Letters + "00E1 ; [.30.20.2]", Decomposition = "none" });
            File.WriteAllText(run, File.ReadAllText(run).Replace("engine-decomposition none", "engine-decomposition canonical"));
            string folder = workshop.NewFolder();
            Check.Equal(1, workshop.Generate(run, folder, workshop.AdapterFor(run)), "exit code");
            Check.True(File.ReadAllText(Path.Combine(folder, "report.txt")).Contains("5.1: the host orders 00E1 apart"), "the report does not list it");
        });

        check.Test("a mark that contracts with an anchor does not pass for a letter", () =>
        {
            string run = workshop.Prepare(new Setup { Table = Letters + "0061 030A ; [.22.20.2]\n0041 030A ; [.22.20.8]\n030A ; [.0.29.2]" });
            string folder = workshop.NewFolder();
            Check.Equal(1, workshop.Generate(run, folder, workshop.AdapterFor(run)), "exit code, as the anchor contracts");
            Check.True(File.ReadAllText(Path.Combine(folder, "report.txt")).Contains("Summary\n  test not conforming (0 disagreements)"), "something disagrees:\n" + Workshop.Shorten(Path.Combine(folder, "report.txt")));
        });

        check.Test("a tailoring of a base", () =>
        {
            // One letter moved, one contraction added, one tertiary order changed: four mappings.
            string tailored = Letters.Replace("0064 ; [.16.20.2]", "0064 ; [.11.20.2]").Replace("0063 ; [.14.20.2]", "0063 ; [.14.20.8]")
                .Replace("0043 ; [.14.20.8]", "0043 ; [.14.20.2]") + "0065 0064 ; [.19.20.2]";
            string folder = workshop.Conforming(
                new Setup { Id = "root", Table = Letters },
                new Setup { Id = "tailored", Table = tailored, Base = "root" });
            var delta = TableView.Of(folder, "tailored", ".delta");
            int lines = delta.Mappings.Count + delta.Directives.Count(each => each.Name == "@remove");
            Check.True(lines <= 4 * 3, "the delta has " + lines + " mappings for 4 that the tailoring changes");
            Check.True(
                CollationTable.Load(File.ReadAllBytes(Path.Combine(folder, "tables", "tailored.delta")), CollationTable.Load(Path.Combine(folder, "tables", "root.table")))
                    .IsSameAs(CollationTable.Load(Path.Combine(folder, "tables", "tailored.table"))),
                "the delta gives another table");
            Check.Equal(0, workshop.Run("check", folder), "exit code of check\n" + workshop.Output);
        });
    }

    /// <summary>Code points in a row with primaries in a row, but for some.</summary>
    private static string Row(int first, int count, int primary, params int[] except) => string.Concat(
        Enumerable.Range(first, count).Except(except).Select(point => point.ToString("X4") + " ; [." + (primary + point - first).ToString("X") + ".20.2]\n"));

    private const string Thai =
        "0E01 ; [.50.20.2]\n0E02 ; [.51.20.2]\n0E03 ; [.52.20.2]\n0E40 ; [.53.20.2]\n0E41 ; [.54.20.2]\n";

    /// <summary>
    /// Generates a table and requires no disagreement, the contractions and expansion lengths of the
    /// table it was observed from, and the same direction directives.
    /// </summary>
    private static string Recovers(Workshop workshop, Setup setup)
    {
        string folder = workshop.Conforming(setup);
        var source = new TableView(System.Text.Encoding.UTF8.GetBytes(Workshop.FullTable(setup.Table)));
        var made = TableView.Of(folder);
        Check.Equal(string.Join(", ", source.Contractions()), string.Join(", ", made.Contractions()), "contractions");
        var lengths = made.Lengths();
        foreach (var expected in source.Lengths())
        {
            if (lengths.TryGetValue(expected.Key, out int length))
            {
                Check.Equal(expected.Value, length, "primaries of " + expected.Key);
            }
        }

        foreach (string directive in new[] { "@backwards", "@backwards-chars", "@contractions" })
        {
            // Without a contraction that ends in a mark, nothing tells how they match.
            if (directive != "@contractions" || source.Contractions().Count != 0)
            {
                Check.Equal(source.Value(directive), made.Value(directive), directive);
            }
        }

        Check.Equal(0, workshop.Run("check", folder), "exit code of check\n" + workshop.Output);
        return folder;
    }
}
