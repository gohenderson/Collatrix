// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;

namespace Collatrix.Tests;

/// <summary>The UCA conformance files (SPEC.md section 8.1), plain and through a compressed table.</summary>
internal static class ConformanceTests
{
    public static readonly CollationSettings NonIgnorable = new();

    public static readonly CollationSettings Shifted = new() { Shifted = true, Strength = Strength.Quaternary };

    public static void Run(Check check, string unicode, byte[] ducetFile, CollationTable ducet)
    {
        var nonIgnorable = ReadStrings(Path.Combine(unicode, "CollationTest_NON_IGNORABLE_SHORT.txt"));
        var shifted = ReadStrings(Path.Combine(unicode, "CollationTest_SHIFTED_SHORT.txt"));

        check.Test("UCA conformance, non-ignorable", () =>
            InOrder("CollationTest_NON_IGNORABLE_SHORT", nonIgnorable, ducet.Bind(NonIgnorable), 180158));
        check.Test("UCA conformance, shifted", () =>
            InOrder("CollationTest_SHIFTED_SHORT", shifted, ducet.Bind(Shifted), 196497));

        check.Test("UCA conformance, any two lines", () =>
        {
            AnyTwo(nonIgnorable, ducet.Bind(NonIgnorable));
            AnyTwo(shifted, ducet.Bind(Shifted));
        });

        check.Test("compressed DUCET gives the same keys", () =>
        {
            var compressed = CollationTable.Load(TableWriter.Compress(ducetFile));
            Check.Equal(ducet.MappingCount, compressed.MappingCount, "mappings");
            Check.True(ducet.IsSameAs(compressed), "the tables differ");
            SameKeys(nonIgnorable, ducet.Bind(NonIgnorable), compressed.Bind(NonIgnorable));
            SameKeys(shifted, ducet.Bind(Shifted), compressed.Bind(Shifted));
        });
    }

    public static List<string> ReadStrings(string path)
    {
        var strings = new List<string>();
        foreach (string line in File.ReadAllLines(path))
        {
            int end = line.IndexOfAny(new[] { ';', '#' });
            string points = (end < 0 ? line : line.Substring(0, end)).Trim();
            if (points.Length != 0)
            {
                strings.Add(Check.Text(points));
            }
        }

        return strings;
    }

    /// <summary>The number of neighbouring pairs out of order, by comparison or by key.</summary>
    public static int CountDisorder(List<string> strings, BoundTable table, int step = 1)
    {
        int disorder = 0;
        for (int i = step; i < strings.Count; i += step)
        {
            int order = table.Compare(strings[i - 1], strings[i]);
            bool isInOrder = order < 0 || (order == 0 && Model.CompareNormalized(strings[i - 1], strings[i]) <= 0);
            disorder += isInOrder ? 0 : 1;
        }

        return disorder;
    }

    private static void InOrder(string file, List<string> strings, BoundTable table, int expectedPairs)
    {
        int keyDisagreements = 0;
        byte[] previous = table.Key(strings[0].AsSpan());
        for (int i = 1; i < strings.Count; i++)
        {
            byte[] key = table.Key(strings[i].AsSpan());
            int order = table.Compare(strings[i - 1], strings[i]);
            int keyOrder = Math.Sign(previous.AsSpan().SequenceCompareTo(key));
            keyDisagreements += order == keyOrder && table.Compare(strings[i], strings[i - 1]) == -order ? 0 : 1;
            previous = key;
        }

        int disorder = CountDisorder(strings, table);
        Console.WriteLine(file + ": " + (strings.Count - 1) + " ordered pairs, " + disorder + " out of order, "
            + keyDisagreements + " where keys and compare disagree");
        Check.Equal(expectedPairs, strings.Count - 1, "ordered pairs");
        Check.Equal(0, disorder, "pairs out of order");
        Check.Equal(0, keyDisagreements, "pairs where keys and compare disagree");
    }

    private static void AnyTwo(List<string> strings, BoundTable table)
    {
        var random = new Random(1);
        for (int i = 0; i < 200000; i++)
        {
            int low = random.Next(strings.Count);
            int high = random.Next(low, strings.Count);
            int order = table.Compare(strings[low], strings[high]);
            Check.True(order <= 0, "lines " + low + " and " + high + " are out of order");
            int keyOrder = Math.Sign(table.Key(strings[low].AsSpan()).AsSpan().SequenceCompareTo(table.Key(strings[high].AsSpan())));
            Check.Equal(order, keyOrder, "key order of lines " + low + " and " + high);
        }
    }

    private static void SameKeys(List<string> strings, BoundTable left, BoundTable right)
    {
        foreach (string text in strings)
        {
            Check.True(
                left.Key(text.AsSpan()).AsSpan().SequenceEqual(right.Key(text.AsSpan())),
                "the keys of " + Check.Hex(text) + " differ");
        }
    }
}
