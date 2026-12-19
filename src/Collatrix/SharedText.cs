// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Runtime.InteropServices;

namespace Collatrix;

internal static class SharedText
{
    /// <summary>The number of units two strings have in common at the start.</summary>
    public static int Length(ReadOnlySpan<char> first, ReadOnlySpan<char> second)
    {
#if NET7_0_OR_GREATER
        return first.CommonPrefixLength(second);
#else
        int length = Math.Min(first.Length, second.Length);
        int at = 0;
        if (length >= 4 && first[0] == second[0])
        {
            var firstWords = MemoryMarshal.Cast<char, ulong>(first.Slice(0, length));
            var secondWords = MemoryMarshal.Cast<char, ulong>(second.Slice(0, length));
            int word = 0;
            while (word < firstWords.Length && firstWords[word] == secondWords[word])
            {
                word++;
            }

            at = word * 4;
        }

        while (at < length && first[at] == second[at])
        {
            at++;
        }

        return at;
#endif
    }
}
