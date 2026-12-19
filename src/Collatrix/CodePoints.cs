// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Runtime.CompilerServices;

namespace Collatrix;

/// <summary>Reading code points from UTF-16 units (SPEC.md section 1).</summary>
internal static class CodePoints
{
    public const int Last = 0x10FFFF;

    public static bool IsHighSurrogate(char unit) => (unit & 0xFC00) == 0xD800;

    public static bool IsLowSurrogate(char unit) => (unit & 0xFC00) == 0xDC00;

    /// <summary>The code point at a position; an unpaired surrogate is a code point of its own value.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Read(ReadOnlySpan<char> text, int position, out int next)
    {
        char unit = text[position];
        next = position + 1;
        if (IsHighSurrogate(unit) && next < text.Length && IsLowSurrogate(text[next]))
        {
            return 0x10000 + ((unit - 0xD800) << 10) + (text[next++] - 0xDC00);
        }

        return unit;
    }
}
