// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Text;

namespace Collatrix.Tests;

/// <summary>Each rule of sections 4 to 7 on a small table, with results worked out by hand.</summary>
internal static class RuleTests
{
    private const string Letters =
        "0061 ; [.10.1.1]\n0062 ; [.20.1.1]\n0063 ; [.30.1.1]\n0041 ; [.10.1.2]\n0042 ; [.20.1.2]\n"
        + "002D ; [*5.1.1]\n0300 ; [.0.2.1]\n0301 ; [.0.3.1]\n0323 ; [.0.4.1]\n";

    private static readonly CollationSettings Raw = new() { Decomposition = Decomposition.None };
    private static readonly CollationSettings ShiftedFour = new() { Shifted = true, Strength = Strength.Quaternary };

    public static void Run(Check check, CollationTable ducet)
    {
        check.Test("expansions, ignorables and missing weights", () =>
        {
            Elements("0061 ; [.10.1.1][.11.0.0]\n0062 ; [.0.0.0]\n0063 ; [.7]", "abc", "10.1.1 11.0.0 0.0.0 7.0.0");
            Order("0061 ; [.10.1.1]\n0062 ; [.0.0.0]", "a", "ba", 0);
        });

        check.Test("contractions: the longest contiguous match", () =>
        {
            const string Table = Letters + "0061 0062 ; [.40.1.1]\n0061 0062 0063 0061 ; [.41.1.1]";
            Primaries(Table, "ab", "40");
            Primaries(Table, "abc", "40 30");
            Primaries(Table, "abca", "41");
            Primaries(Table, "abcb", "40 30 20");
            Primaries(Table, "aab", "10 40");
        });

        check.Test("contractions: shorter prefixes need not be mappings", () =>
        {
            Primaries(Letters + "0061 0062 0063 ; [.41.1.1]", "abab", "10 20 10 20");
            Primaries(Letters + "0061 0062 0063 ; [.41.1.1]", "abc", "41");
            Primaries("0078 0061 ; [.41.1.1]\n0061 ; [.10.1.1]", "xaxx", "41 FBC0 8078 FBC0 8078");
        });

        check.Test("contiguous tables do not match over marks", () =>
        {
            Elements(Letters + "0061 0301 ; [.40.1.1]", "a\u0323\u0301", "10.1.1 0.4.1 0.3.1");
            Elements(Letters + "0061 0301 ; [.40.1.1]", "a\u0301", "40.1.1");
        });

        check.Test("discontiguous matches and blocking", () =>
        {
            const string Table = Letters + "@contractions discontiguous\n0061 0301 ; [.40.1.1]";
            Elements(Table, "a\u0323\u0301", "40.1.1 0.4.1");
            Elements(Table, "a\u0300\u0301", "10.1.1 0.2.1 0.3.1");
            Elements(Table, "ab\u0301", "10.1.1 20.1.1 0.3.1");
            Elements(Table, "a\u0323b\u0301", "10.1.1 0.4.1 20.1.1 0.3.1");
        });

        check.Test("a mark that does not extend the match does not end the walk", () =>
        {
            // The example of section 4.3: x y and x y z are mappings, x z is not.
            const string Table = Letters + "@contractions discontiguous\n0061 0301 ; [.40.1.1]\n0061 0301 0323 ; [.41.1.1]";
            Elements(Table, "a\u0323\u0301", "40.1.1 0.4.1");
        });

        check.Test("an extension never passes through a sequence that is no mapping", () =>
        {
            const string Table = Letters + "@contractions discontiguous\n0061 0323 0301 ; [.41.1.1]\n0327 ; [.0.9.1]";
            Elements(Table, "a\u0323\u0301", "41.1.1");
            Elements(Table, "a\u0327\u0323\u0301", "10.1.1 0.9.1 0.4.1 0.3.1");
        });

        check.Test("a walk starts from a code point without a mapping of its own", () =>
        {
            const string Table = Letters + "@contractions discontiguous\n0078 0301 ; [.42.1.1]";
            Elements(Table, "x\u0323\u0301", "42.1.1 0.4.1");
        });

        check.Test("code points made neighbours by a consumed one can match", () =>
        {
            // The walk from a takes the second mark, and 0327 0301 are then next to each other.
            const string Table = Letters + "0327 ; [.0.9.1]\n@contractions discontiguous\n0061 0323 ; [.40.1.1]\n0327 0301 ; [.0.8.1]";
            Elements(Table, "a\u0327\u0323\u0301", "40.1.1 0.8.1");
        });

        check.Test("decomposition none: classes still count, order stays", () =>
        {
            const string Table = Letters + "@contractions discontiguous\n0061 0323 ; [.40.1.1]";
            Elements(Table, "a\u0301\u0323", "10.1.1 0.3.1 0.4.1", Raw);
            Elements(Table, "a\u0301\u0323", "40.1.1 0.3.1");
            Elements(Letters + "00E9 ; [.50.1.1]", "\u00E9", "50.1.1", Raw);
        });

        check.Test("prefix contexts", () =>
        {
            const string Table = Letters + "0061 | 0063 ; [.50.1.1]\n0062 0061 | 0063 ; [.51.1.1]\n0063 0061 ; [.52.1.1]";
            Primaries(Table, "c", "30");
            Primaries(Table, "ac", "10 50");
            Primaries(Table, "bac", "20 10 51");
            Primaries(Table, "aca", "10 50 10");
            Primaries(Table, "bca", "20 52");

            // Code points taken by a contiguous match stay visible.
            Primaries(Letters + "0061 0062 ; [.60.1.1]\n0062 | 0063 ; [.61.1.1]", "abc", "60 61");
        });

        check.Test("prefix contexts do not see code points consumed out of order", () =>
        {
            const string Table = Letters + "0327 ; [.0.9.1]\n@contractions discontiguous\n0061 0323 ; [.40.1.1]\n0327 | 0062 ; [.62.1.1]\n0323 | 0062 ; [.63.1.1]";
            Primaries(Table, "a\u0327\u0323b", "40 0 62");
            Primaries(Table, "a\u0323b", "40 63");
        });

        check.Test("pre-vowel reordering", () =>
        {
            const string Vowels = "0E40 ; [.70.1.1]\n0E41 ; [.71.1.1]\n0E01 ; [.80.1.1]\n0061 ; [.10.1.1]\n";
            Primaries(Vowels + "@reorder-prevowels 0E40..0E44 ; 0E01..0E2E", "\u0E40\u0E40\u0E01", "70 80 70");
            Primaries(Vowels + "@reorder-prevowels 0E40..0E44 ; 0E01..0E2E", "\u0E40a\u0E41", "70 10 71");
            Primaries(Vowels + "@reorder-prevowels 0E40..0E44", "\u0E40a\u0E41\u0E40", "10 70 71 70");
            Primaries(Vowels + "@reorder-prevowels 0E40 ; 0E40 0E01", "\u0E40\u0E40\u0E01\u0E40\u0E01", "70 70 80 80 70");
        });

        check.Test("unmapped code points", () =>
        {
            Elements("", "x", "FBC0.20.2 8078.0.0");
            Elements("", "\uD800", "FBC1.20.2 D800.0.0");
            Elements("", "\U0010FFFF", "FBE1.20.2 FFFF.0.0");
            Elements("@unmapped uca 1000", "x", "1000.20.2 8078.0.0");
            Elements("@han-core 4E00\n@han-other 4E00 20000", "\u4E00\U00020000", "FB40.20.2 CE00.0.0 FB84.20.2 8000.0.0");
            Elements("@implicitweights 18D00..18D8F; FB00\n@implicitweights 17000..18AFF; FB00", "\U00018D01", "FB00.20.2 9D01.0.0");
            Elements("@implicitweights 0078; FB09\n@implicitweights 0070..0080; FB08", "xy", "FB09.20.2 8000.0.0 FB08.20.2 8009.0.0");
            Elements("@case-first upper", "x", "FBC0.20.C002 8078.0.0");
        });

        check.Test("levels: the first that differs decides", () =>
        {
            Order(Letters, "ab", "aB", -1);
            Order(Letters, "Ab", "ab\u0300", -1);
            Order(Letters, "ab\u0301", "ac", -1);
            Order(Letters, "a", "ab", -1);
            Order(Letters, "", "a", -1);
            Order(Letters, "", "", 0);
            Order(Letters, "a", "A", 0, new CollationSettings { Strength = Strength.Secondary });
            Order(Letters, "a", "a\u0301", 0, new CollationSettings { Strength = Strength.Primary });
            Order(Letters, "a", "a-", -1);
        });

        check.Test("strength 4 without a fourth level is strength 3", () =>
        {
            Order("0061 ; [.1.1.1]\n0062 ; [*1.1.1]", "a", "b", 0, new CollationSettings { Strength = Strength.Quaternary });
            Order("@levels 4\n0061 ; [.1.1.1.1]\n0062 ; [.1.1.1.2]", "a", "b", -1, new CollationSettings { Strength = Strength.Quaternary });
            Order("@levels 4\n0061 ; [.1.1.1.1]\n0062 ; [.1.1.1.2]", "a", "b", 0);
        });

        check.Test("the identical level", () =>
        {
            var identical = new CollationSettings { Strength = Strength.Identical };
            var identicalRaw = new CollationSettings { Strength = Strength.Identical, Decomposition = Decomposition.None };
            const string Same = "0061 ; [.1.1.1]\n0062 ; [.1.1.1]\n0000 ; [.0.0.0]\n10400 ; [.1.1.1]\nFFFD ; [.1.1.1]\nD800 ; [.1.1.1]";
            Order(Same, "a", "b", -1, identical);
            Order(Same, "a", "b", 0);
            Order(Same, "a", "a\0", -1, identical);
            Order(Same, "\uFFFD", "\U00010400", -1, identical);
            Order(Same, "\uD800", "\uFFFD", -1, identical);
            Order("00E9 ; [.1.1.1]\n0065 ; [.1.1.1]\n0301 ; [.0.0.0]", "\u00E9", "e\u0301", 0, identicalRaw);
        });

        check.Test("shifted", () =>
        {
            Elements(Letters, "a-\u0301b\u0301", "10.1.1.FFFFFFFF 0.0.0.5 0.0.0.0 20.1.1.FFFFFFFF 0.3.1.FFFFFFFF", ShiftedFour);
            Order(Letters, "a-b", "ab", 0, new CollationSettings { Shifted = true });
            Order(Letters, "a-b", "ab", -1, ShiftedFour);
            Order(Letters, "a-b", "ac", -1);

            // A zero element leaves the flag alone; a variable one without a primary still sets it.
            const string Zero = Letters + "0078 ; [*0.0.0]\n0079 ; [*0.1.0]";
            Elements(Zero, "-x\u0301", "0.0.0.5 0.0.0.0 0.0.0.0", ShiftedFour);
            Elements(Zero, "ax\u0301", "10.1.1.FFFFFFFF 0.0.0.0 0.3.1.FFFFFFFF", ShiftedFour);
            Elements(Zero, "ay\u0301", "10.1.1.FFFFFFFF 0.0.0.0 0.0.0.0", ShiftedFour);

            // Whether an element is zero is decided after case-first.
            Elements("@case-first off\n002D ; [*5.1.1]\n0078 ; [.0.0.8000]", "x", "0.0.0.0", ShiftedFour);
            Elements("002D ; [*5.1.1]\n0078 ; [.0.0.8000]", "x", "0.0.8000.FFFFFFFF", ShiftedFour);
        });

        check.Test("shifted: a variable element in a shared prefix silences what follows it", () =>
        {
            const string Ignorables = Letters + "0078 ; [.0.7.1]\n0079 ; [.0.8.1]\n0070 ; [*0.0.0][.0.7.1]\n0071 ; [*0.0.0][.0.8.1]";
            Order(Ignorables, "x", "y", -1, ShiftedFour);
            Order(Ignorables, "-x", "-y", 0, ShiftedFour);
            Order(Ignorables, "a-x", "a-y", 0, ShiftedFour);
            Order(Ignorables, "p", "q", -1, ShiftedFour);
            Order(Ignorables, "-p", "-q", 0, ShiftedFour);
        });

        check.Test("lower lists that fall out of step", () =>
        {
            // The first string has no weight where the second has a small one, and a larger one later.
            const string Gaps = "@levels 4\n0061 ; [.1.0.1.1]\n0062 ; [.1.2.1.1]\n0063 ; [.1.5.1.1]\n"
                + "0064 ; [.1.1.0.1]\n0065 ; [.1.1.2.1]\n0066 ; [.1.1.5.1]\n0067 ; [.1.1.1.0]\n0068 ; [.1.1.1.2]\n0069 ; [.1.1.1.5]";
            var four = new CollationSettings { Strength = Strength.Quaternary };
            Order(Gaps, "ac", "bc", 1, four);
            Order(Gaps, "df", "ef", 1, four);
            Order(Gaps, "gi", "hi", 1, four);
        });

        check.Test("backwards secondaries", () =>
        {
            Order(Letters, "a\u0301a", "aa\u0300", 1);
            Order(Letters + "@backwards 2", "a\u0301a", "aa\u0300", -1);
            Order(Letters + "@backwards 2", "a\u0301a", "aa\u0300", 1, new CollationSettings { Backwards = false });
            Order(Letters, "a\u0301a", "aa\u0300", -1, new CollationSettings { Backwards = true });
        });

        check.Test("backwards characters", () =>
        {
            // a and b read backwards: "abc" lists b's weight, a's, then c's.
            const string Set = "0061 ; [.1.10.1][.1.11.1]\n0062 ; [.1.20.1]\n0063 ; [.1.30.1]\n@backwards-chars 2 0061..0062\n";
            Key(Set, "abc", "0001000100010001 0000 20101130 00 01010101");
            Key(Set, "acb", "0001000100010001 0000 10113020 00 01010101");
            Key(Set.Replace("[.1.11.1]", "[+1.11.1]"), "ab", "000100010001 0000 201110 00 010101");
            Key(Set.Replace("chars 2", "chars 1").Replace("[.1.20.1]", "[.2.20.1]"), "abc", "0002000100010001 0000 10112030 00 01010101");

            // The whole level is turned round afterwards.
            Key(Set + "@backwards 2", "abc", "0001000100010001 0000 30111020 00 01010101");
        });

        check.Test("case-first", () =>
        {
            const string Case = "0061 ; [.1.1.1]\n0041 ; [.1.1.8001]\n0062 ; [.1.1.4000]\n";
            Order(Case, "a", "A", -1);
            Order(Case + "@case-first lower", "a", "A", -1);
            Order(Case + "@case-first upper", "a", "A", 1);
            Order(Case + "@case-first off", "a", "A", 0);
            Elements(Case + "@case-first off", "Ab", "1.1.1 1.1.0");
            Elements(Case + "@case-first upper", "aAb", "1.1.C001 1.1.4001 1.1.8000");
        });

        check.Test("position levels", () =>
        {
            const string Position = "0061 ; [.1.0.1]\n0301 ; [.0.5.1]\n0062 ; [.1.6.1]\n@position 2\n";
            Key(Position, "aa\u0301b\u0301", "000100010001 0000 00000003 00000005 00000001 00000006 00000001 00000005 00000000 0101010101");
            Key(Position + "@backwards 2", "aa\u0301", "00010001 0000 00000001 00000005 00000000 010101");
        });

        check.Test("lead-byte reordering", () =>
        {
            const string Leads = "0061 ; [.1001.1.1]\n0062 ; [.2001.1.1]\n002D ; [*2005.1.1]\n";
            Order(Leads, "a", "b", -1);
            Order(Leads + "@reorder-leads 10>20 20>10", "a", "b", 1);
            Elements(Leads + "@reorder-leads 10>20 20>10", "a-", "2001.1.1.FFFFFFFF 0.0.0.1005", ShiftedFour);

            // The lead implicit element moves and the trail does not.
            Elements("@reorder-leads FB>80 80>FB", "x", "80C0.20.2 8078.0.0");

            // At 32 bits the lead byte is the top one, and 16-bit primaries have lead byte 00.
            Elements("0061 ; [.10000001.1.1]\n0062 ; [.1001.1.1]\n@reorder-leads 10>11 11>10", "abx", "11000001.1.1 1001.1.1 FBC0.20.2 8078.0.0");
            Elements("@unmapped uca FBC00000\n@reorder-leads FB>02 02>FB", "x", "02C00000.20.2 8078.0.0");
        });

        check.Test("shifted keys keep the largest quaternary above every primary", () =>
        {
            Order("0061 ; [.1.1.1]\n0062 ; [*FFFF.1.1]\n0063 ; [*FFFE.1.1]", "ba", "a", -1, ShiftedFour);
            Order("0061 ; [.1.1.1]\n0062 ; [*FFFFFFFE.1.1]", "ba", "a", -1, ShiftedFour);
        });

        check.Test("a key written into too little room reports what it needs", () =>
        {
            var bound = ducet.Bind(new CollationSettings { Strength = Strength.Identical });
            byte[] key = bound.Key("resume\u0301".AsSpan());
            for (int length = 0; length <= key.Length + 1; length++)
            {
                var room = new byte[length];
                Check.Equal(key.Length, bound.WriteKey("resume\u0301".AsSpan(), room), "bytes needed");
                Check.True(length < key.Length || room.AsSpan(0, key.Length).SequenceEqual(key), "the keys differ");
            }
        });

        check.Test("strings of every length keep keys and comparison together", () =>
        {
            var bound = ducet.Bind(ShiftedFour);
            var text = new StringBuilder();
            string previous = "";
            for (int i = 0; i < 1500; i++)
            {
                text.Append(i % 7 == 0 ? '-' : (char)('a' + (i % 26)));
                string current = text.ToString();
                int order = Math.Sign(bound.Key(previous.AsSpan()).AsSpan().SequenceCompareTo(bound.Key(current.AsSpan())));
                Check.Equal(order, bound.Compare(previous, current), "order at length " + i);
                previous = current;
            }
        });

        check.Test("long runs of marks", () =>
        {
            var bound = ducet.Bind();
            string up = "a" + new string('\u0301', 5000) + new string('\u0323', 5000);
            string down = "a" + new string('\u0323', 5000) + new string('\u0301', 5000);
            Check.Equal(0, bound.Compare(up, down), "order of equivalent strings");
            Check.True(bound.Key(up.AsSpan()).AsSpan().SequenceEqual(bound.Key(down.AsSpan())), "the keys differ");
            Check.Equal(-1, bound.Compare(up, down + "\u0301"), "order");
            string tibetan = new string('\u0F71', 100000);
            Check.Equal(-1, bound.Compare(tibetan, tibetan + "\u0F71"), "order of long strings of one mark");
        });

        check.Test("null strings come first", () =>
        {
            var bound = ducet.Bind();
            string? none = null;
            Check.Equal(0, bound.Compare(none, none), "null and null");
            Check.Equal(-1, bound.Compare(none, ""), "null and empty");
            Check.Equal(1, bound.Compare("", none), "empty and null");
        });
    }

    public static string Show(ReadOnlySpan<CollationElement> elements)
    {
        var text = new StringBuilder();
        foreach (var element in elements)
        {
            text.Append(text.Length == 0 ? "" : " ").Append(element.Primary.ToString("X")).Append('.')
                .Append(element.Secondary.ToString("X")).Append('.').Append(element.Tertiary.ToString("X")).Append('.')
                .Append(element.Quaternary.ToString("X"));
        }

        return text.ToString();
    }

    private static BoundTable Bind(string lines, CollationSettings? settings) =>
        CollationTable.Load(NormalizationTests.Table(lines)).Bind(settings);

    /// <summary>Elements are written P.S.T or P.S.T.Q; a missing quaternary is 0.</summary>
    private static void Elements(string lines, string text, string expected, CollationSettings? settings = null)
    {
        var full = new StringBuilder();
        foreach (string element in expected.Split(' '))
        {
            string[] weights = element.Split('.');
            full.Append(full.Length == 0 ? "" : " ").Append(Convert.ToUInt32(weights[0], 16).ToString("X"))
                .Append('.').Append(weights[1]).Append('.').Append(weights[2]).Append('.').Append(weights.Length > 3 ? weights[3] : "0");
        }

        Check.Equal(full.ToString(), Show(Bind(lines, settings).Elements(text.AsSpan())), "elements of " + Check.Hex(text));
    }

    private static void Primaries(string lines, string text, string expected)
    {
        var primaries = new StringBuilder();
        foreach (var element in Bind(lines, null).Elements(text.AsSpan()))
        {
            primaries.Append(primaries.Length == 0 ? "" : " ").Append(element.Primary.ToString("X"));
        }

        Check.Equal(expected, primaries.ToString(), "primaries of " + Check.Hex(text));
    }

    private static void Order(string lines, string first, string second, int expected, CollationSettings? settings = null)
    {
        var bound = Bind(lines, settings);
        string what = Check.Hex(first) + " against " + Check.Hex(second);
        Check.Equal(expected, bound.Compare(first, second), "order of " + what);
        Check.Equal(-expected, bound.Compare(second, first), "reverse order of " + what);
        int keys = Math.Sign(bound.Key(first.AsSpan()).AsSpan().SequenceCompareTo(bound.Key(second.AsSpan())));
        Check.Equal(expected, keys, "key order of " + what);

        // After a prefix both share, the engine may take another path to the same answer.
        foreach (string prefix in new[] { "c", "ccccccccccccccccccccc", "c\u0301" })
        {
            int withPrefix = bound.Compare(prefix + first, prefix + second);
            int prefixKeys = Math.Sign(bound.Key((prefix + first).AsSpan()).AsSpan().SequenceCompareTo(bound.Key((prefix + second).AsSpan())));
            Check.Equal(prefixKeys, withPrefix, "order after a prefix of " + what);
        }
    }

    private static void Key(string lines, string text, string expected)
    {
        var hex = new StringBuilder();
        foreach (byte value in Bind(lines, null).Key(text.AsSpan()))
        {
            hex.Append(value.ToString("X2"));
        }

        Check.Equal(expected.Replace(" ", ""), hex.ToString(), "key of " + Check.Hex(text));
    }
}
