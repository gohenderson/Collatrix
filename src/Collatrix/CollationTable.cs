// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;

namespace Collatrix;

/// <summary>
/// A loaded collation table (SPEC.md section 2). It is immutable; bind it to settings with
/// <see cref="Bind"/> to compare strings, make keys or read elements.
/// </summary>
public sealed class CollationTable
{
    internal readonly TableLayout Layout;
    internal readonly Dictionary<MappingKey, CollationElement[]> Mappings;

    private CollationTable(TableRules rules, Dictionary<MappingKey, CollationElement[]> mappings)
    {
        Mappings = mappings;
        Layout = new TableLayout(rules, mappings);
    }

    /// <summary>The number of weighted levels, 3 or 4.</summary>
    public int Levels => Rules.Levels;

    /// <summary>The text of <c>@source</c>, empty when the table has none.</summary>
    public string Source => Rules.Source;

    /// <summary>The weight given by <c>@variable-top</c>, if the table has the directive.</summary>
    public uint? VariableTop => Rules.VariableTop;

    /// <summary>The number of mappings.</summary>
    public int MappingCount => Mappings.Count;

    internal TableRules Rules => Layout.Rules;

    /// <summary>Loads a full table from the bytes of its file, gzip-compressed or not.</summary>
    /// <exception cref="TableFormatException">The table is malformed, or is a delta table.</exception>
    public static CollationTable Load(ReadOnlySpan<byte> data) => FromText(TableText.Parse(data));

    /// <summary>Loads a full table from a file, gzip-compressed or not.</summary>
    /// <exception cref="TableFormatException">The table is malformed, or is a delta table.</exception>
    public static CollationTable Load(string path) => Load(File.ReadAllBytes(path));

    /// <summary>Loads a delta table over its base, which stays as it is.</summary>
    /// <exception cref="TableFormatException">The table is malformed, or does not fit the base.</exception>
    public static CollationTable Load(ReadOnlySpan<byte> data, CollationTable baseTable)
    {
        if (baseTable is null)
        {
            throw new ArgumentNullException(nameof(baseTable));
        }

        return FromDelta(TableText.Parse(data), baseTable);
    }

    /// <summary>Loads a delta table from a file over its base, which stays as it is.</summary>
    /// <exception cref="TableFormatException">The table is malformed, or does not fit the base.</exception>
    public static CollationTable Load(string path, CollationTable baseTable) => Load(File.ReadAllBytes(path), baseTable);

    /// <summary>Binds the table to settings; null stands for the defaults.</summary>
    /// <exception cref="ArgumentException">A setting has no such value, or does not suit the table.</exception>
    public BoundTable Bind(CollationSettings? settings = null) => new(this, settings ?? new CollationSettings());

    /// <summary>
    /// Whether two tables are the same in the sense of SPEC.md section 2.6: the same mappings and
    /// the same value for every directive.
    /// </summary>
    public bool IsSameAs(CollationTable other)
    {
        if (other is null)
        {
            throw new ArgumentNullException(nameof(other));
        }

        if (Levels != other.Levels || Source != other.Source || MappingCount != other.MappingCount)
        {
            return false;
        }

        foreach (var id in TableRules.Inheritable)
        {
            if (!Rules.Same(id, other.Rules))
            {
                return false;
            }
        }

        foreach (var mapping in Mappings)
        {
            if (!other.Mappings.TryGetValue(mapping.Key, out var elements)
                || !mapping.Value.AsSpan().SequenceEqual(elements))
            {
                return false;
            }
        }

        return true;
    }

    internal static CollationTable FromText(TableText text)
    {
        if (text.IsDelta)
        {
            throw new TableFormatException("This is a delta table; it needs its base table.", text.LineOf("base"));
        }

        return new CollationTable(text.Rules, text.Mappings);
    }

    /// <summary>The table that the equivalent full text of a delta would give (section 2.5).</summary>
    private static CollationTable FromDelta(TableText delta, CollationTable baseTable)
    {
        if (!delta.IsDelta)
        {
            throw new TableFormatException("This is a full table; it cannot be loaded over a base.");
        }

        if (delta.BaseMappings is { } expected && expected != (ulong)baseTable.MappingCount)
        {
            throw new TableFormatException(
                "The base has " + baseTable.MappingCount + " mappings, not " + expected + "; it is not the one the delta was made for.",
                delta.LineOf("base-mappings"));
        }

        if (delta.LineOf("levels") != 0 && delta.Rules.Levels != baseTable.Levels)
        {
            throw new TableFormatException("A delta table cannot change the number of levels.", delta.LineOf("levels"));
        }

        delta.CheckLevels(baseTable.Levels);

        var rules = baseTable.Rules.Copy();
        rules.Source = delta.Rules.Source;
        var defaults = new TableRules();
        foreach (var id in TableRules.Inheritable)
        {
            if (delta.States(id))
            {
                rules.Take(id, delta.Rules);
            }
            else if (delta.Unset.ContainsKey(id))
            {
                rules.Take(id, defaults);
            }
        }

        var mappings = new Dictionary<MappingKey, CollationElement[]>(baseTable.Mappings);
        foreach (var removed in delta.Removed)
        {
            if (!mappings.Remove(removed.Key))
            {
                throw new TableFormatException("The base has no such mapping to remove.", removed.Value);
            }
        }

        foreach (var mapping in delta.Mappings)
        {
            mappings[mapping.Key] = mapping.Value;
        }

        return new CollationTable(rules, mappings);
    }
}
