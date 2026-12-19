// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Diagnostics;
using System.Text;

namespace Collatrix.Tests;

/// <summary>Deciding early (section 5.2) and not allocating, as section 8.2 asks to check them.</summary>
internal static class EarlyDecisionTests
{
    private const int Length = 200000;

    public static void Run(Check check, CollationTable ducet)
    {
        foreach (bool hasMarks in new[] { false, true })
        {
            foreach (var decomposition in new[] { Decomposition.Canonical, Decomposition.None })
            {
                string name = "early decision" + (hasMarks ? ", with marks" : "") + ", decomposition " + decomposition;
                check.Test(name, () => Measure(name, ducet.Bind(new CollationSettings { Decomposition = decomposition }), hasMarks));
            }
        }

        check.Test("comparing ordinary strings allocates nothing", () =>
        {
            string[] strings = { "resume", "r\u00E9sum\u00E9", "Resume", "co-op", "\u4E2D\u6587", "\uAC00\uB098", "na\u00EFve cafe\u0301", "\u0E40\u0E01" };
            foreach (var settings in new[]
            {
                new CollationSettings(),
                new CollationSettings { Shifted = true, Strength = Strength.Identical },
                new CollationSettings { Backwards = true, Decomposition = Decomposition.Full },
            })
            {
                var bound = ducet.Bind(settings);
                AllocatesNothing("comparing", () =>
                {
                    foreach (string first in strings)
                    {
                        foreach (string second in strings)
                        {
                            bound.Compare(first.AsSpan(), second.AsSpan());
                        }
                    }
                });
            }
        });
    }

    private static void Measure(string name, BoundTable bound, bool hasMarks)
    {
        var lower = new StringBuilder();
        for (int i = 0; i < Length; i++)
        {
            lower.Append((char)('a' + (i % 26)));
            if (hasMarks)
            {
                lower.Append('\u0301');
            }
        }

        string x = lower.ToString();
        string y = x.ToUpperInvariant();
        string ax = "a" + x;
        string by = "b" + y;
        Check.Equal(-1, bound.Compare(ax, by), "order of (a)");
        Check.Equal(-1, bound.Compare(x, y), "order of (b)");
        AllocatesNothing("comparison (a)", () => bound.Compare(ax, by));

        double early = SecondsEach(() => bound.Compare(ax, by));
        double full = SecondsEach(() => bound.Compare(x, y));
        Console.WriteLine(name + ": (a) " + (early * 1e9).ToString("F0") + " ns, (b) " + (full * 1e6).ToString("F0")
            + " us, ratio " + (full / early).ToString("F0"));
        Check.True(full >= early * 100, "(a) is only " + (full / early).ToString("F0") + " times as fast as (b)");
    }

    private static double SecondsEach(Func<int> comparison)
    {
        double best = double.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            var clock = Stopwatch.StartNew();
            int count = 0;
            for (int batch = 1; clock.ElapsedMilliseconds < 60; batch *= 2)
            {
                for (int i = 0; i < batch; i++)
                {
                    comparison();
                }

                count += batch;
            }

            best = Math.Min(best, clock.Elapsed.TotalSeconds / count);
        }

        return best;
    }

    private static void AllocatesNothing(string what, Action body)
    {
        for (int i = 0; i < 200; i++)
        {
            body();
        }

#if NETFRAMEWORK
        // No exact per-thread count on every version, so enough repetitions to force a collection.
        int before = GC.CollectionCount(0);
        for (int i = 0; i < 1000000; i++)
        {
            body();
        }

        Check.True(GC.CollectionCount(0) - before <= 1, what + " allocates");
#else
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            body();
        }

        Check.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before, "bytes allocated by " + what);
#endif
    }
}
