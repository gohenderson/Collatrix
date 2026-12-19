// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Buffers;
using System.Runtime.CompilerServices;

namespace Collatrix;

/// <summary>
/// The list of one level's weights (SPEC.md section 5.1), with the steps that work on a finished
/// list. Element groups are recorded only when one of those steps needs them.
/// </summary>
internal ref struct LevelList
{
    public const int UsualLength = 64;

    private Span<uint> _weights;
    private uint[]? _rentedWeights;
    private int _count;
    private WeightGroup[]? _groups;
    private int _groupCount;

    public LevelList(Span<uint> buffer)
    {
        this = default;
        _weights = buffer;
    }

    public readonly ReadOnlySpan<uint> Weights => _weights.Slice(0, _count);

    public void Dispose()
    {
        if (_rentedWeights is { } weights)
        {
            _rentedWeights = null;
            _weights = default;
            ArrayPool<uint>.Shared.Return(weights);
        }

        if (_groups is { } groups)
        {
            _groups = null;
            ArrayPool<WeightGroup>.Shared.Return(groups);
        }
    }

    /// <summary>Adds a weight, unless it is 0, to a list without groups.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AddWeight(uint weight)
    {
        if (weight != 0)
        {
            if ((uint)_count < (uint)_weights.Length)
            {
                _weights[_count++] = weight;
            }
            else
            {
                Append(weight);
            }
        }
    }

    /// <summary>Adds a weight, unless it is 0, to the list and to its latest group.</summary>
    public void Add(uint weight)
    {
        if (weight == 0)
        {
            return;
        }

        Append(weight);
        if (_groupCount != 0)
        {
            _groups![_groupCount - 1].Length++;
        }
    }

    public void BeginGroup(bool ownerReadsBackwards)
    {
        _groups ??= ArrayPool<WeightGroup>.Shared.Rent(UsualLength);
        if (_groupCount == _groups.Length)
        {
            var larger = ArrayPool<WeightGroup>.Shared.Rent(_groupCount * 2);
            _groups.AsSpan(0, _groupCount).CopyTo(larger);
            ArrayPool<WeightGroup>.Shared.Return(_groups);
            _groups = larger;
        }

        _groups[_groupCount++] = new WeightGroup { Start = _count, Length = 0, ReadsBackwards = ownerReadsBackwards };
    }

    /// <summary>The whole-level backward step of section 5.1.3, when no other step needs the groups.</summary>
    public readonly void Reverse() => _weights.Slice(0, _count).Reverse();

    /// <summary>The steps of sections 5.1.4, 5.1.3 and 5.1.6, in that order.</summary>
    public void Rebuild(bool isBackwards, bool hasPositions)
    {
        var groups = _groups.AsSpan(0, _groupCount);
        for (int at = 0; at < groups.Length; at++)
        {
            int end = at;
            while (end < groups.Length && groups[end].ReadsBackwards)
            {
                end++;
            }

            if (end > at)
            {
                groups.Slice(at, end - at).Reverse();
                at = end;
            }
        }

        if (isBackwards)
        {
            groups.Reverse();
        }

        var source = new LevelList(_weights) { _rentedWeights = _rentedWeights };
        _rentedWeights = ArrayPool<uint>.Shared.Rent(Math.Max(UsualLength, _count));
        _weights = _rentedWeights;
        _count = 0;

        uint position = 1;
        foreach (ref readonly var group in groups)
        {
            if (group.Length == 0)
            {
                position++;
                continue;
            }

            if (hasPositions)
            {
                Append(position);
                position = 1;
            }

            for (int i = 0; i < group.Length; i++)
            {
                Append(source._weights[isBackwards ? group.Start + group.Length - 1 - i : group.Start + i]);
            }
        }

        source.Dispose();
    }

    private void Append(uint weight)
    {
        if (_count == _weights.Length)
        {
            var larger = ArrayPool<uint>.Shared.Rent(_count * 2);
            _weights.CopyTo(larger);
            if (_rentedWeights is { } rented)
            {
                ArrayPool<uint>.Shared.Return(rented);
            }

            _rentedWeights = larger;
            _weights = larger;
        }

        _weights[_count++] = weight;
    }

    /// <summary>An element group's weights at this level.</summary>
    private struct WeightGroup
    {
        public int Start;
        public int Length;
        public bool ReadsBackwards;
    }
}
