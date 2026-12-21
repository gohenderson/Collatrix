// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Collatrix.TableGenerator;

/// <summary>The commands that work on output folders alone: <c>check</c> and <c>compare</c>.</summary>
internal static class FolderCommands
{
    /// <summary>Sections 9.1 and 9.2 from the files; returns whether nothing disagrees.</summary>
    public static bool Check(string folder, TextWriter output)
    {
        var manifest = ReadManifest(folder);
        var tables = new List<CollationTable>();
        bool isClean = true;
        foreach (var row in manifest.Rows)
        {
            string path = Path.Combine(folder, "tables", row.Configuration + ".table");
            if (!File.Exists(path))
            {
                output.WriteLine(row.Configuration + ": no table");
                isClean = false;
                continue;
            }

            var table = CollationTable.Load(path);
            var results = new List<CheckResult>();
            foreach (string kind in new[] { "", ".shifted" })
            {
                string oraclePath = Path.Combine(folder, "oracles", row.Configuration + kind + ".oracle");
                if (File.Exists(oraclePath))
                {
                    var oracle = Oracle.Read(oraclePath);
                    results.Add(Checks.AgainstOracle("oracle" + kind, table, oracle));
                    results.Add(Checks.AgainstProbes("probes" + kind, table, oracle.Decomposition, oracle.IsShifted, oracle.Levels,
                        Path.Combine(folder, "probes", row.Configuration + kind + ".log")));
                }
            }

            string delta = Path.Combine(folder, "tables", row.Configuration + ".delta");
            bool deltaAgrees = !File.Exists(delta) || tables.Exists(earlier => GivesSame(delta, earlier, table));
            foreach (var result in results)
            {
                output.WriteLine(row.Configuration + ": " + result.Name + ", " + result.Pairs + " pairs, " + result.Count + " disagreements");
                foreach (var pair in result.First)
                {
                    output.WriteLine("  " + CodePointText.Hex(pair.First) + " ; " + CodePointText.Hex(pair.Second)
                        + "  host " + pair.Host + "  engine " + pair.Engine);
                }
            }

            if (!deltaAgrees)
            {
                output.WriteLine(row.Configuration + ": the delta gives the same table over none of the tables before it");
            }

            isClean &= deltaAgrees && results.Count != 0 && results.TrueForAll(result => result.Count == 0);
            tables.Add(table);
        }

        return isClean;
    }

    /// <summary>Section 10.3; returns whether the two runs are the same throughout.</summary>
    public static bool Compare(string first, string second, TextWriter output)
    {
        var left = ReadManifest(first);
        var right = ReadManifest(second);
        bool isSame = true;
        foreach (var row in left.Rows)
        {
            if (right.Rows.Find(other => other.Configuration == row.Configuration) is not { } other)
            {
                output.WriteLine(row.Configuration + " only in " + first);
                isSame = false;
            }
            else if (row.Fingerprint == other.Fingerprint && row.OracleSha256 == other.OracleSha256 && row.Fingerprint != "-")
            {
                output.WriteLine(row.Configuration + " same");
            }
            else if (row.Fingerprint == "-" || other.Fingerprint == "-")
            {
                output.WriteLine(row.Configuration + " different: a run has no table for it");
                isSame = false;
            }
            else
            {
                int mappings = DifferentMappings(first, second, row.Configuration);
                int lines = DifferentLines(ReadOracle(first, row.Configuration), ReadOracle(second, row.Configuration));
                bool isOnlyHost = mappings == 0 && lines == 0 && row.Fingerprint == other.Fingerprint;
                output.WriteLine(row.Configuration + (isOnlyHost ? " same" : " different: " + mappings + " mappings, " + lines + " oracle lines"));
                isSame &= isOnlyHost;
            }
        }

        foreach (var row in right.Rows.Where(row => !left.Rows.Exists(other => other.Configuration == row.Configuration)))
        {
            output.WriteLine(row.Configuration + " only in " + second);
            isSame = false;
        }

        return isSame;
    }

    /// <summary>The mapping and <c>@remove</c> lines of the delta between two tables.</summary>
    private static int DifferentMappings(string first, string second, string configuration)
    {
        string name = Path.Combine("tables", configuration + ".table");
        byte[] delta = TableWriter.WriteDelta(CollationTable.Load(Path.Combine(first, name)), CollationTable.Load(Path.Combine(second, name)));
        return Encoding.UTF8.GetString(delta).Split('\n')
            .Count(line => line.Length != 0 && (line[0] != '@' || line.StartsWith("@remove ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The lines to take out of both oracles, counted once per string, for the rest to be the same
    /// strings in the same order with the same relations.
    /// </summary>
    private static int DifferentLines(Oracle first, Oracle second)
    {
        var places = new Dictionary<string, int>();
        for (int i = 0; i < first.Lines.Length; i++)
        {
            places.Add(first.Lines[i].Text, i);
        }

        int[] positions = Array.ConvertAll(second.Lines, line => places.TryGetValue(line.Text, out int place) ? place : -1);
        int same = CommonOrder.Longest(positions).Count(i => second.Lines[i].FromPrevious == first.Lines[positions[i]].FromPrevious);
        int shared = positions.Count(place => place >= 0);
        return first.Lines.Length + second.Lines.Length - shared - same;
    }

    private static Oracle ReadOracle(string folder, string configuration) =>
        Oracle.Read(Path.Combine(folder, "oracles", configuration + ".oracle"));

    private static Manifest ReadManifest(string folder) =>
        Manifest.TryRead(folder) ?? throw new InputFault(folder, 0, "there is no " + Manifest.FileName);

    private static bool GivesSame(string delta, CollationTable baseTable, CollationTable full)
    {
        try
        {
            return CollationTable.Load(delta, baseTable).IsSameAs(full);
        }
        catch (TableFormatException)
        {
            return false;
        }
    }
}
