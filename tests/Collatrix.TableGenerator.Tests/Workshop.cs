// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Collatrix.Tests;

namespace Collatrix.TableGenerator.Tests;

/// <summary>A configuration of a test's run file, against a simulated host with a table of its own.</summary>
internal sealed class Setup
{
    public string Id = "test";

    /// <summary>The lines of the host's table, without the first and the last one.</summary>
    public string Table = "";
    public string Decomposition = "canonical";
    public bool HasShifted;
    public string? Base;

    /// <summary>More lines for the run file.</summary>
    public string More = "";
    public string[] Seeds = Array.Empty<string>();

    /// <summary>Code points to add to those the table maps.</summary>
    public string Extra = "";
}

/// <summary>Runs the generator in folders that go away afterwards.</summary>
internal sealed class Workshop : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "table-generator-" + Guid.NewGuid().ToString("N"));
    private int _runs;

    public Workshop(string data)
    {
        Data = data;
        Directory.CreateDirectory(_folder);
    }

    /// <summary>The folder spec/data/unicode.</summary>
    public string Data { get; }

    public string Output { get; private set; } = "";

    public static string Dotnet => Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path
        : Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet" ? Environment.ProcessPath! : "dotnet";

    public string NewFolder() => Path.Combine(_folder, "run" + ++_runs);

    public string Simulated(string table) =>
        "\"" + Dotnet + "\" \"" + Path.Combine(AppContext.BaseDirectory, "Collatrix.TableAdapters.Simulated.dll") + "\" \"" + table + "\"";

    /// <summary>This test program as an adapter that goes wrong in some way.</summary>
    public string Faulty(string mode, string table) =>
        "\"" + Dotnet + "\" \"" + Path.Combine(AppContext.BaseDirectory, "Collatrix.TableGenerator.Tests.dll") + "\" --faulty-adapter " + mode + " \"" + table + "\"";

    public string Write(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>Writes the tables, repertoires and run file of some configurations; returns the run file's path.</summary>
    public string Prepare(params Setup[] setups)
    {
        var run = new StringBuilder();
        string prefix = "p" + ++_runs + "-";
        foreach (var setup in setups)
        {
            string table = Write(prefix + setup.Id + ".table", FullTable(setup.Table));
            var points = new SortedSet<int>();
            foreach (string lhs in new TableView(File.ReadAllBytes(table)).Mappings.Keys)
            {
                points.UnionWith(CodePointText.CodePoints(Check.Text(lhs.Replace("|", ""))));
            }

            points.UnionWith(CodePointText.CodePoints(Check.Text(setup.Extra)));
            Write(prefix + setup.Id + ".repertoire", string.Join('\n', points.Select(point => point.ToString("X4"))));
            run.Append("config ").Append(setup.Id).Append("\n  host-tag ").Append(table)
                .Append("\n  host-settings decomposition=").Append(setup.Decomposition).Append(" shifted=off\n")
                .Append(setup.HasShifted ? "  host-settings-shifted decomposition=" + setup.Decomposition + " shifted=on\n" : "")
                .Append("  engine-decomposition ").Append(setup.Decomposition).Append('\n')
                .Append("  repertoire ").Append(prefix).Append(setup.Id).Append(".repertoire\n")
                .Append(setup.Base is null ? "" : "  base " + setup.Base + "\n");
            if (setup.Seeds.Length != 0)
            {
                Write(prefix + setup.Id + ".seeds", string.Join('\n', setup.Seeds));
                run.Append("  seeds ").Append(prefix).Append(setup.Id).Append(".seeds\n");
            }

            run.Append(setup.More).Append("end\n");
        }

        return Write(prefix + "run", run.ToString());
    }

    public static string FullTable(string lines) => "@format collatrix 0\n" + lines.Trim() + "\n@end\n";

    /// <summary>The adapter for a prepared run file: the simulated host, named after its first table.</summary>
    public string AdapterFor(string runFile) =>
        Simulated(File.ReadLines(runFile).First(line => line.StartsWith("  host-tag ")).Substring(11));

    /// <summary>Runs <c>generate</c> and returns its exit code; what it printed is in <see cref="Output"/>.</summary>
    public int Generate(string runFile, string folder, string? adapter, params string[] more)
    {
        var arguments = new List<string> { "generate", runFile, folder, "--unicode", Path.Combine(Data, "15.1") };
        if (adapter is not null)
        {
            arguments.AddRange(new[] { "--adapter", adapter });
        }

        arguments.AddRange(more);
        return Run(arguments.ToArray());
    }

    public int Run(params string[] arguments)
    {
        var output = new StringWriter();
        int code = TableGenerator.Program.Run(arguments, output, output);
        Output = output.ToString();
        return code;
    }

    /// <summary>Generates from some setups, and requires that every table is conforming.</summary>
    public string Conforming(params Setup[] setups)
    {
        string run = Prepare(setups);
        string folder = NewFolder();
        int code = Generate(run, folder, AdapterFor(run));
        Check.True(code == 0, "exit code " + code + "\n" + Output + Shorten(Path.Combine(folder, "report.txt")));
        return folder;
    }

    public static string Shorten(string path) =>
        File.Exists(path) ? string.Join('\n', File.ReadLines(path).SkipWhile(line => !line.StartsWith("Configuration")).Take(70)) : "no report";

    /// <summary>With KEEP_RUNS set, the folders stay, for looking into a failure.</summary>
    public void Dispose()
    {
        if (Environment.GetEnvironmentVariable("KEEP_RUNS") is null)
        {
            Directory.Delete(_folder, true);
        }
        else
        {
            Console.WriteLine("runs kept in " + _folder);
        }
    }
}

/// <summary>A table file taken apart, to look at what the generator wrote.</summary>
internal sealed class TableView
{
    public TableView(byte[] data)
    {
        foreach (string line in Encoding.UTF8.GetString(TableWriter.Strip(data)).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line[0] == '@')
            {
                int space = line.IndexOf(' ');
                Directives.Add((space < 0 ? line : line.Substring(0, space), space < 0 ? "" : line.Substring(space + 1)));
            }
            else
            {
                string[] sides = line.Split(" ; ");
                Mappings.Add(sides[0], sides[1].TrimStart('[').TrimEnd(']').Split("]["));
            }
        }
    }

    public static TableView Of(string folder, string id = "test", string kind = ".table") =>
        new(File.ReadAllBytes(Path.Combine(folder, "tables", id + kind)));

    public List<(string Name, string Value)> Directives { get; } = new();

    /// <summary>The elements of each mapping, written with a flag and weights as in the file.</summary>
    public Dictionary<string, string[]> Mappings { get; } = new();

    public string? Value(string directive) => Directives.Find(each => each.Name == directive).Value;

    /// <summary>The contractions, with a prefix context written as the contraction it can also be.</summary>
    public SortedSet<string> Contractions() =>
        new(Mappings.Keys.Where(lhs => lhs.Contains(' ')).Select(lhs => lhs.Replace("| ", "")), StringComparer.Ordinal);

    /// <summary>The number of primaries of each single.</summary>
    public SortedDictionary<string, int> Lengths() => new(
        Mappings.Where(mapping => !mapping.Key.Contains(' ')).ToDictionary(mapping => mapping.Key, mapping => mapping.Value.Count(HasPrimary)));

    public static bool HasPrimary(string element) => element.TrimStart('.', '*', '+').Split('.')[0].Trim('0').Length != 0;
}
