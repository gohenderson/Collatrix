// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;

namespace Collatrix;

/// <summary>
/// The left side of a mapping: the code points it consumes and, for a prefix context, the code
/// points that must come before them (SPEC.md section 2.1).
/// </summary>
internal readonly struct MappingKey : IEquatable<MappingKey>, IComparable<MappingKey>
{
    private static readonly int[] NoContext = new int[0];

    public readonly int[] Before;
    public readonly int[] Points;
    private readonly int _hash;

    public MappingKey(int[] points, int[]? before = null)
    {
        Points = points;
        Before = before ?? NoContext;
        uint hash = (uint)Before.Length;
        foreach (int point in Before)
        {
            hash = (hash ^ (uint)point) * 16777619u;
        }

        foreach (int point in points)
        {
            hash = (hash ^ (uint)point) * 16777619u;
        }

        _hash = (int)(hash ^ (hash >> 15));
    }

    public bool HasContext => Before.Length != 0;

    public bool Equals(MappingKey other) =>
        _hash == other._hash
        && Points.AsSpan().SequenceEqual(other.Points)
        && Before.AsSpan().SequenceEqual(other.Before);

    public override bool Equals(object? obj) => obj is MappingKey other && Equals(other);

    public override int GetHashCode() => _hash;

    /// <summary>The order of section 2.6: by the points matched, the plain mapping before its contexts.</summary>
    public int CompareTo(MappingKey other)
    {
        int order = Points.AsSpan().SequenceCompareTo(other.Points);
        return order != 0 ? order : Before.AsSpan().SequenceCompareTo(other.Before);
    }
}
