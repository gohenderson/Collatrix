// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace Collatrix;

internal enum CaseFirst
{
    Off,
    Lower,
    Upper,
}

/// <summary>One <c>@implicitweights</c> line.</summary>
internal readonly record struct ImplicitRange(int First, int Last, uint Base);

/// <summary>Names one directive, and for <c>@backwards-chars</c> its level (otherwise 0).</summary>
internal readonly record struct DirectiveId(string Name, int Level = 0)
{
    public override string ToString() => Level == 0 ? "@" + Name : "@" + Name + " " + Level;
}

/// <summary>
/// The values of a table's directives. A value equal to its default means the table does not have
/// the directive (SPEC.md section 2.5).
/// </summary>
internal sealed class TableRules
{
    public const uint DefaultUnmappedBase = 0xFBC0;
    public const int MaxLevels = 4;

    /// <summary>The directives a delta inherits and may unset, in the order they are written.</summary>
    public static readonly DirectiveId[] Inheritable =
    {
        new("unmapped"), new("compare"), new("key"), new("contractions"), new("backwards"),
        new("backwards-chars", 1), new("backwards-chars", 2), new("backwards-chars", 3), new("backwards-chars", 4),
        new("reorder-prevowels"), new("position"), new("case-first"), new("reorder-leads"), new("variable-top"),
        new("implicitweights"), new("han-core"), new("han-other"),
    };

    public int Levels = 3;
    public string Source = "";
    public uint UnmappedBase = DefaultUnmappedBase;
    public bool Discontiguous;
    public bool Backwards;
    public CodePointSet?[] BackwardsChars = new CodePointSet?[MaxLevels + 1];
    public CodePointSet? Prevowels;
    public CodePointSet? PrevowelFollowers;
    public int PositionLevel;
    public CaseFirst CaseFirst = CaseFirst.Lower;
    public byte[] LeadMap = IdentityLeadMap();
    public uint? VariableTop;
    public List<ImplicitRange> ImplicitRanges = new();
    public CodePointSet? HanCore;
    public CodePointSet? HanOther;

    public static byte[] IdentityLeadMap()
    {
        var map = new byte[256];
        for (int lead = 0; lead < map.Length; lead++)
        {
            map[lead] = (byte)lead;
        }

        return map;
    }

    public TableRules Copy()
    {
        var copy = new TableRules { Levels = Levels, Source = Source };
        foreach (var id in Inheritable)
        {
            copy.Take(id, this);
        }

        return copy;
    }

    /// <summary>Sets one directive to the value it has in <paramref name="from"/>.</summary>
    public void Take(DirectiveId id, TableRules from)
    {
        switch (id.Name)
        {
            case "unmapped": UnmappedBase = from.UnmappedBase; break;
            case "contractions": Discontiguous = from.Discontiguous; break;
            case "backwards": Backwards = from.Backwards; break;
            case "backwards-chars": BackwardsChars[id.Level] = from.BackwardsChars[id.Level]; break;
            case "reorder-prevowels":
                Prevowels = from.Prevowels;
                PrevowelFollowers = from.PrevowelFollowers;
                break;
            case "position": PositionLevel = from.PositionLevel; break;
            case "case-first": CaseFirst = from.CaseFirst; break;
            case "reorder-leads": LeadMap = from.LeadMap; break;
            case "variable-top": VariableTop = from.VariableTop; break;
            case "implicitweights": ImplicitRanges = from.ImplicitRanges; break;
            case "han-core": HanCore = from.HanCore; break;
            case "han-other": HanOther = from.HanOther; break;
        }
    }

    public bool Same(DirectiveId id, TableRules other) => id.Name switch
    {
        "unmapped" => UnmappedBase == other.UnmappedBase,
        "contractions" => Discontiguous == other.Discontiguous,
        "backwards" => Backwards == other.Backwards,
        "backwards-chars" => Equals(BackwardsChars[id.Level], other.BackwardsChars[id.Level]),
        "reorder-prevowels" => Equals(Prevowels, other.Prevowels) && Equals(PrevowelFollowers, other.PrevowelFollowers),
        "position" => PositionLevel == other.PositionLevel,
        "case-first" => CaseFirst == other.CaseFirst,
        "reorder-leads" => LeadMap.AsSpan().SequenceEqual(other.LeadMap),
        "variable-top" => VariableTop == other.VariableTop,
        "implicitweights" => SameRanges(ImplicitRanges, other.ImplicitRanges),
        "han-core" => Equals(HanCore, other.HanCore),
        "han-other" => Equals(HanOther, other.HanOther),
        _ => true,
    };

    private static bool SameRanges(List<ImplicitRange> left, List<ImplicitRange> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Count; i++)
        {
            if (left[i] != right[i])
            {
                return false;
            }
        }

        return true;
    }
}
