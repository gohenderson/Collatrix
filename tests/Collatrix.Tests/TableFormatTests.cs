// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Text;

namespace Collatrix.Tests;

/// <summary>The table file format: what loads, what it means, and every load error of section 2.</summary>
internal static class TableFormatTests
{
    private static readonly string[] BadLines =
    {
        // Mappings.
        "0061", "0061 ;", "0061 ; # nothing", "; [.1.1.1]", "110000 ; [.1.1.1]", "XYZ ; [.1.1.1]", "-61 ; [.1.1.1]",
        "0061 ; .1.1.1", "0061 ; [.1.1.1", "0061 ; [1.1.1]", "0061 ; []", "0061 ; [.]", "0061 ; [.1..1]", "0061 ; [.1.1.]",
        "0061 ; [.1.1.1] x", "0061 ; [. 1.1.1]", "0061 ; [.1.1 .1]", "0061 ; [.100000000.1.1]", "0061 ; [+*1.1.1]",
        "0061 ; [.1.1.1.0]", "0061 ; [.1.1.1.1]", "@levels 4\n0061 ; [.1.1.1.1.1]",
        "0061 ; [.1.1.1]\n0061 ; [.1.1.1]", "0061 0062 ; [.1.1.1]\n61 62 ; [.2.1.1]",
        "0062 | 0061 ; [.1.1.1]\n62 | 61 ; [.1.1.1]", "0062 | 0061 0063 ; [.1.1.1]", "| 0061 ; [.1.1.1]",
        "0062 | ; [.1.1.1]", "0063 | 0062 | 0061 ; [.1.1.1]", "0061 ; [.1.1.1] ; [.1.1.1]",
        "0061\r ; [.1.1.1]", "0061\u00A0; [.1.1.1]",

        // Directives in general.
        "@", "@unknown", "@unknown 1", "@Levels 3", "@format collatrix 0", "@source a\n@source a", "@source\n@source",
        "@levels 3\n@levels 3", "@levels", "@levels 2", "@levels 5", "@levels 3 3", "@levels three",
        "@unmapped", "@unmapped none", "@unmapped uca XYZ", "@unmapped uca FBC0 1", "@unmapped uca 100000000",
        "@unmapped uca\n@unmapped uca", "@compare", "@compare weights", "@compare levels\n@compare levels",
        "@key", "@key bytes", "@key levels\n@key levels",
        "@backwards", "@backwards 1", "@backwards 3", "@backwards 2\n@backwards 2",
        "@contractions", "@contractions none", "@contractions contiguous\n@contractions discontiguous",
        "@case-first", "@case-first on", "@case-first off\n@case-first upper",
        "@variable-top", "@variable-top G", "@variable-top 1\n@variable-top 1",
        "@position", "@position 0", "@position 4", "@position 5", "@position 1 2", "@position 1\n@position 2",

        // Sets and ranges.
        "@backwards-chars", "@backwards-chars 2", "@backwards-chars 0 0061", "@backwards-chars 4 0061", "@backwards-chars 5 0061",
        "@backwards-chars 2 0062..0061", "@backwards-chars 2 0061..", "@backwards-chars 2 ..0061", "@backwards-chars 2 0061.0062",
        "@backwards-chars 2 0061...0062", "@backwards-chars 2 110000", "@backwards-chars 2 0061\n@backwards-chars 2 0062",
        "@reorder-prevowels", "@reorder-prevowels ;", "@reorder-prevowels 0E40 ;", "@reorder-prevowels ; 0E01",
        "@reorder-prevowels 0E40 ; 0E01 ; 0E02", "@reorder-prevowels 0E40\n@reorder-prevowels 0E41",
        "@han-core", "@han-core 2..1", "@han-core 1\n@han-core 2", "@han-other", "@han-other X", "@han-other 1\n@han-other 2",
        "@implicitweights", "@implicitweights 1..2", "@implicitweights 1..2;", "@implicitweights ; FB00", "@implicitweights 2..1; FB00",
        "@implicitweights 1..2 3; FB00", "@implicitweights 1..2; FB00 1",

        // Lead bytes.
        "@reorder-leads", "@reorder-leads 10", "@reorder-leads 10>", "@reorder-leads >10", "@reorder-leads 10>11",
        "@reorder-leads 10>11 10>12 11>10 12>10", "@reorder-leads 10>11 11>11", "@reorder-leads 10>10 10>10", "@reorder-leads 100>100",
        "@reorder-leads 00>00", "@reorder-leads 00>10 10>00", "@reorder-leads 10>11 11>12", "@reorder-leads 1>2 2>1\n@reorder-leads 1>2 2>1",

        // What only a delta table may have.
        "@base", "@base x", "@remove 0061", "@unset backwards", "@base-mappings 1",
    };

    public static void Run(Check check, byte[] ducetFile)
    {
        check.Test("load errors of sections 2.1 and 2.2", () =>
        {
            foreach (string lines in BadLines)
            {
                var fault = Rejects(NormalizationTests.Table(lines), lines.Replace("\n", "\\n"));
                Check.True(fault.Message.Length > 10, "no message for: " + lines);
            }
        });

        check.Test("load errors name the line", () =>
        {
            Check.Equal(4, Rejects(NormalizationTests.Table("# one\n\n@levels 9"), "levels").Line, "line");
            Check.Equal(2, Rejects(NormalizationTests.Table("0061 ; [.1.1.1.1]\n@levels 3"), "weights").Line, "line");
            Check.Equal(2, Rejects(NormalizationTests.Table("@position 4\n@levels 3"), "position").Line, "line");
        });

        check.Test("the format line", () =>
        {
            foreach (string text in new[] { "", "@end\n", "@format\n@end", "@format collatrix\n@end", "@format collatrix 1\n@end", "@format other 0\n@end", "@format collatrix 0 0\n@end" })
            {
                Rejects(Encoding.UTF8.GetBytes(text), text);
            }

            // It need not come first.
            CollationTable.Load(Encoding.UTF8.GetBytes("0061 ; [.1.1.1]\n@format collatrix 0\n@end"));
        });

        check.Test("UTF-8 and the byte order mark", () =>
        {
            const string Table = "@format collatrix 0\n@source \u00E9\u4E00 # \u00E9\n0061 ; [.1.1.1]\n@end\n";
            byte[] plain = Encoding.UTF8.GetBytes(Table);
            Check.Equal("\u00E9\u4E00", CollationTable.Load(plain).Source, "source");
            Check.Equal("\u00E9\u4E00", CollationTable.Load(Join(new byte[] { 0xEF, 0xBB, 0xBF }, plain)).Source, "source after a mark");
            Rejects(Join(new byte[] { 0xEF, 0xBB, 0xBF, 0xEF, 0xBB, 0xBF }, plain), "two marks");

            byte[] bad = { (byte)'#', (byte)' ', 0xFF, 0xC3, (byte)'\n' };
            CollationTable.Load(Join(bad, plain));
            Rejects(Join(new byte[] { 0xC3, (byte)'\n' }, plain), "bad bytes as a mapping");
            Rejects(Join(Join(Encoding.ASCII.GetBytes("@source "), new byte[] { 0xC3, (byte)'\n' }), Encoding.ASCII.GetBytes("@format collatrix 0\n@end")), "bad bytes in @source");
        });

        check.Test("spacing, case, comments and line ends", () =>
        {
            var tidy = CollationTable.Load(NormalizationTests.Table(
                "@levels 4\n0061 0062 ; [.00AB.0.0.1][*0002.0.0.0]\n0063 | 0064 ; [.1.2.3.4][*+5.6.7.8]\n@source a b"));
            var loose = CollationTable.Load(Encoding.ASCII.GetBytes(
                "\t# first\r\n  @format \t collatrix   0  \r\n\r\n61 \t 62;[.aB.0.0.1] [*2]# c\r\n 63|64;  [+1.2.3.4] [*+5.6.7.8]\r\n"
                + "@source \t a b \t#not this\r\n@levels\t4\r\n@end \t # done\r\n\r\n# after\r\n"));
            Check.True(tidy.IsSameAs(loose), "the two tables differ");
        });

        check.Test("the end marker", () =>
        {
            const string Start = "@format collatrix 0\n0061 ; [.1.1.1]\n";
            foreach (string end in new[] { "@end", "@end\n", "@end\r\n", "@end\r", "@end # c", "@end\n\n# c\n \t\n" })
            {
                CollationTable.Load(Encoding.ASCII.GetBytes(Start + end));
            }

            foreach (string end in new[] { "", "@en", "#@end", "@end x", "@end 1\n", "@end\n@end", "@end\n@source x", "@end\n0062 ; [.1.1.1]", "@end\n# c\n@end" })
            {
                Rejects(Encoding.ASCII.GetBytes(Start + end), end);
            }
        });

        check.Test("DUCET cut short never loads", () =>
        {
            foreach (int near in new[] { 0, 20, 400, 50000, 1000000, 2000000, ducetFile.Length - 12 })
            {
                int lineEnd = Array.IndexOf(ducetFile, (byte)'\n', near) + 1;
                foreach (int length in new[] { lineEnd, lineEnd + 3 })
                {
                    if (length < ducetFile.Length - 2)
                    {
                        byte[] cut = ducetFile.AsSpan(0, length).ToArray();
                        Rejects(cut, "cut at " + length);
                        Rejects(TableWriter.Compress(cut), "cut at " + length + ", compressed");
                    }
                }
            }

            byte[] whole = TableWriter.Compress(ducetFile);
            foreach (int length in new[] { 2, 10, 17, 18, 100, whole.Length / 2, whole.Length - 9, whole.Length - 8, whole.Length - 4, whole.Length - 1 })
            {
                Rejects(whole.AsSpan(0, length).ToArray(), "gzip cut at " + length);
            }
        });

        check.Test("gzip", () =>
        {
            byte[] text = NormalizationTests.Table("@source x\n0061 ; [.1.1.1]");
            byte[] gzip = TableWriter.Compress(text);
            Check.True(CollationTable.Load(text).IsSameAs(CollationTable.Load(gzip)), "the compressed table differs");
            Rejects(TableWriter.Compress(gzip), "a gzip of a gzip");
            Rejects(TableWriter.Compress(Encoding.ASCII.GetBytes("not a table")), "not a table");
            Rejects(new byte[] { 0x1F, 0x8B }, "only the first two bytes");
            Rejects(Join(gzip, new byte[] { 0 }), "a byte after the member");

            // Two copies of one member are left out: a decompressor that stops after the first gives
            // the right text, and the trailer at the end of the file matches it. Section 2.4 allows
            // an engine to load such a file.
            Rejects(Join(gzip, TableWriter.Compress(NormalizationTests.Table("@source y"))), "two members");
            for (int at = gzip.Length - 8; at < gzip.Length; at++)
            {
                byte[] damaged = (byte[])gzip.Clone();
                damaged[at] ^= 1;
                Rejects(damaged, "a damaged trailer");
            }

            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(path, gzip);
                Check.Equal("x", CollationTable.Load(path).Source, "source read from a file");
            }
            finally
            {
                File.Delete(path);
            }
        });

        check.Test("settings that do not suit are refused when bound", () =>
        {
            var three = CollationTable.Load(NormalizationTests.Table("0061 ; [.1.1.1]"));
            var four = CollationTable.Load(NormalizationTests.Table("@levels 4\n0061 ; [.1.1.1.1]"));
            Refuses(three, new CollationSettings { Strength = 0 });
            Refuses(three, new CollationSettings { Strength = (Strength)6 });
            Refuses(three, new CollationSettings { Decomposition = (Decomposition)3 });
            Refuses(four, new CollationSettings { Shifted = true });
            three.Bind(new CollationSettings { Shifted = true });

            var defaults = new CollationSettings();
            Check.Equal(Strength.Tertiary, defaults.Strength, "default strength");
            Check.Equal(Decomposition.Canonical, defaults.Decomposition, "default decomposition");
            Check.True(!defaults.Shifted && defaults.Backwards is null, "default shifted or backwards");
        });
    }

    public static TableFormatException Rejects(byte[] data, string what, CollationTable? baseTable = null)
    {
        try
        {
            _ = baseTable is null ? CollationTable.Load(data) : CollationTable.Load(data, baseTable);
        }
        catch (TableFormatException fault)
        {
            return fault;
        }

        throw new CheckFailure("this loaded, and should not: " + what);
    }

    public static byte[] Join(byte[] first, byte[] second)
    {
        var joined = new byte[first.Length + second.Length];
        first.CopyTo(joined, 0);
        second.CopyTo(joined, first.Length);
        return joined;
    }

    private static void Refuses(CollationTable table, CollationSettings settings)
    {
        try
        {
            table.Bind(settings);
        }
        catch (ArgumentException)
        {
            return;
        }

        throw new CheckFailure("settings were accepted that should not be");
    }
}
