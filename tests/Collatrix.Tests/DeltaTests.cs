// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Text;

namespace Collatrix.Tests;

/// <summary>Delta tables (section 2.5), each against the equivalent full text written out by hand.</summary>
internal static class DeltaTests
{
    private const string Base =
        "@source the base\n@backwards 2\n@case-first upper\n@reorder-leads 10>20 20>10\n@position 2\n@variable-top 5\n"
        + "@contractions discontiguous\n@implicitweights 1..2; FB00\n@implicitweights 5..6; FB01\n@han-core 4E00\n"
        + "@backwards-chars 1 0061\n@backwards-chars 2 0062\n@reorder-prevowels 0E40 ; 0E01\n";

    private const string BaseMappings = "0061 ; [.1001.1.1]\n0062 ; [.2001.1.1]\n0061 0062 ; [.2002.1.1]\n0063 | 0061 ; [.2003.1.1]\n";

    public static void Run(Check check, CollationTable ducet)
    {
        var baseTable = Full(Base + BaseMappings);

        check.Test("delta: mappings replaced, added and removed", () =>
        {
            Gives(baseTable, "@source new\n0061 ; [*7.1.1][.8.0.0]\n0063 | 0062 ; [.9.1.1]",
                Base.Replace("the base", "new") + BaseMappings.Replace("0061 ; [.1001.1.1]\n0062", "0061 ; [*7.1.1][.8.0.0]\n0062") + "0063 | 0062 ; [.9.1.1]");
            Gives(baseTable, "@source the base\n@remove 61", Base + BaseMappings.Substring(19));
            Gives(baseTable, "@source the base\n@remove 0061 0062\n@remove 63|61", Base + "0061 ; [.1001.1.1]\n0062 ; [.2001.1.1]");
        });

        check.Test("delta: directives replaced", () =>
        {
            Gives(baseTable, "@source the base\n@case-first lower", Base.Replace("@case-first upper\n", "") + BaseMappings);
            Gives(baseTable, "@source the base\n@case-first off", Base.Replace("upper", "off") + BaseMappings);
            Gives(baseTable, "@source the base\n@contractions contiguous", Base.Replace("@contractions discontiguous\n", "") + BaseMappings);
            Gives(baseTable, "@source the base\n@unmapped uca 1234", Base + "@unmapped uca 1234\n" + BaseMappings);
            Gives(baseTable, "@source the base\n@reorder-leads 30>31 31>30", Base.Replace("10>20 20>10", "30>31 31>30") + BaseMappings);
            Gives(baseTable, "@source the base\n@reorder-leads 10>10", Base.Replace("@reorder-leads 10>20 20>10\n", "") + BaseMappings);
            Gives(baseTable, "@source the base\n@implicitweights 9; FB05", Base.Replace("@implicitweights 1..2; FB00\n@implicitweights 5..6; FB01", "@implicitweights 9; FB05") + BaseMappings);
            Gives(baseTable, "@source the base\n@backwards-chars 2 0070", Base.Replace("2 0062", "2 0070") + BaseMappings);
            Gives(baseTable, "@source the base\n@backwards-chars 3 0070", Base + "@backwards-chars 3 0070\n" + BaseMappings);
            Gives(baseTable, "@source the base\n@reorder-prevowels 0E40", Base.Replace("0E40 ; 0E01", "0E40") + BaseMappings);
            Gives(baseTable, "@source the base\n@position 3\n@variable-top 6\n@han-core 4E01\n@han-other 5\n@levels 3",
                Base.Replace("position 2", "position 3").Replace("top 5", "top 6").Replace("4E00", "4E01") + "@han-other 5\n" + BaseMappings);
        });

        check.Test("delta: directives unset", () =>
        {
            foreach (string name in new[] { "backwards", "case-first", "reorder-leads", "position", "variable-top", "contractions", "han-core", "reorder-prevowels", "implicitweights", "backwards-chars 1", "backwards-chars 2" })
            {
                var kept = new StringBuilder();
                foreach (string line in Base.Split('\n'))
                {
                    kept.Append(line.StartsWith("@" + name + " ", StringComparison.Ordinal) ? "" : line + "\n");
                }

                Check.True(kept.Length < Base.Length, "nothing was left out for " + name);
                Gives(baseTable, "@source the base\n@unset " + name, kept + BaseMappings);
            }

            // What the base does not have can be unset, and so can what has nothing to go back to.
            Gives(baseTable, "@source the base\n@unset compare\n@unset key\n@unset unmapped\n@unset han-other\n@unset backwards-chars 3", Base + BaseMappings);
        });

        check.Test("delta: an empty one copies the base, but for its source", () =>
            Gives(baseTable, "", Base.Replace("@source the base\n", "") + BaseMappings));

        check.Test("delta: widths are those of the result", () =>
        {
            const string Wide = "0070 ; [.10000000.1.1]";
            Gives(baseTable, "@source the base\n" + Wide, Base + BaseMappings + Wide);
            var wide = Delta(baseTable, Wide);
            Check.Equal("1001.1.C001.0", RuleTests.Show(wide.Bind().Elements("a".AsSpan())), "lead byte at 32 bits");
            Check.Equal("2001.1.C001.0", RuleTests.Show(baseTable.Bind().Elements("a".AsSpan())), "lead byte at 16 bits");
            Check.Equal("2001.1.C001.0", RuleTests.Show(Delta(wide, "@remove 0070").Bind().Elements("a".AsSpan())), "lead byte back at 16 bits");
        });

        check.Test("delta: over a base that came from a delta", () =>
        {
            var middle = Delta(baseTable, "0070 ; [.5.1.1]\n@remove 0062\n@case-first off");
            Gives(middle, "@source the base\n@base-mappings 4\n0062 ; [.2001.1.1]\n@remove 0070\n@case-first upper", Base + BaseMappings);
        });

        check.Test("delta: the base is checked", () =>
        {
            Delta(baseTable, "@base-mappings 4");
            foreach (string lines in new[] { "@base-mappings 3", "@base-mappings", "@base-mappings -4", "@base-mappings 4 4", "@base-mappings 0x4", "@base-mappings 99999999999999999999999", "@base-mappings 4\n@base-mappings 4" })
            {
                RejectsDelta(baseTable, lines);
            }

            TableFormatTests.Rejects(NormalizationTests.Table("@base x"), "a delta without a base");
            TableFormatTests.Rejects(NormalizationTests.Table(BaseMappings), "a full table over a base", baseTable);
            CollationTable.Load(TableWriter.Compress(NormalizationTests.Table("@base")), baseTable);
        });

        check.Test("delta: load errors", () =>
        {
            foreach (string lines in new[]
            {
                "@remove", "@remove 0070", "@remove 0062 | 0061", "@remove 0061 0062 0063", "@remove 0061\n@remove 61",
                "@remove 0061\n0061 ; [.1.1.1]", "0061 ; [.1.1.1]\n0061 ; [.1.1.1]", "@remove 0061 ;", "@remove 0063 | 0061 0062",
                "@base y", "@levels 4", "@levels 3\n@levels 3", "0061 ; [.1.1.1.1]", "@position 4", "@backwards-chars 4 0061",
                "@reorder-leads 10>11", "@unset", "@unset @backwards", "@unset nothing", "@unset format", "@unset levels", "@unset source",
                "@unset end", "@unset base", "@unset base-mappings", "@unset remove", "@unset unset", "@unset backwards 2", "@unset backwards-chars",
                "@unset backwards-chars 0", "@unset backwards-chars 4", "@unset backwards-chars 1 2", "@unset backwards\n@unset backwards",
                "@unset backwards-chars 1\n@unset backwards-chars 1", "@unset compare\n@compare levels", "@key levels\n@unset key",
                "@unset case-first\n@case-first lower", "@unset backwards-chars 1\n@backwards-chars 1 0061",
                "@implicitweights 1; FB00\n@unset implicitweights", "@unset backwards\n@backwards 2", "@end",
            })
            {
                RejectsDelta(baseTable, lines);
            }

            // The same directive for another level is another directive.
            Delta(baseTable, "@unset backwards-chars 1\n@backwards-chars 2 0061\n@unset backwards-chars 3");
        });

        check.Test("delta: the base is not changed", () =>
            Check.True(baseTable.IsSameAs(Full(Base + BaseMappings)), "the base is another table now"));

        check.Test("delta: over DUCET", () =>
        {
            var changed = CollationTable.Load(NormalizationTests.Table("@base DUCET\n@base-mappings " + ducet.MappingCount + "\n0061 ; [.5F0D.20.2]\n@remove 0062"), ducet);
            Check.Equal(ducet.MappingCount - 1, changed.MappingCount, "mappings");
            Check.Equal(1, changed.Bind().Compare("a", "z"), "a against z in the changed table");
            Check.Equal(-1, ducet.Bind().Compare("a", "z"), "a against z in DUCET");
        });
    }

    private static CollationTable Full(string lines) => CollationTable.Load(NormalizationTests.Table(lines));

    private static CollationTable Delta(CollationTable baseTable, string lines) =>
        CollationTable.Load(NormalizationTests.Table("@base the base\n" + lines), baseTable);

    private static void Gives(CollationTable baseTable, string delta, string equivalent)
    {
        var expected = Full(equivalent);
        var actual = Delta(baseTable, delta);
        Check.True(expected.IsSameAs(actual) && actual.IsSameAs(expected), "wrong result for: " + delta.Replace("\n", "\\n"));
        foreach (string text in new[] { "ab", "ba\u0301", "caab\u0301x", "\u0E40\u0E01\u4E00\u0005", "ppq" })
        {
            byte[] key = expected.Bind().Key(text.AsSpan());
            Check.True(key.AsSpan().SequenceEqual(actual.Bind().Key(text.AsSpan())), "another key for " + text + " after: " + delta);
        }
    }

    private static void RejectsDelta(CollationTable baseTable, string lines) =>
        TableFormatTests.Rejects(NormalizationTests.Table("@base the base\n" + lines), lines.Replace("\n", "\\n"), baseTable);
}
