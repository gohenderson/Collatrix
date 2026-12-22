// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Collatrix.TableGenerator;

/// <summary>One run: every configuration of a run file against one host (generator SPEC.md sections 3 to 10).</summary>
internal sealed class Generation : IDisposable
{
    /// <summary>The generator's version, part of every table's stamp.</summary>
    public const string Version = "1.5.0";

    private readonly RunFile _run;
    private readonly UnicodeFiles _unicode;
    private readonly Options _options;
    private readonly string _folder;
    private readonly TextWriter _progress;
    private readonly Host? _host;
    private readonly Manifest _manifest;
    private readonly Report _report;
    private readonly Dictionary<string, (CollationTable Table, ModelWeights Weights)> _finished = new();

    public Generation(RunFile run, UnicodeFiles unicode, Options options, string folder, TextWriter progress)
    {
        _run = run;
        _unicode = unicode;
        _options = options;
        _folder = folder;
        _progress = progress;
        foreach (string part in new[] { "tables", "oracles", "probes" })
        {
            Directory.CreateDirectory(Path.Combine(folder, part));
        }

        var earlier = Manifest.TryRead(folder);
        _host = options.Adapter.Count == 0 ? null : new Host(options.Adapter, options.Processes);
        string identity = _host?.ReadIdentity()
            ?? earlier?.Host
            ?? throw new InputFault(folder, 0, "without an adapter, the folder must hold an earlier run");
        _manifest = Manifest.Start(Version, identity, run.Sha256);
        if (earlier is null || !earlier.IsSameRun(_manifest))
        {
            foreach (string log in Directory.GetFiles(Path.Combine(folder, "probes"), "*.log"))
            {
                File.Delete(log);
            }
        }

        _manifest.Write(folder, false);
        _report = new Report(Version, identity, options);
    }

    /// <summary>Runs every configuration; returns whether all of them are conforming.</summary>
    public bool Run()
    {
        foreach (var configuration in _run.Configurations)
        {
            var clock = Stopwatch.StartNew();
            try
            {
                RunOne(configuration, clock);
            }
            catch (ConfigurationFailure failure)
            {
                _report.AddFailure(configuration, failure.Message);
                _manifest.Rows.Add(new ManifestRow(configuration.Id, false, 0, "-", "-", "-", 0, 0));
                _host?.Dispose();
            }

            _manifest.Write(_folder, false);
        }

        _manifest.Write(_folder, true);
        _report.Write(Path.Combine(_folder, "report.txt"));
        return _manifest.Rows.TrueForAll(row => row.IsConforming);
    }

    public void Dispose() => _host?.Dispose();

    private void RunOne(Configuration configuration, Stopwatch clock)
    {
        (CollationTable Table, ModelWeights Weights)? based = null;
        if (configuration.Base is not null)
        {
            based = _finished.TryGetValue(configuration.Base, out var found)
                ? found
                : throw new ConfigurationFailure("its base " + configuration.Base + " has no table");
        }

        var findings = new Findings();
        var checks = new List<CheckResult>();
        string probePath = Path.Combine(_folder, "probes", configuration.Id + ".log");
        string shiftedPath = Path.Combine(_folder, "probes", configuration.Id + ".shifted.log");

        // With the host's plain settings: the model, the oracle, and the sample asked again.
        _host?.Open(configuration.HostTag, configuration.HostSettings);
        using var probes = new ProbeSession(_host, probePath, configuration.Verify);
        var builder = new ModelBuilder(configuration, _unicode, _options, probes, findings);
        Tell(configuration, "building the model", clock);
        builder.Build();
        var outside = SampleOutside(builder, probes);
        string[] corpus = Oracle.Corpus(configuration, builder, outside);
        Tell(configuration, "sorting " + corpus.Length + " strings for the oracle", clock);
        var oracle = Oracle.Create(configuration, _manifest.Host, false, configuration.Verify, probes.Sort(corpus));
        AskAgain(probes, findings);
        long count = probes.Count;
        probes.Dispose();

        Oracle? shiftedOracle = null;
        if (configuration.HostSettingsShifted is { } shiftedSettings)
        {
            _host?.Open(configuration.HostTag, shiftedSettings);
            using var shifted = new ProbeSession(_host, shiftedPath, "4");
            builder.FindVariable(shifted);
            shiftedOracle = Oracle.Create(configuration, _manifest.Host, true, "4", shifted.Sort(corpus));
            AskAgain(shifted, findings);
            count += shifted.Count;
        }

        Tell(configuration, "assigning weights", clock);
        builder.ReadAllFacts(oracle.Lines, shiftedOracle?.Lines);
        var conflicts = new List<string>();
        var weights = ModelWeights.Assign(
            builder.Model, builder.HostOrder, _unicode.Blocks, builder.Repertoire, _options.ImplicitPart, configuration.PrimaryWidth, based?.Weights, conflicts, findings.Notes);
        foreach (string conflict in conflicts)
        {
            findings.Contradict("5.6: these probes contradict others about the order of two weights: " + conflict);
        }

        string source = StampOf(configuration);
        var table = ModelTable.Create(builder.Model, weights, source);
        Tell(configuration, "checking", clock);
        var oracleCheck = Checks.AgainstOracle("oracle", table, oracle);
        if (oracleCheck.Count != 0 && UsePrefixContexts(builder, weights, source, oracle, oracleCheck, findings))
        {
            table = ModelTable.Create(builder.Model, weights, source);
            oracleCheck = Checks.AgainstOracle("oracle", table, oracle);
        }

        checks.Add(oracleCheck);
        checks.Add(Checks.AgainstProbes("probes", table, configuration.EngineDecomposition, false, configuration.Verify, probePath));
        if (shiftedOracle is not null)
        {
            checks.Add(Checks.AgainstOracle("shifted oracle", table, shiftedOracle));
            checks.Add(Checks.AgainstProbes("shifted probes", table, configuration.EngineDecomposition, true, "4", shiftedPath));
        }

        byte[] text = WriteTable(configuration.Id + ".table", TableWriter.WriteFull(table));
        if (based is { } relative)
        {
            byte[] delta = WriteTable(configuration.Id + ".delta", TableWriter.WriteDelta(relative.Table, table, configuration.Base!));
            if (!CollationTable.Load(delta, relative.Table).IsSameAs(table))
            {
                findings.Contradict("7.3: the delta does not give the same table as the full one");
            }
        }

        byte[] oracleBytes = oracle.ToBytes();
        File.WriteAllBytes(Path.Combine(_folder, "oracles", configuration.Id + ".oracle"), oracleBytes);
        if (shiftedOracle is not null)
        {
            File.WriteAllBytes(Path.Combine(_folder, "oracles", configuration.Id + ".shifted.oracle"), shiftedOracle.ToBytes());
        }

        _finished.Add(configuration.Id, (table, weights));
        long disagreements = checks.Sum(check => check.Count);
        bool isConforming = disagreements == 0 && findings.Contradictions.Count == 0;
        _manifest.Rows.Add(new ManifestRow(configuration.Id, isConforming, table.MappingCount, Manifest.Sha256(text),
            Manifest.Fingerprint(table), Manifest.Sha256(oracleBytes), oracle.Lines.Length, disagreements));
        _report.Add(configuration, builder, weights, findings, checks, count, clock.Elapsed, isConforming, disagreements);
        Tell(configuration, isConforming ? "conforming" : "not conforming", clock);
    }

    /// <summary>The line of section 7.2.</summary>
    private string StampOf(Configuration configuration)
    {
        string stamp = "table-generator " + Version + "; host " + _manifest.Host + "; config " + configuration.Id
            + "; tag " + configuration.HostTag + "; settings " + configuration.HostSettings;
        return string.Concat(stamp.Select(unit => unit == '#' || char.IsControl(unit) ? '?' : unit)).Trim();
    }

    private byte[] WriteTable(string name, byte[] text)
    {
        string path = Path.Combine(_folder, "tables", name);
        File.WriteAllBytes(path, text);
        if (_options.Gzip)
        {
            File.WriteAllBytes(path + ".gz", TableWriter.Compress(text));
        }

        return text;
    }

    /// <summary>
    /// Section 5.11: code points outside the repertoire, the same number from each plane that has any
    /// and evenly spaced in it, sorted by the host along with some of the repertoire.
    /// </summary>
    private List<string> SampleOutside(ModelBuilder builder, ProbeSession probes)
    {
        var inside = new HashSet<int>(builder.Repertoire);
        var planes = new List<List<int>>();
        for (int plane = 0; plane <= 16; plane++)
        {
            var points = new List<int>();
            for (int point = plane << 16; point <= (plane << 16 | 0xFFFF); point++)
            {
                if (!inside.Contains(point) && point is < 0xD800 or > 0xDFFF)
                {
                    points.Add(point);
                }
            }

            if (points.Count != 0)
            {
                planes.Add(points);
            }
        }

        var sample = new List<string>();
        foreach (var points in planes)
        {
            int share = Math.Min(points.Count, _options.OutsideSample / planes.Count);
            for (int i = 0; i < share; i++)
            {
                sample.Add(CodePointText.Of(points[(int)((long)points.Count * i / share)]));
            }
        }

        if (sample.Count != 0)
        {
            var mapped = builder.FirstLevels.Keys.ToArray();
            var strings = new HashSet<string>(sample);
            for (int i = 0; i < mapped.Length; i += Math.Max(1, mapped.Length / 200))
            {
                strings.Add(CodePointText.Of(mapped[i]));
            }

            string? greatest = null;
            var outside = new HashSet<string>(sample);
            foreach (var ranked in probes.Sort(strings.ToArray()))
            {
                greatest = outside.Contains(ranked.Text) ? ranked.Text : greatest;
            }

            builder.FindAbove(greatest!);
        }

        return sample;
    }

    /// <summary>The last part of 9.2: some probes again, to see that the host answers the same.</summary>
    private void AskAgain(ProbeSession probes, Findings findings)
    {
        if (_host is null || probes.Live == 0)
        {
            return;
        }

        probes.Flush();
        var sample = Checks.Sample(probes.LogPath, _options.RepeatEvery);
        var again = sample.ConvertAll(probe => new Probe(probe.First, probe.Second));
        _host.Answer(probes.Levels, again.ToArray());
        for (int i = 0; i < sample.Count; i++)
        {
            if (again[i].Answer != sample[i].Answer)
            {
                findings.Contradict("2.4: the host answered " + CodePointText.Hex(sample[i].First) + " ; " + CodePointText.Hex(sample[i].Second)
                    + " with " + sample[i].Answer + " and later with " + again[i].Answer);
            }
        }
    }

    /// <summary>
    /// The last part of 5.7: writes a contraction as a prefix context when strings that contain it
    /// fail the oracle and fewer of them do that way.
    /// </summary>
    private static bool UsePrefixContexts(
        ModelBuilder builder, ModelWeights weights, string source, Oracle oracle, CheckResult failed, Findings findings)
    {
        const int MostTried = 50;
        bool isChanged = false;
        var candidates = builder.Contractions.Where(unit =>
            ModelTable.PrefixElements(builder.Model, unit) > 0
            && failed.First.Exists(pair => pair.First.Contains(unit.Text, StringComparison.Ordinal) || pair.Second.Contains(unit.Text, StringComparison.Ordinal)));
        long count = failed.Count;
        foreach (var unit in candidates.Take(MostTried).ToList())
        {
            unit.IsPrefixContext = true;
            long with = Checks.AgainstOracle("", ModelTable.Create(builder.Model, weights, source), oracle).Count;
            unit.IsPrefixContext = with < count;
            if (with < count)
            {
                count = with;
                isChanged = true;
                findings.PrefixContexts++;
            }
        }

        return isChanged;
    }

    private void Tell(Configuration configuration, string what, Stopwatch clock) =>
        _progress.WriteLine(configuration.Id + ": " + what + " (" + (clock.ElapsedMilliseconds / 1000.0).ToString("F1") + " s)");
}
