// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Collatrix;

/// <summary>
/// A table bound to run-time settings: the operations of SPEC.md section 9. It never changes, so
/// any number of threads can use one at the same time.
/// </summary>
public sealed class BoundTable : IComparer<string?>
{
    internal readonly TableLayout Layout;
    internal readonly Decomposition Decomposition;
    internal readonly bool IsShifted;

    /// <summary>A code point whose cell has none of these bits is plain under these settings.</summary>
    internal readonly uint NotPlain;

    private readonly int _levels;
    private readonly bool _endsWithCodePoints;
    private readonly bool _isBackwards;
    private readonly int _positionLevel;
    private readonly CodePointSet?[] _backwardsChars;

    /// <summary>Whether a step works on the finished list of level 1, so that 5.2 does not apply.</summary>
    private readonly bool _rebuildsPrimary;

    /// <summary>The same for any lower level that takes part.</summary>
    private readonly bool _rebuildsLower;

    internal BoundTable(CollationTable table, CollationSettings settings)
    {
        settings.Check(table.Levels);
        Layout = table.Layout;
        Decomposition = settings.Decomposition;
        IsShifted = settings.Shifted;
        NotPlain = TableLayout.NotPlain
            | (Decomposition == Decomposition.Canonical ? TableLayout.HasCanonical : 0)
            | (Decomposition == Decomposition.Full ? TableLayout.HasFull : 0)
            | (IsShifted ? TableLayout.IsVariable : 0);

        var rules = Layout.Rules;
        _levels = Math.Min((int)settings.Strength, table.Levels);
        if (IsShifted && settings.Strength >= Strength.Quaternary)
        {
            _levels++;
        }

        _endsWithCodePoints = settings.Strength == Strength.Identical;
        _isBackwards = settings.Backwards ?? rules.Backwards;
        _positionLevel = rules.PositionLevel;
        _backwardsChars = rules.BackwardsChars;
        _rebuildsPrimary = Rebuilds(1);
        for (int level = 2; level <= _levels; level++)
        {
            _rebuildsLower |= Rebuilds(level);
        }
    }

    /// <summary>Compares two strings: -1, 0 or 1 as the first is less, equal or greater.</summary>
    public int Compare(ReadOnlySpan<char> first, ReadOnlySpan<char> second)
    {
        int at = SharedText.Length(first, second);
        if (at == first.Length && at == second.Length)
        {
            return 0;
        }

        if (_rebuildsPrimary)
        {
            return CompareLists(first, second, 1);
        }

        at = SafeStart(first, second, at);
        int start = at;

        // While both strings are at plain code points, each has one element with a primary, and
        // the lists of the lower levels can be compared on the way as long as they stay in step.
        var layout = Layout;
        uint notPlain = NotPlain;
        var differences = default(LowerDifferences);
        for (; at < first.Length && at < second.Length; at++)
        {
            uint firstCell = layout.CellOf(first[at]);
            uint secondCell = layout.CellOf(second[at]);
            if (((firstCell | secondCell) & notPlain) != 0
                && !(layout.IsPlainAt(first, at, firstCell, notPlain) && layout.IsPlainAt(second, at, secondCell, notPlain)))
            {
                break;
            }

            if (((firstCell ^ secondCell) & TableLayout.IndexMask) != 0)
            {
                ref readonly var left = ref layout.Elements[firstCell & TableLayout.IndexMask];
                ref readonly var right = ref layout.Elements[secondCell & TableLayout.IndexMask];
                if (left.W1 != right.W1)
                {
                    return left.W1 < right.W1 ? -1 : 1;
                }

                if (!differences.Note(left, right, IsShifted))
                {
                    break;
                }
            }
        }

        if (at == first.Length && at == second.Length)
        {
            return _rebuildsLower && differences.Any
                ? CompareLists(first, second, 2)
                : Settle(differences.First(_levels), first, second, start);
        }

        return CompareFrom(first, second, start, at, differences);
    }

    /// <summary>Compares two strings; a null reference comes before every string.</summary>
    public int Compare(string? first, string? second)
    {
        if (first is null || second is null)
        {
            return first is null ? second is null ? 0 : -1 : 1;
        }

        return Compare(first.AsSpan(), second.AsSpan());
    }

    /// <summary>
    /// Writes a string's sort key and returns the number of bytes it needs. When that is more than
    /// <paramref name="destination"/> holds, what was written is not a usable key.
    /// </summary>
    [SkipLocalsInit]
    public int WriteKey(ReadOnlySpan<char> text, Span<byte> destination)
    {
        var first = new LevelList(stackalloc uint[LevelList.UsualLength]);
        var second = new LevelList(stackalloc uint[LevelList.UsualLength]);
        var third = new LevelList(stackalloc uint[LevelList.UsualLength]);
        var fourth = new LevelList(stackalloc uint[LevelList.UsualLength]);
        CollectLists(text, 1, ref first, ref second, ref third, ref fourth);

        var writer = new KeyWriter(destination);
        writer.WriteWeights(first.Weights, Layout.KeyWidths[1]);
        if (_levels >= 2)
        {
            writer.WriteSeparator(Layout.KeyWidths[1]);
            writer.WriteWeights(second.Weights, Layout.KeyWidths[2]);
        }

        if (_levels >= 3)
        {
            writer.WriteSeparator(Layout.KeyWidths[2]);
            writer.WriteWeights(third.Weights, Layout.KeyWidths[3]);
        }

        int fourthWidth = IsShifted ? Layout.ShiftedKeyWidth : Layout.KeyWidths[4];
        if (_levels >= 4)
        {
            writer.WriteSeparator(Layout.KeyWidths[3]);
            writer.WriteWeights(fourth.Weights, fourthWidth);
        }

        if (_endsWithCodePoints)
        {
            writer.WriteSeparator(_levels == 4 ? fourthWidth : Layout.KeyWidths[_levels]);
            var reader = new ElementReader(
                Layout, text, 0, stackalloc QueuedPoint[ElementReader.UsualQueue], Decomposition.Canonical, false, NotPlain);
            for (int point = reader.NextNormalized(); point >= 0; point = reader.NextNormalized())
            {
                writer.WriteCodePoint(point);
            }

            reader.Dispose();
        }

        first.Dispose();
        second.Dispose();
        third.Dispose();
        fourth.Dispose();
        return writer.Needed;
    }

    /// <summary>A string's sort key in an array of its own.</summary>
    [SkipLocalsInit]
    public byte[] Key(ReadOnlySpan<char> text)
    {
        Span<byte> buffer = stackalloc byte[512];
        int needed = WriteKey(text, buffer);
        if (needed <= buffer.Length)
        {
            return buffer.Slice(0, needed).ToArray();
        }

        var key = new byte[needed];
        WriteKey(text, key);
        return key;
    }

    /// <summary>All of a string's collation elements, as these settings leave them.</summary>
    [SkipLocalsInit]
    public CollationElement[] Elements(ReadOnlySpan<char> text)
    {
        var elements = new List<CollationElement>(text.Length);
        var reader = new ElementReader(this, text, 0, stackalloc QueuedPoint[ElementReader.UsualQueue]);
        while (reader.NextElement(out var element))
        {
            elements.Add(element);
        }

        reader.Dispose();
        return elements.ToArray();
    }

    /// <summary>Steps through a string's collation elements with the units each one came from.</summary>
    public ElementIterator IterateElements(ReadOnlySpan<char> text) => new(this, text);

    private bool Rebuilds(int level) =>
        (level == 2 && _isBackwards) || NeedsGroups(level);

    private bool NeedsGroups(int level) => _positionLevel == level || _backwardsChars[level] is not null;

    /// <summary>
    /// The last position, at or before the first difference, from which both strings can be read as
    /// if nothing came before: what precedes it is the same in both and cannot reach past it.
    /// </summary>
    private int SafeStart(ReadOnlySpan<char> first, ReadOnlySpan<char> second, int at)
    {
        while (at > 0 && !(CanBeginAt(first, at) && CanBeginAt(second, at)))
        {
            at--;
        }

        return at;
    }

    private bool CanBeginAt(ReadOnlySpan<char> text, int at)
    {
        if (at == text.Length)
        {
            return true;
        }

        if (CodePoints.IsLowSurrogate(text[at]) && CodePoints.IsHighSurrogate(text[at - 1]))
        {
            return false;
        }

        int point = CodePoints.Read(text, at, out _);
        if (!NormalizationData.BeginsWithStarter(point))
        {
            return false;
        }

        if (Decomposition != Decomposition.None)
        {
            if (NormalizationData.IsHangulSyllable(point))
            {
                NormalizationData.DecomposeHangul(point, out point, out _, out _);
            }
            else if (NormalizationData.Decompose(point, Decomposition == Decomposition.Full) is { IsEmpty: false } points)
            {
                point = points[0];
            }
        }

        byte roles = Layout.RolesOf(point);
        if ((Layout.CellOf(point) & TableLayout.Continues) != 0
            || (roles & TableLayout.PrevowelFollower) != 0
            || (Layout.Rules.Prevowels is not null && Layout.Rules.PrevowelFollowers is null))
        {
            return false;
        }

        // Under the shifted rule, what a variable element silences can lie on both sides.
        return !IsShifted || ((roles & TableLayout.OpensSoftly) == 0 && !Layout.UnmappedOpensSoftly);
    }

    /// <summary>The general comparison, from where the strings stopped being plain and in step.</summary>
    [SkipLocalsInit]
    private int CompareFrom(
        ReadOnlySpan<char> first, ReadOnlySpan<char> second, int start, int at, LowerDifferences differences)
    {
        Span<QueuedPoint> firstQueue = stackalloc QueuedPoint[ElementReader.UsualQueue];
        Span<QueuedPoint> secondQueue = stackalloc QueuedPoint[ElementReader.UsualQueue];
        int lowest = _rebuildsLower ? 1 : _levels;
        for (int level = 1; level <= lowest; level++)
        {
            int known = differences.At(level);
            if (known != 0)
            {
                return known;
            }

            var firstReader = new ElementReader(this, first, at, firstQueue);
            var secondReader = new ElementReader(this, second, at, secondQueue);
            uint left;
            uint right;
            do
            {
                left = firstReader.NextWeight(level);
                right = secondReader.NextWeight(level);
            }
            while (left == right && left != 0);

            firstReader.Dispose();
            secondReader.Dispose();
            if (left != right)
            {
                return left < right ? -1 : 1;
            }
        }

        return _rebuildsLower ? CompareLists(first, second, 2) : Settle(0, first, second, start);
    }

    /// <summary>Compares from a level down by building every list in full.</summary>
    [SkipLocalsInit]
    private int CompareLists(ReadOnlySpan<char> first, ReadOnlySpan<char> second, int fromLevel)
    {
        const int Length = LevelList.UsualLength;
        var left1 = new LevelList(stackalloc uint[Length]);
        var left2 = new LevelList(stackalloc uint[Length]);
        var left3 = new LevelList(stackalloc uint[Length]);
        var left4 = new LevelList(stackalloc uint[Length]);
        var right1 = new LevelList(stackalloc uint[Length]);
        var right2 = new LevelList(stackalloc uint[Length]);
        var right3 = new LevelList(stackalloc uint[Length]);
        var right4 = new LevelList(stackalloc uint[Length]);
        CollectLists(first, fromLevel, ref left1, ref left2, ref left3, ref left4);
        CollectLists(second, fromLevel, ref right1, ref right2, ref right3, ref right4);

        int order = left1.Weights.SequenceCompareTo(right1.Weights);
        order = order != 0 ? order : left2.Weights.SequenceCompareTo(right2.Weights);
        order = order != 0 ? order : left3.Weights.SequenceCompareTo(right3.Weights);
        order = order != 0 ? order : left4.Weights.SequenceCompareTo(right4.Weights);

        left1.Dispose();
        left2.Dispose();
        left3.Dispose();
        left4.Dispose();
        right1.Dispose();
        right2.Dispose();
        right3.Dispose();
        right4.Dispose();
        return Settle(Math.Sign(order), first, second, 0);
    }

    /// <summary>Turns the order of the weighted levels into the result, with the identical level last.</summary>
    private int Settle(int order, ReadOnlySpan<char> first, ReadOnlySpan<char> second, int start) =>
        order != 0 || !_endsWithCodePoints ? order : CompareCodePoints(first, second, start);

    [SkipLocalsInit]
    private int CompareCodePoints(ReadOnlySpan<char> first, ReadOnlySpan<char> second, int start)
    {
        var firstReader = new ElementReader(
            Layout, first, start, stackalloc QueuedPoint[ElementReader.UsualQueue], Decomposition.Canonical, false, NotPlain);
        var secondReader = new ElementReader(
            Layout, second, start, stackalloc QueuedPoint[ElementReader.UsualQueue], Decomposition.Canonical, false, NotPlain);
        int left;
        int right;
        do
        {
            left = firstReader.NextNormalized();
            right = secondReader.NextNormalized();
        }
        while (left == right && left >= 0);

        firstReader.Dispose();
        secondReader.Dispose();
        return left.CompareTo(right);
    }

    /// <summary>Builds the finished lists of the levels that take part, from a level down, in one pass.</summary>
    [SkipLocalsInit]
    private void CollectLists(
        ReadOnlySpan<char> text,
        int fromLevel,
        ref LevelList first,
        ref LevelList second,
        ref LevelList third,
        ref LevelList fourth)
    {
        bool has1 = fromLevel <= 1;
        bool has2 = _levels >= 2;
        bool has3 = _levels >= 3;
        bool has4 = _levels >= 4;
        bool groups1 = has1 && NeedsGroups(1);
        bool groups2 = has2 && NeedsGroups(2);
        bool groups3 = has3 && NeedsGroups(3);
        bool groups4 = has4 && NeedsGroups(4);
        bool anyGroups = groups1 || groups2 || groups3 || groups4;

        var reader = new ElementReader(this, text, 0, stackalloc QueuedPoint[ElementReader.UsualQueue]);
        while (true)
        {
            int plain = anyGroups ? -1 : reader.NextPlain();
            if (plain >= 0)
            {
                ref readonly var found = ref Layout.Elements[plain];
                if (has1)
                {
                    first.AddWeight(found.W1);
                }

                if (has2)
                {
                    second.AddWeight(found.W2);
                }

                if (has3)
                {
                    third.AddWeight(found.W3);
                }

                if (has4)
                {
                    fourth.AddWeight(IsShifted ? uint.MaxValue : found.W4);
                }

                continue;
            }

            if (!reader.NextElement(out var element))
            {
                break;
            }

            if (anyGroups && element.BeginsGroup)
            {
                int owner = reader.Owner;
                BeginGroup(groups1, 1, owner, ref first);
                BeginGroup(groups2, 2, owner, ref second);
                BeginGroup(groups3, 3, owner, ref third);
                BeginGroup(groups4, 4, owner, ref fourth);
            }

            if (has1)
            {
                first.Add(element.W1);
            }

            if (has2)
            {
                second.Add(element.W2);
            }

            if (has3)
            {
                third.Add(element.W3);
            }

            if (has4)
            {
                fourth.Add(element.W4);
            }
        }

        reader.Dispose();
        Finish(groups1, 1, ref first);
        Finish(groups2, 2, ref second);
        Finish(groups3, 3, ref third);
        Finish(groups4, 4, ref fourth);
    }

    private void BeginGroup(bool isNeeded, int level, int owner, ref LevelList list)
    {
        if (isNeeded)
        {
            list.BeginGroup(_backwardsChars[level] is { } set && set.Contains(owner));
        }
    }

    private void Finish(bool hasGroups, int level, ref LevelList list)
    {
        bool isBackwards = level == 2 && _isBackwards;
        if (hasGroups)
        {
            list.Rebuild(isBackwards, _positionLevel == level);
        }
        else if (isBackwards)
        {
            list.Reverse();
        }
    }

    /// <summary>The first difference at each lower level, found while the lists run in step.</summary>
    private struct LowerDifferences
    {
        private sbyte _second;
        private sbyte _third;
        private sbyte _fourth;

        public readonly bool Any => _second != 0 || _third != 0 || _fourth != 0;

        /// <summary>
        /// Takes in two elements with the same primary. Returns false, changing nothing, when only
        /// one of them has a weight at some level, because the lists then fall out of step.
        /// </summary>
        public bool Note(in CollationElement left, in CollationElement right, bool isShifted)
        {
            if ((left.W2 == 0) != (right.W2 == 0)
                || (left.W3 == 0) != (right.W3 == 0)
                || (!isShifted && (left.W4 == 0) != (right.W4 == 0)))
            {
                return false;
            }

            Note(ref _second, left.W2, right.W2);
            Note(ref _third, left.W3, right.W3);
            if (!isShifted)
            {
                Note(ref _fourth, left.W4, right.W4);
            }

            return true;
        }

        public readonly int At(int level) => level switch
        {
            2 => _second,
            3 => _third,
            4 => _fourth,
            _ => 0,
        };

        public readonly int First(int levels)
        {
            int order = 0;
            for (int level = 2; level <= levels && order == 0; level++)
            {
                order = At(level);
            }

            return order;
        }

        private static void Note(ref sbyte difference, uint left, uint right)
        {
            if (difference == 0 && left != right)
            {
                difference = (sbyte)(left < right ? -1 : 1);
            }
        }
    }
}
