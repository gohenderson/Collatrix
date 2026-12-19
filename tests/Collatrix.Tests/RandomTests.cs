// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Text;

namespace Collatrix.Tests;

/// <summary>
/// Random tables, settings and strings, checked against the model: elements, their offsets,
/// comparison, keys, and the round trip through a delta. The code points and weights are few, so
/// that contractions, contexts, ties and blocked marks come up all the time.
/// </summary>
internal static class RandomTests
{
    private static readonly int[] Points =
    {
        0x00, 0x2D, 0x41, 0x61, 0x62, 0x63, 0x300, 0x301, 0x323, 0x327, 0x345, 0xE9, 0xE1, 0x1E69, 0x344, 0xF71, 0xF72, 0xF73,
        0xE40, 0xE41, 0xE01, 0xAC00, 0xAC01, 0x1100, 0x1161, 0x11A8, 0xFB01, 0xFF9E, 0x3099, 0xD800, 0xDC00, 0x10400, 0x1D15E, 0x4E00, 0x17000,
    };

    public static void Run(Check check, int tables)
    {
        check.Test("random tables against the model", () =>
        {
            int comparisons = 0;
            Model? previous = null;
            for (int seed = 0; seed < tables; seed++)
            {
                var random = new Random(seed);
                var model = MakeTable(random);
                string text = model.ToText(seed);
                try
                {
                    var table = CollationTable.Load(Encoding.UTF8.GetBytes(text));
                    for (int i = 0; i < 4; i++)
                    {
                        comparisons += CheckSettings(model, table, random);
                    }

                    CheckRoundTrip(table, previous);
                    previous = model;
                }
                catch (Exception fault)
                {
                    throw new CheckFailure("table " + seed + ": " + (fault is CheckFailure ? fault.Message : fault.ToString()) + "\n" + text);
                }
            }

            Console.WriteLine("random tables: " + tables + " tables and " + comparisons + " comparisons agree with the model");
        });
    }

    private static int CheckSettings(Model model, CollationTable table, Random random)
    {
        var settings = new CollationSettings
        {
            Strength = (Strength)random.Next(1, 6),
            Decomposition = (Decomposition)random.Next(3),
            Shifted = model.Levels == 3 && random.Next(2) == 0,
            Backwards = random.Next(3) == 0 ? random.Next(2) == 0 : null,
        };
        var bound = table.Bind(settings);
        string shown = "strength " + settings.Strength + ", decomposition " + settings.Decomposition + ", shifted " + settings.Shifted + ", backwards " + settings.Backwards;
        var strings = new List<string>();
        for (int i = 0; i < 8; i++)
        {
            // Half of the strings are an earlier one with its tail changed.
            string start = i % 2 == 1 ? strings[i - 1] : "";
            start = start.Substring(0, random.Next(start.Length + 1));
            strings.Add(start + MakeString(random, random.Next(40) == 0 ? 90 : 7));
        }

        foreach (string text in strings)
        {
            CheckElements(model, bound, settings, text, shown);
        }

        for (int i = 0; i < strings.Count; i++)
        {
            for (int j = i; j < strings.Count; j++)
            {
                string pair = Check.Hex(strings[i]) + " against " + Check.Hex(strings[j]) + " with " + shown;
                int expected = model.Compare(strings[i], strings[j], settings);
                Check.Equal(expected, bound.Compare(strings[i], strings[j]), "order of " + pair);
                Check.Equal(-expected, bound.Compare(strings[j], strings[i]), "reverse order of " + pair);
                int keys = Math.Sign(bound.Key(strings[i].AsSpan()).AsSpan().SequenceCompareTo(bound.Key(strings[j].AsSpan())));
                Check.Equal(expected, keys, "key order of " + pair);
            }
        }

        return strings.Count * (strings.Count + 1) / 2;
    }

    private static void CheckElements(Model model, BoundTable bound, CollationSettings settings, string text, string shown)
    {
        var expected = model.Elements(text, settings);
        var iterator = bound.IterateElements(text.AsSpan());
        int at = 0;
        while (iterator.MoveNext())
        {
            var actual = iterator.Current;
            bool isSame = at < expected.Count
                && actual.Primary == expected[at].W[1] && actual.Secondary == expected[at].W[2]
                && actual.Tertiary == expected[at].W[3] && actual.Quaternary == expected[at].W[4]
                && actual.IsVariable == expected[at].IsVariable && actual.BeginsGroup == expected[at].BeginsGroup
                && iterator.Start == expected[at].Start && iterator.End == expected[at].End;
            Check.True(isSame, "element " + at + " of " + Check.Hex(text) + " with " + shown + " is " + actual + " from " + iterator.Start + " to " + iterator.End);
            at++;
        }

        iterator.Dispose();
        Check.Equal(expected.Count, at, "number of elements of " + Check.Hex(text) + " with " + shown);
    }

    /// <summary>The delta from the table before to this one, and that delta applied.</summary>
    private static void CheckRoundTrip(CollationTable full, Model? before)
    {
        Check.True(CollationTable.Load(TableWriter.WriteFull(full)).IsSameAs(full), "the written table differs");
        if (before is null || before.Levels != full.Levels)
        {
            return;
        }

        var baseTable = CollationTable.Load(Encoding.UTF8.GetBytes(before.ToText()));
        byte[] delta = TableWriter.WriteDelta(baseTable, full, "before");
        var merged = CollationTable.Load(delta, baseTable);
        Check.True(merged.IsSameAs(full), "the delta gives another table");
        Check.True(TableWriter.WriteFull(merged).AsSpan().SequenceEqual(TableWriter.WriteFull(full)), "the applied delta differs");
        Check.True(CollationTable.Load(TableWriter.Strip(delta), baseTable).IsSameAs(full), "the stripped delta gives another table");
    }

    private static string MakeString(Random random, int longest)
    {
        var points = new int[random.Next(longest + 1)];
        for (int i = 0; i < points.Length; i++)
        {
            // Long strings are mostly marks, to fill the queue and sort long runs.
            points[i] = longest > 50 && random.Next(30) != 0 ? Points[random.Next(6, 11)] : Points[random.Next(Points.Length)];
        }

        return Check.Text(points);
    }

    private static Model MakeTable(Random random)
    {
        var model = new Model
        {
            Levels = random.Next(4) == 0 ? 4 : 3,
            Source = random.Next(2) == 0 ? "" : "table " + random.Next(100),
            Discontiguous = random.Next(3) != 0,
            Backwards = random.Next(4) == 0,
            CaseFirst = new[] { "lower", "lower", "off", "upper" }[random.Next(4)],
            UnmappedBase = new uint[] { 0xFBC0, 0xFBC0, 0x200, 0, 0xFBC00000 }[random.Next(5)],
        };
        bool isWide = random.Next(6) == 0;

        // Few different primaries and many gaps make strings tie at level 1 and differ below it.
        bool isCoarse = random.Next(3) == 0;
        var taken = new HashSet<string>();
        for (int i = random.Next(5, 45); i > 0; i--)
        {
            int kind = random.Next(10);
            int length = kind < 5 ? 1 : kind < 9 ? random.Next(2, 5) : 1;
            var mapping = new Model.Mapping { Points = Sequence(random, length, true) };
            if (kind == 9 && random.Next(2) == 0)
            {
                mapping.Before = Sequence(random, random.Next(1, 4), false);
            }

            if (!taken.Add(mapping.Left))
            {
                continue;
            }

            int count = random.Next(12) == 0 ? random.Next(8, 12) : random.Next(4) == 0 ? random.Next(2, 4) : 1;
            mapping.Weights = new uint[count][];
            mapping.Variable = new bool[count];
            mapping.Group = new bool[count];
            for (int at = 0; at < count; at++)
            {
                mapping.Weights[at] = new[]
                {
                    isCoarse && random.Next(3) != 0 ? (uint)random.Next(2) : Primary(random, isWide),
                    (uint)(random.Next(isCoarse ? 3 : 5) == 0 ? 0 : random.Next(0x1E, 0x22)),
                    new uint[] { 0, 1, 2, 2, 2, 0x4000, 0x4002, 0x8002, 0xC000, 0xC002 }[random.Next(10)],
                    model.Levels == 4 ? (uint)random.Next(3) : 0,
                };
                mapping.Variable[at] = random.Next(5) == 0;
                mapping.Group[at] = at > 0 && random.Next(3) == 0;
            }

            model.Mappings.Add(mapping);
        }

        for (int level = 1; level <= model.Levels; level++)
        {
            model.BackwardsChars[level] = random.Next(10) == 0 ? Set(random) : null;
        }

        if (random.Next(4) == 0)
        {
            model.Prevowels = random.Next(3) == 0 ? Set(random) : new SortedSet<int> { 0xE40, 0xE41 };
            model.PrevowelFollowers = random.Next(3) == 0 ? null : random.Next(2) == 0 ? Set(random) : new SortedSet<int> { 0xE01, 0x61 };
        }

        model.Position = random.Next(6) == 0 ? random.Next(1, model.Levels + 1) : 0;
        if (random.Next(4) == 0)
        {
            model.Leads[1] = 2;
            model.Leads[2] = 3;
            model.Leads[3] = 1;
            model.Leads[0xFB] = 0x80;
            model.Leads[0x80] = 0xFB;
        }

        model.HanCore = random.Next(3) == 0 ? new SortedSet<int> { 0x4E00, 0x61 } : null;
        model.HanOther = random.Next(3) == 0 ? Set(random) : null;
        for (int i = random.Next(3) == 0 ? random.Next(1, 4) : 0; i > 0; i--)
        {
            int first = random.Next(0x400);
            model.ImplicitRanges.Add(new[] { first, first + random.Next(0x300), random.Next(2) == 0 ? 0xFB00 : 0xFB01 });
        }

        return model;
    }

    private static uint Primary(Random random, bool isWide)
    {
        int choice = random.Next(10);
        return choice == 0 ? 0
            : choice == 1 && isWide ? (uint)random.Next(1, 4) << 24 | 5
            : choice == 2 ? 0xFFFF
            : choice < 5 ? (uint)(0x100 * random.Next(1, 4))
            : (uint)random.Next(1, 5);
    }

    private static int[] Sequence(Random random, int length, bool isLeft)
    {
        var sequence = new int[length];
        for (int i = 0; i < length; i++)
        {
            sequence[i] = isLeft && i > 0 && random.Next(3) != 0 ? Points[random.Next(6, 11)] : Points[random.Next(random.Next(2) == 0 ? 12 : Points.Length)];
        }

        return sequence;
    }

    private static SortedSet<int> Set(Random random)
    {
        var set = new SortedSet<int>();
        for (int i = random.Next(1, 12); i > 0; i--)
        {
            set.Add(Points[random.Next(Points.Length)]);
        }

        return set;
    }
}
