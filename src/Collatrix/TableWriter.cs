// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Text;

namespace Collatrix;

/// <summary>Writes table files: the operations of the table tool (SPEC.md section 2.6).</summary>
public static class TableWriter
{
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>
    /// The same table file without comments and spare whitespace. A delta table comes out as a
    /// delta table, without needing its base.
    /// </summary>
    /// <exception cref="TableFormatException">The file is malformed.</exception>
    public static byte[] Strip(ReadOnlySpan<byte> data)
    {
        var text = TableText.Parse(data);
        if (!text.IsDelta)
        {
            return WriteFull(CollationTable.FromText(text));
        }

        var output = new StringBuilder();
        WriteHeader(output, text.Rules.Source);
        WriteLine(output, "@base", text.BaseText!);
        if (text.BaseMappings is { } count)
        {
            WriteLine(output, "@base-mappings", count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (text.LineOf("levels") != 0)
        {
            output.Append("@levels ").Append(text.Rules.Levels).Append('\n');
        }

        foreach (var id in TableRules.Inheritable)
        {
            if (text.Unset.ContainsKey(id))
            {
                WriteUnset(output, id);
            }
            else if (text.States(id))
            {
                WriteDirective(output, id, text.Rules);
            }
        }

        WriteRemoved(output, text.Removed.Keys);
        WriteMappings(output, text.Mappings, _ => true);
        return Finish(output);
    }

    /// <summary>A loaded table as a full table file: the equivalent full text of section 2.5.</summary>
    public static byte[] WriteFull(CollationTable table)
    {
        if (table is null)
        {
            throw new ArgumentNullException(nameof(table));
        }

        var output = new StringBuilder();
        WriteHeader(output, table.Source);
        output.Append("@levels ").Append(table.Levels).Append('\n');
        var defaults = new TableRules();
        foreach (var id in TableRules.Inheritable)
        {
            if (!table.Rules.Same(id, defaults))
            {
                WriteDirective(output, id, table.Rules);
            }
        }

        WriteMappings(output, table.Mappings, _ => true);
        return Finish(output);
    }

    /// <summary>
    /// The delta table that turns one table into another. <paramref name="baseName"/> is what
    /// <c>@base</c> says when the base has no <c>@source</c> text.
    /// </summary>
    /// <exception cref="ArgumentException">The tables have different numbers of levels.</exception>
    public static byte[] WriteDelta(CollationTable baseTable, CollationTable full, string baseName = "")
    {
        if (baseTable is null || full is null)
        {
            throw new ArgumentNullException(baseTable is null ? nameof(baseTable) : nameof(full));
        }

        if (baseTable.Levels != full.Levels)
        {
            throw new ArgumentException("The two tables have different numbers of levels.");
        }

        var output = new StringBuilder();
        WriteHeader(output, full.Source);
        WriteLine(output, "@base", baseTable.Source.Length != 0 ? baseTable.Source : AsFreeText(baseName));
        output.Append("@base-mappings ").Append(baseTable.MappingCount).Append('\n');
        var defaults = new TableRules();
        foreach (var id in TableRules.Inheritable)
        {
            if (full.Rules.Same(id, baseTable.Rules))
            {
                continue;
            }

            if (full.Rules.Same(id, defaults))
            {
                WriteUnset(output, id);
            }
            else
            {
                WriteDirective(output, id, full.Rules);
            }
        }

        var removed = new List<MappingKey>();
        foreach (var key in baseTable.Mappings.Keys)
        {
            if (!full.Mappings.ContainsKey(key))
            {
                removed.Add(key);
            }
        }

        WriteRemoved(output, removed);
        WriteMappings(output, full.Mappings, mapping =>
            !baseTable.Mappings.TryGetValue(mapping.Key, out var old) || !old.AsSpan().SequenceEqual(mapping.Value));
        return Finish(output);
    }

    /// <summary>Compresses a table file as the one gzip member that section 2.4 asks for.</summary>
    public static byte[] Compress(byte[] text) => GzipMember.Compress(text ?? throw new ArgumentNullException(nameof(text)));

    private static void WriteHeader(StringBuilder output, string source)
    {
        output.Append("@format collatrix 0\n");
        if (source.Length != 0)
        {
            WriteLine(output, "@source", source);
        }
    }

    private static void WriteLine(StringBuilder output, string name, string argument)
    {
        output.Append(name);
        if (argument.Length != 0)
        {
            output.Append(' ').Append(argument);
        }

        output.Append('\n');
    }

    private static byte[] Finish(StringBuilder output) => Utf8.GetBytes(output.Append("@end\n").ToString());

    /// <summary>A file name can hold characters that free text cannot: those become underscores.</summary>
    private static string AsFreeText(string name)
    {
        var text = new StringBuilder(name.Length);
        foreach (char unit in name)
        {
            text.Append(unit is '#' or '\uFFFD' || char.IsControl(unit) || char.IsSurrogate(unit) ? '_' : unit);
        }

        return text.ToString().Trim(' ');
    }

    private static void WriteUnset(StringBuilder output, DirectiveId id)
    {
        output.Append("@unset ").Append(id.Name);
        if (id.Level != 0)
        {
            output.Append(' ').Append(id.Level);
        }

        output.Append('\n');
    }

    private static void WriteDirective(StringBuilder output, DirectiveId id, TableRules rules)
    {
        if (id.Name == "implicitweights")
        {
            foreach (var range in rules.ImplicitRanges)
            {
                output.Append("@implicitweights ");
                WriteRange(output, range.First, range.Last);
                output.Append("; ").Append(Hex(range.Base)).Append('\n');
            }

            return;
        }

        output.Append('@').Append(id.Name).Append(' ');
        switch (id.Name)
        {
            case "unmapped": output.Append("uca ").Append(Hex(rules.UnmappedBase)); break;
            case "compare":
            case "key": output.Append("levels"); break;
            case "contractions": output.Append(rules.Discontiguous ? "discontiguous" : "contiguous"); break;
            case "backwards": output.Append('2'); break;
            case "backwards-chars":
                output.Append(id.Level).Append(' ');
                WriteSet(output, rules.BackwardsChars[id.Level]!);
                break;
            case "reorder-prevowels":
                WriteSet(output, rules.Prevowels!);
                if (rules.PrevowelFollowers is { } followers)
                {
                    output.Append(" ; ");
                    WriteSet(output, followers);
                }

                break;
            case "position": output.Append(rules.PositionLevel); break;
            case "case-first":
                output.Append(rules.CaseFirst == CaseFirst.Off ? "off" : rules.CaseFirst == CaseFirst.Upper ? "upper" : "lower");
                break;
            case "reorder-leads": WriteLeadMap(output, rules.LeadMap); break;
            case "variable-top": output.Append(Hex(rules.VariableTop!.Value)); break;
            case "han-core": WriteSet(output, rules.HanCore!); break;
            case "han-other": WriteSet(output, rules.HanOther!); break;
        }

        output.Append('\n');
    }

    private static void WriteLeadMap(StringBuilder output, byte[] map)
    {
        bool isFirst = true;
        for (int lead = 0; lead < map.Length; lead++)
        {
            if (map[lead] != lead)
            {
                output.Append(isFirst ? "" : " ").Append(lead.ToString("X2")).Append('>').Append(map[lead].ToString("X2"));
                isFirst = false;
            }
        }

        if (isFirst)
        {
            // The identity still needs a pair, and one that changes nothing says it.
            output.Append("01>01");
        }
    }

    private static void WriteSet(StringBuilder output, CodePointSet set)
    {
        for (int i = 0; i < set.RangeCount; i++)
        {
            var range = set.Range(i);
            output.Append(i == 0 ? "" : " ");
            WriteRange(output, range.First, range.Last);
        }
    }

    private static void WriteRange(StringBuilder output, int first, int last)
    {
        output.Append(Hex((uint)first));
        if (last != first)
        {
            output.Append("..").Append(Hex((uint)last));
        }
    }

    private static void WriteRemoved(StringBuilder output, IEnumerable<MappingKey> keys)
    {
        var sorted = new List<MappingKey>(keys);
        sorted.Sort();
        foreach (var key in sorted)
        {
            output.Append("@remove ");
            WriteKey(output, key);
            output.Append('\n');
        }
    }

    private static void WriteMappings(
        StringBuilder output,
        Dictionary<MappingKey, CollationElement[]> mappings,
        Func<KeyValuePair<MappingKey, CollationElement[]>, bool> isWanted)
    {
        var sorted = new List<MappingKey>();
        foreach (var mapping in mappings)
        {
            if (isWanted(mapping))
            {
                sorted.Add(mapping.Key);
            }
        }

        sorted.Sort();
        foreach (var key in sorted)
        {
            WriteKey(output, key);
            output.Append(" ; ");
            foreach (var element in mappings[key])
            {
                WriteElement(output, element);
            }

            output.Append('\n');
        }
    }

    private static void WriteKey(StringBuilder output, MappingKey key)
    {
        if (key.HasContext)
        {
            WritePoints(output, key.Before);
            output.Append(" | ");
        }

        WritePoints(output, key.Points);
    }

    private static void WritePoints(StringBuilder output, int[] points)
    {
        for (int i = 0; i < points.Length; i++)
        {
            output.Append(i == 0 ? "" : " ").Append(Hex((uint)points[i]));
        }
    }

    private static void WriteElement(StringBuilder output, CollationElement element)
    {
        output.Append('[').Append(element.IsVariable ? element.BeginsGroup ? "*+" : "*" : element.BeginsGroup ? "+" : ".");
        output.Append(Hex(element.W1)).Append('.').Append(Hex(element.W2)).Append('.').Append(Hex(element.W3));
        if (element.W4 != 0)
        {
            output.Append('.').Append(Hex(element.W4));
        }

        output.Append(']');
    }

    private static string Hex(uint value) => value.ToString("X4");
}
