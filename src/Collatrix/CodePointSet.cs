// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace Collatrix;

/// <summary>The code points from one to another, both included.</summary>
internal readonly struct CodePointRange
{
    public readonly int First;
    public readonly int Last;

    public CodePointRange(int first, int last)
    {
        First = first;
        Last = last;
    }
}

/// <summary>An immutable set of code points, kept as sorted ranges that neither overlap nor touch.</summary>
internal sealed class CodePointSet : IEquatable<CodePointSet>
{
    private readonly int[] _first;
    private readonly int[] _last;

    public CodePointSet(List<CodePointRange> ranges)
    {
        var sorted = new List<CodePointRange>(ranges);
        sorted.Sort((x, y) => x.First.CompareTo(y.First));
        var first = new List<int>();
        var last = new List<int>();
        foreach (var range in sorted)
        {
            int top = last.Count - 1;
            if (top >= 0 && range.First <= last[top] + 1)
            {
                last[top] = Math.Max(last[top], range.Last);
            }
            else
            {
                first.Add(range.First);
                last.Add(range.Last);
            }
        }

        _first = first.ToArray();
        _last = last.ToArray();
    }

    public int RangeCount => _first.Length;

    public CodePointRange Range(int index) => new(_first[index], _last[index]);

    public bool Contains(int codePoint)
    {
        int low = 0;
        int high = _first.Length - 1;
        while (low <= high)
        {
            int middle = (low + high) >> 1;
            if (codePoint < _first[middle])
            {
                high = middle - 1;
            }
            else if (codePoint > _last[middle])
            {
                low = middle + 1;
            }
            else
            {
                return true;
            }
        }

        return false;
    }

    public bool Equals(CodePointSet? other) =>
        other is not null && _first.AsSpan().SequenceEqual(other._first) && _last.AsSpan().SequenceEqual(other._last);

    public override bool Equals(object? obj) => Equals(obj as CodePointSet);

    public override int GetHashCode() => _first.Length == 0 ? 0 : (_first[0] * 31) + _last[_last.Length - 1];
}
