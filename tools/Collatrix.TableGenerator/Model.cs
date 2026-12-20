// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Collatrix.TableGenerator;

/// <summary>A primary weight of the model (generator SPEC.md section 5.4).</summary>
internal sealed class Atom
{
    /// <summary>The string that introduced it.</summary>
    public required string Defining;

    /// <summary>A string whose only primary it is, or null for a hidden atom.</summary>
    public string? Text;

    /// <summary>The modelled unit that stands for it in probes of the lower levels.</summary>
    public Unit? Standard;

    /// <summary>For a hidden atom, the atoms that precede it in the expansion that defines it.</summary>
    public Atom[] Before = Array.Empty<Atom>();

    public bool IsVariable;

    /// <summary>Its place in <see cref="Model.Atoms"/>.</summary>
    public int Position;
}

/// <summary>A collation element whose weights are variables; -1 stands for a weight of 0.</summary>
internal readonly record struct Element(Atom? Primary, int Secondary, int Tertiary);

/// <summary>A string the table maps: a single or a contraction, with its elements.</summary>
internal sealed class Unit
{
    public required string Text;
    public required int FirstLevel;
    public Element[] Elements = Array.Empty<Element>();

    /// <summary>The step that modelled it, for the report.</summary>
    public string Step = "";

    /// <summary>The units whose elements it has, but for weights of level 3 of its own.</summary>
    public List<Unit>? Pieces;

    /// <summary>The piece that has a level 3 weight of the unit's own, or -1.</summary>
    public int OwnPiece = -1;

    /// <summary>How many pieces from the front have their weights of level 3 settled.</summary>
    public int SettledPieces = -1;

    /// <summary>The parts that a contraction would be without its mapping.</summary>
    public Unit[]? Parts;

    /// <summary>Whether a contraction is written as the prefix context x | y (section 5.7).</summary>
    public bool IsPrefixContext;

    public int FirstCodePoint => char.IsHighSurrogate(Text[0]) && Text.Length > 1 ? char.ConvertToUtf32(Text[0], Text[1]) : Text[0];
}

/// <summary>
/// The model of a configuration: what each string maps to, in weight variables, and the directives
/// (generator SPEC.md sections 1 and 5).
/// </summary>
internal sealed class Model
{
    private int _longestUnit = 2;

    /// <summary>Every primary, hidden ones included, in ascending order.</summary>
    public List<Atom> Atoms { get; } = new();

    /// <summary>The weight variables of levels 2 and 3, by level.</summary>
    public WeightVariables?[] Variables { get; } = { null, null, new WeightVariables(), new WeightVariables() };

    public Dictionary<string, Unit> Units { get; } = new();

    /// <summary>
    /// A completely ignorable starter. Put between two strings it keeps them from contracting,
    /// reordering or exchanging marks, and adds no weight. Empty when the host has none.
    /// </summary>
    public string Separator = "";

    /// <summary>The first anchor, whose lower weights are the common ones.</summary>
    public required string Anchor;

    /// <summary>How many of the last atoms lie above the unmapped code points (section 5.11).</summary>
    public int AtomsAbove;

    public bool Backwards;
    public SortedSet<int>?[] BackwardsChars { get; } = new SortedSet<int>?[4];
    public SortedSet<int>? Prevowels;

    /// <summary>The followers F; null when it is every code point not in P.</summary>
    public SortedSet<int>? PrevowelFollowers;
    public bool Discontiguous;

    public void Add(Unit unit)
    {
        Units[unit.Text] = unit;
        _longestUnit = Math.Max(_longestUnit, unit.Text.Length);
    }

    /// <summary>Strings one after another, kept apart by the separator.</summary>
    public string Join(params IEnumerable<string> parts)
    {
        var text = new StringBuilder();
        foreach (string part in parts)
        {
            if (text.Length != 0 && part.Length != 0)
            {
                text.Append(Separator);
            }

            text.Append(part);
        }

        return text.ToString();
    }

    public string Join(IEnumerable<Unit> units)
    {
        var texts = new List<string>();
        foreach (var unit in units)
        {
            texts.Add(unit.Text);
        }

        return Join(texts);
    }

    /// <summary>
    /// The units of a string put together by <see cref="Join(IEnumerable{Unit})"/>. The separator
    /// counts where code points are read backwards in runs, because it ends a run.
    /// </summary>
    public List<Unit> Spread(List<Unit> units)
    {
        if (Separator.Length == 0 || (BackwardsChars[2] is null && BackwardsChars[3] is null))
        {
            return units;
        }

        var spread = new List<Unit>();
        foreach (var unit in units)
        {
            if (spread.Count != 0)
            {
                spread.Add(Units[Separator]);
            }

            spread.Add(unit);
        }

        return spread;
    }

    /// <summary>
    /// The units the model reads a string as: pre-vowels moved, then the longest match each time.
    /// Returns null when a code point has no unit.
    /// </summary>
    public List<Unit>? Segment(string text)
    {
        if (Prevowels is not null)
        {
            text = MovePrevowels(text);
        }

        var units = new List<Unit>();
        for (int at = 0; at < text.Length;)
        {
            Unit? match = null;
            for (int length = Math.Min(_longestUnit, text.Length - at); length > 0 && match is null; length--)
            {
                Units.TryGetValue(text.Substring(at, length), out match);
            }

            if (match is null)
            {
                return null;
            }

            units.Add(match);
            at += match.Text.Length;
        }

        return units;
    }

    /// <summary>The primaries of a list of units.</summary>
    public static List<Atom> PrimariesOf(IEnumerable<Unit> units)
    {
        var primaries = new List<Atom>();
        foreach (var unit in units)
        {
            foreach (var element in unit.Elements)
            {
                if (element.Primary is { } primary)
                {
                    primaries.Add(primary);
                }
            }
        }

        return primaries;
    }

    /// <summary>The finished list of level 2 or 3 for a list of units (ENGINE 5.1.3 and 5.1.4).</summary>
    public List<int> ListOf(IReadOnlyList<Unit> units, int level)
    {
        var variables = Variables[level]!;
        var list = new List<int>();

        void Add(Unit unit)
        {
            foreach (var element in unit.Elements)
            {
                int variable = level == 2 ? element.Secondary : element.Tertiary;
                if (variable >= 0)
                {
                    list.Add(variables.Find(variable));
                }
            }
        }

        var set = BackwardsChars[level];
        for (int i = 0; i < units.Count; i++)
        {
            int end = i;
            while (set is not null && end < units.Count && set.Contains(units[end].FirstCodePoint))
            {
                end++;
            }

            for (int back = end - 1; back >= i; back--)
            {
                Add(units[back]);
            }

            if (end == i)
            {
                Add(units[i]);
            }
            else
            {
                i = end - 1;
            }
        }

        if (level == 2 && Backwards)
        {
            list.Reverse();
        }

        return list;
    }

    /// <summary>
    /// Reads a probe result as facts between weight variables (section 5.6): equality at the levels
    /// below the one that differs, and an order at that one.
    /// </summary>
    public void ReadFact(IReadOnlyList<Unit> first, IReadOnlyList<Unit> second, Relation relation)
    {
        if (relation.Level == 1 || !SamePrimaries(first, second))
        {
            return;
        }

        for (int level = 2; level <= 3; level++)
        {
            var left = ListOf(first, level);
            var right = ListOf(second, level);
            int at = 0;
            while (at < left.Count && at < right.Count && left[at] == right[at])
            {
                at++;
            }

            bool isDifferent = at < left.Count && at < right.Count;
            if (relation.Level == level)
            {
                if (isDifferent)
                {
                    Variables[level]!.AddFact(left[at], right[at], relation.Sign, first, second);
                }

                return;
            }

            if (isDifferent)
            {
                if (left.Count != right.Count)
                {
                    return;
                }

                // Equal lists that the model gives in two ways differ in one variable, or have two
                // neighbours swapped; if they differ in more, the model has another structure and
                // says nothing about which are equal.
                bool isSwapped = at + 1 < left.Count && left[at] == right[at + 1] && left[at + 1] == right[at];
                int same = at + (isSwapped ? 2 : 1);
                if (left.Skip(same).SequenceEqual(right.Skip(same)))
                {
                    Variables[level]!.Join(left[at], right[at]);
                }
            }
        }
    }

    public void NumberAtoms()
    {
        for (int i = 0; i < Atoms.Count; i++)
        {
            Atoms[i].Position = i;
        }
    }

    private static bool SamePrimaries(IReadOnlyList<Unit> first, IReadOnlyList<Unit> second)
    {
        var left = PrimariesOf(first);
        var right = PrimariesOf(second);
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

    private string MovePrevowels(string text)
    {
        var points = new List<int>(CodePointText.CodePoints(text));
        for (int i = 0; i + 1 < points.Count; i++)
        {
            if (Prevowels!.Contains(points[i])
                && (PrevowelFollowers?.Contains(points[i + 1]) ?? !Prevowels.Contains(points[i + 1])))
            {
                (points[i], points[i + 1]) = (points[i + 1], points[i]);
                i++;
            }
        }

        var moved = new StringBuilder();
        foreach (int point in points)
        {
            moved.Append(CodePointText.Of(point));
        }

        return moved.ToString();
    }
}
