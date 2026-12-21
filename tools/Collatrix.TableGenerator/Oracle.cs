// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Collatrix.TableGenerator;

/// <summary>
/// Strings in the host's order, with the relation of each to the one before (generator SPEC.md section 8).
/// </summary>
internal sealed class Oracle
{
    private Oracle(string configuration, string host, string settings, string levels, Ranked[] lines)
    {
        Configuration = configuration;
        Host = host;
        Settings = settings;
        Levels = levels;
        Lines = lines;
    }

    public string Configuration { get; }

    public string Host { get; }

    /// <summary>The engine settings that reproduce it, as the file writes them.</summary>
    public string Settings { get; }

    public string Levels { get; }

    public Ranked[] Lines { get; }

    public bool IsShifted => Settings.Contains("shifted=on", StringComparison.Ordinal);

    public Decomposition Decomposition =>
        Settings.Contains("decomposition=none", StringComparison.Ordinal) ? Decomposition.None
        : Settings.Contains("decomposition=full", StringComparison.Ordinal) ? Decomposition.Full
        : Decomposition.Canonical;

    /// <summary>The corpus of section 8.1, without duplicates and in code point order.</summary>
    public static string[] Corpus(Configuration configuration, ModelBuilder builder, IReadOnlyList<string> outside)
    {
        var corpus = new HashSet<string>(configuration.Corpus);
        corpus.UnionWith(builder.Repertoire.Select(CodePointText.Of));
        string z1 = configuration.FirstAnchor;
        var marks = builder.Marks;
        foreach (var entry in builder.FirstLevels)
        {
            if (entry.Value != 1)
            {
                continue;
            }

            string c = CodePointText.Of(entry.Key);
            corpus.UnionWith(new[] { z1 + c, c + z1, c + c });
            if (marks.Count != 0)
            {
                corpus.Add(c + marks[0].Text);
                corpus.Add(c + marks[^1].Text);
            }
        }

        foreach (var same in new[] { marks, builder.TertiaryOnly })
        {
            for (int i = 0; i < same.Count; i++)
            {
                corpus.UnionWith(new[] { z1 + same[i].Text, same[i].Text + z1 });
                if (same.Count > 1)
                {
                    corpus.Add(z1 + same[i].Text + same[i + 1 < same.Count ? i + 1 : i - 1].Text);
                }
            }
        }

        foreach (var contraction in builder.Contractions)
        {
            corpus.Add(contraction.Text);
            corpus.UnionWith(builder.Mates(CodePointText.Last(contraction.Text)).Select(y => contraction.Text + y));
            corpus.UnionWith(marks.Select(mark => contraction.Text + mark.Text));
        }

        foreach (var members in builder.SharedClasses())
        {
            foreach (var first in members)
            {
                corpus.UnionWith(members.Where(second => second != first).Select(second => first.Text + second.Text));
            }
        }

        foreach (int prevowel in builder.Model.Prevowels ?? new SortedSet<int>())
        {
            string c = CodePointText.Of(prevowel);
            var followers = builder.Model.PrevowelFollowers?.Select(CodePointText.Of)
                ?? builder.Model.Atoms.Where(atom => atom.Text is not null && atom.Text != c).Select(atom => atom.Text!);
            corpus.UnionWith(followers.Select(y => c + y));
            corpus.UnionWith(marks.Take(1).Select(mark => c + mark.Text));
        }

        foreach (string c in outside)
        {
            corpus.Add(c);
            corpus.UnionWith(marks.Take(1).Select(mark => c + mark.Text));
        }

        string[] strings = corpus.ToArray();
        Array.Sort(strings, CodePointText.Order);
        return strings;
    }

    public static Oracle Create(Configuration configuration, string host, bool isShifted, string levels, Ranked[] lines) => new(
        configuration.Id,
        host,
        "decomposition=" + configuration.DecompositionName + (isShifted ? " strength=4 shifted=on" : " strength=3 shifted=off"),
        levels,
        lines);

    public byte[] ToBytes()
    {
        var text = new LineBuffer();
        text.Append("@oracle 1\n@config " + Configuration + "\n@host " + Host + "\n@settings " + Settings + "\n@verify " + Levels + "\n");
        for (int i = 0; i < Lines.Length; i++)
        {
            text.Append(i == 0 ? "*" : Lines[i].FromPrevious.ToString());
            text.Append(' ');
            text.AppendHex(Lines[i].Text);
            text.Append('\n');
        }

        text.Append("@end\n");
        return text.Written.ToArray();
    }

    public static Oracle Read(string path)
    {
        var header = new Dictionary<string, string>();
        var lines = new List<Ranked>();
        int number = 0;
        bool hasEnded = false;
        foreach (string line in File.ReadLines(path))
        {
            number++;
            if (hasEnded)
            {
                throw new InputFault(path, number, "there is text after @end");
            }

            int space = line.IndexOf(' ');
            string first = space < 0 ? line : line.Substring(0, space);
            string rest = space < 0 ? "" : line.Substring(space + 1);
            if (first == "@end")
            {
                hasEnded = true;
            }
            else if (first.StartsWith('@'))
            {
                header[first] = rest;
            }
            else
            {
                var relation = Relation.Equal;
                if (!CodePointText.TryParse(Encoding.ASCII.GetBytes(rest), out string text)
                    || (lines.Count == 0 ? first != "*" : !Relation.TryParse(Encoding.ASCII.GetBytes(first), out relation)))
                {
                    throw new InputFault(path, number, "expected a relation and a string");
                }

                lines.Add(new Ranked(text, relation));
            }
        }

        if (!hasEnded || header.GetValueOrDefault("@oracle") != "1")
        {
            throw new InputFault(path, number, "this is not a whole oracle file");
        }

        return new Oracle(
            header.GetValueOrDefault("@config", ""),
            header.GetValueOrDefault("@host", ""),
            header.GetValueOrDefault("@settings", ""),
            header.GetValueOrDefault("@verify", "3"),
            lines.ToArray());
    }
}
