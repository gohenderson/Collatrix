// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Collatrix.TableGenerator;

/// <summary>One configuration's row of the manifest (generator SPEC.md section 10.2).</summary>
internal sealed record ManifestRow(
    string Configuration,
    bool IsConforming,
    int Mappings,
    string TableSha256,
    string Fingerprint,
    string OracleSha256,
    int OracleLines,
    long Disagreements);

/// <summary><c>manifest.tsv</c>: what a run was made from and what came out of it.</summary>
internal sealed class Manifest
{
    public const string FileName = "manifest.tsv";
    private const string Columns = "config\tconforming\tmappings\ttable-sha256\tfingerprint\toracle-sha256\toracle-lines\tdisagreements";

    public string Generator { get; private init; } = "";

    public string Host { get; private init; } = "";

    public string RunFileSha256 { get; private init; } = "";

    public string Started { get; private init; } = "";

    public List<ManifestRow> Rows { get; } = new();

    public static Manifest Start(string generator, string host, string runFileSha256) => new()
    {
        Generator = generator,
        Host = host,
        RunFileSha256 = runFileSha256,
        Started = Now(),
    };

    /// <summary>Whether logs of an earlier run answer the same questions (section 11.3).</summary>
    public bool IsSameRun(Manifest other) =>
        Generator == other.Generator && RunFileSha256 == other.RunFileSha256 && Host == other.Host;

    public void Write(string folder, bool isFinished)
    {
        var text = new StringBuilder();
        text.Append("# generator ").Append(Generator).Append('\n');
        text.Append("# host ").Append(Host).Append('\n');
        text.Append("# run-file-sha256 ").Append(RunFileSha256).Append('\n');
        text.Append("# started ").Append(Started).Append('\n');
        text.Append("# ended ").Append(isFinished ? Now() : "-").Append('\n');
        text.Append(Columns).Append('\n');
        foreach (var row in Rows)
        {
            text.AppendJoin('\t', row.Configuration, row.IsConforming ? "yes" : "no", row.Mappings, row.TableSha256, row.Fingerprint,
                row.OracleSha256, row.OracleLines, row.Disagreements).Append('\n');
        }

        File.WriteAllText(Path.Combine(folder, FileName), text.ToString());
    }

    public static Manifest? TryRead(string folder)
    {
        string path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
        {
            return null;
        }

        var comments = new Dictionary<string, string>();
        var rows = new List<ManifestRow>();
        int number = 0;
        foreach (string line in File.ReadLines(path))
        {
            number++;
            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                int space = line.IndexOf(' ', 2);
                comments[line.Substring(2, Math.Max(0, space - 2))] = line.Substring(space + 1);
            }
            else if (line != Columns && line.Length != 0)
            {
                string[] cells = line.Split('\t');
                if (cells.Length != 8
                    || !int.TryParse(cells[2], out int mappings) || !int.TryParse(cells[6], out int lines) || !long.TryParse(cells[7], out long disagreements))
                {
                    throw new InputFault(path, number, "malformed row");
                }

                rows.Add(new ManifestRow(cells[0], cells[1] == "yes", mappings, cells[3], cells[4], cells[5], lines, disagreements));
            }
        }

        var manifest = new Manifest
        {
            Generator = comments.GetValueOrDefault("generator", ""),
            Host = comments.GetValueOrDefault("host", ""),
            RunFileSha256 = comments.GetValueOrDefault("run-file-sha256", ""),
            Started = comments.GetValueOrDefault("started", ""),
        };
        manifest.Rows.AddRange(rows);
        return manifest;
    }

    public static string Sha256(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data));

    /// <summary>The hash of a full table's text without its <c>@source</c> line.</summary>
    public static string Fingerprint(CollationTable table)
    {
        string text = Encoding.UTF8.GetString(TableWriter.WriteFull(table));
        int start = text.IndexOf("\n@source ", StringComparison.Ordinal);
        if (start >= 0)
        {
            text = text.Remove(start, text.IndexOf('\n', start + 1) - start);
        }

        return Sha256(Encoding.UTF8.GetBytes(text));
    }

    private static string Now() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
