// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Collatrix.TableGenerator;

/// <summary><c>report.txt</c>, written for people (generator SPEC.md section 9.4).</summary>
internal sealed class Report
{
    private readonly StringBuilder _text = new();
    private readonly List<string> _summary = new();

    public Report(string version, string host, Options options)
    {
        _text.Append("Table generator ").Append(version).Append('\n');
        _text.Append("Host: ").Append(host).Append('\n');
        _text.Append("Adapter: ").Append(options.Adapter.Count == 0 ? "none, probe logs only" : string.Join(" ", options.Adapter)).Append('\n');
        _text.Append("Options: processes ").Append(options.Processes)
            .Append(", depth ").Append(options.Depth)
            .Append(", pair-block ").Append(options.PairBlock)
            .Append(", implicit-part ").Append(options.ImplicitPart)
            .Append(", outside-sample ").Append(options.OutsideSample)
            .Append(", repeat-every ").Append(options.RepeatEvery)
            .Append(", gzip ").Append(options.Gzip ? "yes" : "no")
            .Append(", unicode ").Append(options.UnicodeFolder).Append('\n');
    }

    public void AddFailure(Configuration configuration, string message)
    {
        _text.Append("\nConfiguration ").Append(configuration.Id).Append("\n  Ended early: ").Append(message).Append('\n');
        _summary.Add(configuration.Id + " not conforming (ended early)");
    }

    public void Add(
        Configuration configuration,
        ModelBuilder builder,
        ModelWeights weights,
        Findings findings,
        List<CheckResult> checks,
        long probes,
        TimeSpan time,
        bool isConforming,
        long disagreements)
    {
        var model = builder.Model;
        _text.Append("\nConfiguration ").Append(configuration.Id).Append('\n');
        Line("repertoire", builder.Repertoire.Count);
        Line("singles mapped", builder.FirstLevels.Count);
        Line("primary classes", findings.PrimaryClasses);
        Line("atoms", model.Atoms.Count);
        Line("hidden atoms", model.Atoms.Count(atom => atom.Text is null));
        Line("expansions", findings.Expansions);
        Line("marks", builder.Marks.Count);
        Line("tertiary only", builder.TertiaryOnly.Count);
        Line("completely ignorable", findings.CompletelyIgnorable);
        for (int level = 1; level <= 3; level++)
        {
            _text.Append("  level-").Append(level).Append(" weights: ").Append(weights.CountOf(level)).Append(" in ")
                .Append(weights.WidthOf(level)).Append(" bits\n");
        }

        Line("implicit parts", weights.Parts.Count);
        Line("@implicitweights lines", weights.Parts.Sum(part => part.Intervals().Count()));
        Line("code points left to them", weights.Parts.Sum(part => part.Points.Count));
        _text.Append("  contraction test: ").Append(model.Separator.Length == 0 ? "among neighbours, as nothing is completely ignorable"
            : "against the parts kept apart by " + CodePointText.Hex(model.Separator)).Append('\n');
        Line("contractions tested", findings.ContractionsTested);
        Line("contractions found", findings.ContractionsFound);
        Line("  of these only from seeds", findings.ContractionsOnlyFromSeeds);
        Line("prefix contexts", findings.PrefixContexts);
        Line("pre-vowels", model.Prevowels?.Count ?? 0);
        Line("pre-vowel pairs mapped as contractions", findings.PrevowelPairs);
        Line("variable code points", findings.VariableCodePoints);
        _text.Append("  directives: ").Append(Directives(model)).Append('\n');
        Line("probes", probes);
        _text.Append("  time: ").Append(time.TotalSeconds.ToString("F1")).Append(" s\n");
        foreach (var check in checks)
        {
            _text.Append("  check against the ").Append(check.Name).Append(": ").Append(check.Pairs).Append(" pairs, ")
                .Append(check.Count).Append(" disagreements\n");
        }

        foreach (string note in findings.Notes)
        {
            _text.Append("  Note: ").Append(note).Append('\n');
        }

        foreach (string contradiction in findings.Contradictions)
        {
            _text.Append("  Not reproduced: ").Append(contradiction).Append('\n');
        }

        foreach (var check in checks)
        {
            foreach (var pair in check.First)
            {
                _text.Append("  Disagreement (").Append(check.Name).Append("): ").Append(CodePointText.Hex(pair.First)).Append(" ; ")
                    .Append(CodePointText.Hex(pair.Second)).Append("  host ").Append(pair.Host).Append("  engine ").Append(pair.Engine)
                    .Append("  modelled by ").Append(StepsOf(model, pair.First)).Append(" ; ").Append(StepsOf(model, pair.Second)).Append('\n');
            }
        }

        _summary.Add(configuration.Id + (isConforming ? " conforming" : " not conforming (" + disagreements + " disagreements)"));
    }

    public void Write(string path)
    {
        _text.Append("\nSummary\n");
        foreach (string line in _summary)
        {
            _text.Append("  ").Append(line).Append('\n');
        }

        File.WriteAllText(path, _text.ToString());
    }

    private static string Directives(Model model)
    {
        var names = new List<string>();
        if (model.Discontiguous)
        {
            names.Add("@contractions discontiguous");
        }

        if (model.Backwards)
        {
            names.Add("@backwards 2");
        }

        for (int level = 2; level <= 3; level++)
        {
            if (model.BackwardsChars[level] is not null)
            {
                names.Add("@backwards-chars " + level);
            }
        }

        if (model.Prevowels is not null)
        {
            names.Add("@reorder-prevowels");
        }

        return names.Count == 0 ? "none" : string.Join(", ", names);
    }

    private static string StepsOf(Model model, string text)
    {
        var units = model.Segment(text);
        return units is null ? "5.1 or 5.11" : string.Join(" + ", units.Select(unit => unit.Step));
    }

    private void Line(string name, long value) => _text.Append("  ").Append(name).Append(": ").Append(value).Append('\n');
}
