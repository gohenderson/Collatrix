// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Collatrix.Tests;

/// <summary>One table and its bound forms used from several threads at once (sections 7 and 8.2).</summary>
internal static class ThreadTests
{
    public static void Run(Check check, string unicode, CollationTable ducet)
    {
        var strings = ConformanceTests.ReadStrings(Path.Combine(unicode, "CollationTest_SHIFTED_SHORT.txt"));

        check.Test("threads: one bound table compares and makes keys on several", () =>
        {
            var bound = ducet.Bind(ConformanceTests.Shifted);
            InParallel(4, thread =>
            {
                for (int i = 1 + thread; i < strings.Count; i += 4)
                {
                    int order = bound.Compare(strings[i - 1], strings[i]);
                    int keys = Math.Sign(bound.Key(strings[i - 1].AsSpan()).AsSpan().SequenceCompareTo(bound.Key(strings[i].AsSpan())));
                    Check.True(order <= 0 && order == keys, "line " + i + " is out of order");
                }
            });
        });

        check.Test("threads: deltas load while another thread compares with the base", () =>
        {
            var bound = ducet.Bind(ConformanceTests.Shifted);
            bool isLoading = true;
            InParallel(2, thread =>
            {
                if (thread == 0)
                {
                    try
                    {
                        for (int i = 0; i < 5; i++)
                        {
                            CollationTable.Load(NormalizationTests.Table("@base DUCET\n0061 ; [." + (0x5000 + i).ToString("X") + ".20.2]\n@remove 0062\n@unset contractions"), ducet);
                        }
                    }
                    finally
                    {
                        Volatile.Write(ref isLoading, false);
                    }
                }
                else
                {
                    do
                    {
                        Check.Equal(0, ConformanceTests.CountDisorder(strings, bound, 17), "pairs out of order meanwhile");
                    }
                    while (Volatile.Read(ref isLoading));
                }
            });
            Check.Equal(0, ConformanceTests.CountDisorder(strings, bound, 5), "pairs out of order afterwards");
        });
    }

    private static void InParallel(int count, Action<int> body)
    {
        var faults = new List<Exception>();
        var threads = new Thread[count];
        for (int i = 0; i < count; i++)
        {
            int number = i;
            threads[i] = new Thread(() =>
            {
                try
                {
                    body(number);
                }
                catch (Exception fault)
                {
                    lock (faults)
                    {
                        faults.Add(fault);
                    }
                }
            });
            threads[i].Start();
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }

        if (faults.Count != 0)
        {
            throw new CheckFailure(faults[0].ToString());
        }
    }
}
