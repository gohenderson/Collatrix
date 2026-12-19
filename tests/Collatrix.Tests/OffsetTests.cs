// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Text;

namespace Collatrix.Tests;

/// <summary>The units each element is reported to come from, and the group marks (section 9).</summary>
internal static class OffsetTests
{
    public static void Run(Check check)
    {
        const string Table =
            "0061 ; [.10.1.1][.11.0.0]\n0062 ; [.20.1.1][+21.0.0]\n0301 ; [.0.3.1]\n0323 ; [.0.4.1]\n0065 ; [.15.1.1]\n"
            + "0061 0301 ; [.40.1.1]\n@contractions discontiguous\n0062 0061 ; [.50.1.1]\n0065 | 0062 ; [.60.1.1]\n"
            + "0E40 ; [.70.1.1]\n0E01 ; [.71.1.1]\n0E01 0E40 ; [.72.1.1]\n0E02 ; [.73.1.1]\n@reorder-prevowels 0E40 ; 0E01 0E02";

        check.Test("offsets and group marks", () =>
        {
            Offsets(Table, "ab", "+10@0-1 11@0-1 +20@1-2 +21@1-2");
            Offsets(Table, "xba", "+FBC0@0-1 8078@0-1 +50@1-3");
            Offsets(Table, "\uD83D\uDE00e", "+FBC3@0-2 F600@0-2 +15@2-3");
            Offsets(Table, "\u00E9e", "+15@0-1 +0@0-1 +15@1-2");
            Offsets(Table, "e\u0301\u0323", "+15@0-1 +0@2-3 +0@1-2");

            // A prefix context reports only the code point it is for.
            Offsets(Table, "eb", "+15@0-1 +60@1-2");

            // A discontiguous match covers what lies between its parts.
            Offsets(Table, "a\u0323\u0301e", "+40@0-3 +0@1-2 +15@3-4");

            // Moved pre-vowels, alone and inside a contraction.
            Offsets(Table, "\u0E40\u0E02", "+73@1-2 +70@0-1");
            Offsets(Table, "e\u0E40\u0E01", "+15@0-1 +72@1-3");
            Offsets(Table, "", "");
        });

        check.Test("the iterator agrees with the list", () =>
        {
            var bound = CollationTable.Load(NormalizationTests.Table(Table)).Bind();
            string text = "ab\u0323\u0301xyz" + new string('\u0301', 200) + "e\u0E40\u0E01";
            var elements = bound.Elements(text.AsSpan());
            var iterator = bound.IterateElements(text.AsSpan());
            int count = 0;
            while (iterator.MoveNext())
            {
                Check.True(elements[count] == iterator.Current, "element " + count + " differs");
                count++;
            }

            iterator.Dispose();
            Check.Equal(elements.Length, count, "number of elements");
        });
    }

    private static void Offsets(string lines, string text, string expected)
    {
        var shown = new StringBuilder();
        var iterator = CollationTable.Load(NormalizationTests.Table(lines)).Bind().IterateElements(text.AsSpan());
        while (iterator.MoveNext())
        {
            shown.Append(shown.Length == 0 ? "" : " ").Append(iterator.Current.BeginsGroup ? "+" : "")
                .Append(iterator.Current.Primary.ToString("X")).Append('@').Append(iterator.Start).Append('-').Append(iterator.End);
        }

        iterator.Dispose();
        Check.Equal(expected, shown.ToString(), "offsets in " + Check.Hex(text));
    }
}
