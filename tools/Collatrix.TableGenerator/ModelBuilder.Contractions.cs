// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Collatrix.TableGenerator;

/// <summary>Section 5.7: sequences the host orders differently from their parts.</summary>
internal sealed partial class ModelBuilder
{
    private const int SortBatch = 1 << 19;
    private const int MostContractions = 100000;

    /// <summary>The pairs with an anchor that 5.2 found to behave unlike their parts.</summary>
    private readonly SortedSet<string> _markedPairs = new(CodePointText.Order);

    /// <summary>The contractions, in the order they were found.</summary>
    public List<Unit> Contractions { get; } = new();

    /// <summary>What made a candidate pair with a code point in second place, by that code point.</summary>
    public IEnumerable<string> Mates(string single)
    {
        int point = char.ConvertToUtf32(single, 0);
        var block = _unicode.Blocks.Find(each => point >= each.First && point <= each.Last);
        return block.Name is not null && IsPaired(block) ? SinglesIn(block, 2) : new List<string>();
    }

    private void FindContractions()
    {
        // Candidates by length. Canonical decompositions are tried beside those the specification
        // names: a composed letter with a primary of its own is a contraction when decomposed.
        var candidates = new SortedDictionary<int, HashSet<string>>();
        var seeds = new HashSet<string>();
        foreach (string seed in _configuration.Seeds)
        {
            string text = Normalize(seed);
            if (AddCandidate(candidates, text))
            {
                seeds.Add(text);
            }
        }

        foreach (string pair in _markedPairs)
        {
            AddCandidate(candidates, Normalize(pair));
        }

        if (_configuration.EngineDecomposition != Decomposition.None)
        {
            foreach (int point in Repertoire)
            {
                // A syllable's parts are ordinary pairs of jamo, and there are eleven thousand of them.
                if (point is < 0xAC00 or > 0xD7A3)
                {
                    AddCandidate(candidates, Normalize(CodePointText.Of(point)));
                }
            }
        }

        var searched = new HashSet<string>();
        var found = new List<string>();
        for (int length = 2; length <= _options.Depth; length++)
        {
            var groups = new SortedDictionary<string, SortedSet<string>>(CodePointText.Order);
            foreach (string text in candidates.GetValueOrDefault(length) ?? new HashSet<string>())
            {
                string last = CodePointText.Last(text);
                Group(groups, text.Substring(0, text.Length - last.Length)).Add(last);
            }

            foreach (string before in found)
            {
                foreach (string y in Mates(CodePointText.Last(before)))
                {
                    Group(groups, before).Add(y);
                    searched.Add(before + y);
                }
            }

            if (length == 2)
            {
                foreach (var block in _unicode.Blocks)
                {
                    if (IsPaired(block))
                    {
                        var seconds = SinglesIn(block, 2);
                        foreach (string x in SinglesIn(block, 1))
                        {
                            Group(groups, x).UnionWith(seconds);
                            foreach (string y in seconds)
                            {
                                if (seeds.Contains(x + y))
                                {
                                    searched.Add(x + y);
                                }
                            }
                        }
                    }
                }
            }

            found = groups.Count == 0 ? new List<string>() : Test(groups);

            // What holds for one letter often holds for its other forms, whatever block they are in.
            for (var siblings = SiblingsOf(found, groups); siblings.Count != 0;)
            {
                var more = Test(siblings);
                siblings = SiblingsOf(more, groups);
                found.AddRange(more);
            }

            found.Sort(CodePointText.Order);
            if (found.Count > MostContractions)
            {
                throw new ConfigurationFailure("5.7: more than " + MostContractions + " contractions of " + length
                    + " code points were found, which no collation has; the host does not order strings as the engine can");
            }

            if (found.Count != 0)
            {
                AddContractions(found);
                _findings.ContractionsFound += found.Count;
                _findings.ContractionsOnlyFromSeeds += found.Count(text => seeds.Contains(text) && !searched.Contains(text));
            }
            else if (!candidates.Keys.Any(other => other > length))
            {
                break;
            }
        }

        FindDiscontiguous();
    }

    /// <summary>Whether two normalized strings are still normalized when put together.</summary>
    private bool IsNormalized(string before, string after)
    {
        byte next = _unicode.ClassOf(char.ConvertToUtf32(after, 0));
        return _configuration.EngineDecomposition == Decomposition.None || next == 0 || _unicode.LastClass(before) <= next;
    }

    private bool AddCandidate(SortedDictionary<int, HashSet<string>> candidates, string text)
    {
        int length = CodePointText.Length(text);
        if (length < 2 || Normalize(text) != text || Model.Segment(text) is null)
        {
            return false;
        }

        if (!candidates.TryGetValue(length, out var same))
        {
            candidates.Add(length, same = new HashSet<string>());
        }

        same.Add(text);
        return true;
    }

    private static SortedSet<string> Group(SortedDictionary<string, SortedSet<string>> groups, string before)
    {
        if (!groups.TryGetValue(before, out var lasts))
        {
            groups.Add(before, lasts = new SortedSet<string>(CodePointText.Order));
        }

        return lasts;
    }

    /// <summary>
    /// The strings that differ from a contraction in the form of its first or its last letter, as Ch
    /// and cH do from ch, and have not been tried. They are added to what has been.
    /// </summary>
    private SortedDictionary<string, SortedSet<string>> SiblingsOf(List<string> found, SortedDictionary<string, SortedSet<string>> tried)
    {
        var siblings = new SortedDictionary<string, SortedSet<string>>(CodePointText.Order);
        foreach (string text in found)
        {
            string last = CodePointText.Last(text);
            string before = text.Substring(0, text.Length - last.Length);
            string first = CodePointText.Of(char.ConvertToUtf32(text, 0));
            foreach (string other in FormsOf(first))
            {
                Try(other + before.Substring(first.Length), last);
            }

            foreach (string other in FormsOf(last))
            {
                Try(before, other);
            }
        }

        return siblings;

        void Try(string before, string last)
        {
            if (Group(tried, before).Add(last) && Model.Segment(before + last) is not null)
            {
                Group(siblings, before).Add(last);
            }
        }
    }

    /// <summary>The singles with the same primaries as a letter, or for a mark, only itself.</summary>
    private IEnumerable<string> FormsOf(string single)
    {
        var primaries = Model.PrimariesOf(new[] { Model.Units[single] });
        return primaries.Count == 1 && _members.TryGetValue(KeyOf(primaries), out var members)
            ? members.Select(member => member.Text).Where(text => CodePointText.Length(text) == 1)
            : new[] { single };
    }

    /// <summary>
    /// The test of 5.7 for all candidates that share all but their last code point: the host sorts
    /// them together, which probes each against its neighbours, along with strings that show where the
    /// whole group belongs. Where the model would not give the same relations, a candidate is
    /// compared with its parts kept apart by the separator. (The model may expect a difference even
    /// then: the separator ends a run of code points that are read backwards.)
    /// </summary>
    private List<string> Test(SortedDictionary<string, SortedSet<string>> groups)
    {
        var engine = Predict();
        var found = new List<string>();
        var prefixes = new List<string>(groups.Keys);
        for (int from = 0; from < prefixes.Count;)
        {
            var lists = new List<string[]>();
            var fixedStrings = new List<HashSet<string>>();
            for (int size = 0; from < prefixes.Count && size < SortBatch; from++)
            {
                string before = prefixes[from];
                var others = new HashSet<string>(SurroundingsOf(before));
                if (groups[before].Contains(Z1))
                {
                    others.Remove(before + Z1);
                }

                var strings = new List<string>(others);
                foreach (string y in groups[before])
                {
                    // A string that normalization changes never reaches the engine's lookup.
                    if (!others.Contains(before + y) && IsNormalized(before, y))
                    {
                        strings.Add(before + y);
                        _findings.ContractionsTested++;
                        if (Model.Separator.Length != 0)
                        {
                            // Its parts kept apart should come out equal. This shows a contraction
                            // that no neighbour does, one that differs below level 1 only.
                            string apart = Model.Join(Model.Segment(before + y)!);
                            if (apart != before + y && others.Add(apart))
                            {
                                strings.Add(apart);
                            }
                        }
                    }
                }

                // A seed may be alone in its group; the neighbours of its last code point go with it.
                foreach (string y in groups[before].Count <= 8 ? NeighboursOf(groups[before]) : new SortedSet<string>())
                {
                    if (!groups[before].Contains(y) && IsNormalized(before, y) && others.Add(before + y))
                    {
                        strings.Add(before + y);
                    }
                }

                lists.Add(strings.ToArray());
                fixedStrings.Add(others);
                size += strings.Count;
            }

            var sorted = _probes.Sort(lists);
            var suspects = new List<int>?[sorted.Length];
            Parallel.For(0, sorted.Length, i =>
            {
                for (int at = 1; at < sorted[i].Length; at++)
                {
                    if (engine.Relate(sorted[i][at - 1].Text, sorted[i][at].Text) != Through3(sorted[i][at].FromPrevious))
                    {
                        (suspects[i] ??= new List<int>()).Add(at);
                    }
                }
            });

            var searches = new List<IEnumerable<Probe>>();
            for (int i = 0; i < sorted.Length; i++)
            {
                if (suspects[i] is not null)
                {
                    if (Model.Separator.Length != 0)
                    {
                        searches.Add(Examine(sorted[i], suspects[i]!, fixedStrings[i], engine, found));
                    }
                    else
                    {
                        found.AddRange(OutOfPlace(sorted[i], fixedStrings[i], engine));
                    }
                }
            }

            _probes.RunTogether(searches);
        }

        found.Sort(CodePointText.Order);
        return found;
    }

    /// <summary>Follows the strings on both sides of each disagreement as long as they are contractions.</summary>
    private IEnumerable<Probe> Examine(Ranked[] sorted, List<int> disagreements, HashSet<string> fixedStrings, EngineOrder engine, List<string> found)
    {
        var waiting = new Queue<int>();
        foreach (int at in disagreements)
        {
            waiting.Enqueue(at - 1);
            waiting.Enqueue(at);
        }

        var seen = new HashSet<int>();
        while (waiting.TryDequeue(out int index))
        {
            if (index < 0 || index >= sorted.Length || !seen.Add(index) || fixedStrings.Contains(sorted[index].Text))
            {
                continue;
            }

            string text = sorted[index].Text;
            var parts = Model.Segment(text)!;
            if (parts.Count < 2)
            {
                continue;
            }

            var probe = new Probe(text, Model.Join(parts));
            yield return probe;
            if (Through3(probe.Answer) != engine.Relate(probe.First, probe.Second))
            {
                found.Add(text);
                waiting.Enqueue(index - 1);
                waiting.Enqueue(index + 1);
            }
        }
    }

    /// <summary>
    /// For a host without a separator: the candidates that have to be taken out for the rest to be in
    /// the order the model gives. The fixed strings are never taken out.
    /// </summary>
    private static List<string> OutOfPlace(Ranked[] sorted, HashSet<string> fixedStrings, EngineOrder engine)
    {
        int count = sorted.Length;
        var weight = new long[count];
        var from = new int[count];
        int best = -1;
        for (int i = 0; i < count; i++)
        {
            long own = fixedStrings.Contains(sorted[i].Text) ? count + 1 : 1;
            weight[i] = own;
            from[i] = -1;
            for (int j = 0; j < i; j++)
            {
                if (weight[j] + own > weight[i] && engine.Compare(sorted[j].Text, sorted[i].Text) <= 0)
                {
                    weight[i] = weight[j] + own;
                    from[i] = j;
                }
            }

            best = best < 0 || weight[i] > weight[best] ? i : best;
        }

        var inPlace = new bool[count];
        for (int i = best; i >= 0; i = from[i])
        {
            inPlace[i] = true;
        }

        // In place but at another distance from the one before: it differs at another level.
        int last = -1;
        var between = Relation.Equal;
        for (int i = 0; i < count; i++)
        {
            between = i > 0 && sorted[i].FromPrevious.Level != 0 && (between.Level == 0 || sorted[i].FromPrevious.Level < between.Level)
                ? sorted[i].FromPrevious
                : between;
            if (inPlace[i])
            {
                if (last >= 0 && engine.Relate(sorted[last].Text, sorted[i].Text) != Through3(between) && !fixedStrings.Contains(sorted[i].Text))
                {
                    inPlace[i] = false;
                    continue;
                }

                last = i;
                between = Relation.Equal;
            }
        }

        var found = new List<string>();
        for (int i = 0; i < count; i++)
        {
            if (!inPlace[i] && !fixedStrings.Contains(sorted[i].Text))
            {
                found.Add(sorted[i].Text);
            }
        }

        return found;
    }

    /// <summary>Strings whose place shows where those that begin with another one should lie.</summary>
    private List<string> SurroundingsOf(string before)
    {
        var strings = new List<string> { before, before + Z1 };
        if (Model.PrimariesOf(Model.Segment(before)!).FirstOrDefault() is { } first)
        {
            AddNeighbours(strings, first);
        }

        return strings;
    }

    /// <summary>Representatives of the atoms around those of some singles.</summary>
    private SortedSet<string> NeighboursOf(IEnumerable<string> singles)
    {
        var strings = new List<string>();
        foreach (string single in singles)
        {
            if (Model.PrimariesOf(new[] { Model.Units[single] }).FirstOrDefault() is { } first)
            {
                AddNeighbours(strings, first);
            }
        }

        return new SortedSet<string>(strings, CodePointText.Order);
    }

    private void AddNeighbours(List<string> strings, Atom atom)
    {
        foreach (int step in new[] { -1, 1 })
        {
            int at = atom.Position + step;
            while (at >= 0 && at < Model.Atoms.Count && (Model.Atoms[at].Text is not { } text || CodePointText.Length(text) > 1))
            {
                at += step;
            }

            if (at >= 0 && at < Model.Atoms.Count)
            {
                strings.Add(Model.Atoms[at].Text!);
            }
        }
    }

    /// <summary>Models contractions of one length, in the host's order.</summary>
    private void AddContractions(List<string> texts)
    {
        var units = new List<Unit>();
        foreach (var ranked in _probes.Sort(texts.ToArray()))
        {
            string text = ranked.Text;
            var probes = ProbesWithAnchors(text);
            _probes.Ask(probes);
            var unit = new Unit
            {
                Text = text,
                FirstLevel = LowestLevel(probes, out _),
                Parts = Model.Segment(text)!.ToArray(),
                Step = "5.7",
            };
            if (unit.FirstLevel == 1)
            {
                ModelLetters(unit);
            }
            else if (unit.FirstLevel != 0)
            {
                ModelMarkLike(unit);
            }

            units.Add(unit);
        }

        // Only now, so that the parts of each are what they would be without the others.
        foreach (var unit in units)
        {
            Model.Add(unit);
            Contractions.Add(unit);
        }

        ReadProbes();
        PlaceAmongMarks(units.Where(unit => unit.FirstLevel == 1));
        var order = _probes.Sort(Model.Units.Values.Where(unit => unit.FirstLevel == 1).Select(unit => unit.Text).ToArray());
        for (int i = 0; i < order.Length; i++)
        {
            _hostOrder[order[i].Text] = i;
        }

        foreach (var unit in units)
        {
            _hostOrder.TryAdd(unit.Text, -1);
        }
    }

    private void ModelLetters(Unit unit)
    {
        var primaries = ResolveContraction(unit);
        string key = KeyOf(primaries);
        if (!_members.TryGetValue(key, out var members))
        {
            _members.Add(key, members = new List<Unit>());
        }

        // Its place among the strings with the same primaries.
        int low = -1;
        int high = members.Count;
        var fromLow = Relation.Equal;
        bool isEqual = false;
        while (high - low > 1 && !isEqual)
        {
            int middle = (low + high) / 2;
            var probe = new Probe(members[middle].Text, unit.Text);
            _probes.Ask(new[] { probe });
            _toRead.Add((new List<Unit> { members[middle] }, new List<Unit> { unit }, probe));
            isEqual = probe.Answer.EqualThrough(3);
            if (probe.Answer.Sign > 0 && !isEqual)
            {
                high = middle;
            }
            else
            {
                low = middle;
                fromLow = probe.Answer;
            }
        }

        var candidates = new List<List<Unit>?> { Model.Separator.Length != 0 ? unit.Parts!.ToList() : null };
        if (Model.Separator.Length != 0)
        {
            // What a host that moves a pre-vowel makes of it.
            candidates.Add(Enumerable.Reverse(unit.Parts!).ToList());
        }

        AddStandards(candidates, primaries);
        _probes.RunTogether(new[] { ModelUnit(unit, primaries, candidates, low >= 0 ? members[low] : null, fromLow) });
        members.Insert(low + 1, unit);
        if (primaries is [{ Standard: null } atom])
        {
            atom.Standard = unit;
        }
    }

    /// <summary>Section 5.4 for a contraction, which may bring a primary that no single has.</summary>
    private List<Atom> ResolveContraction(Unit unit)
    {
        string c = unit.Text;
        var found = new List<Atom>();
        string text = "";
        for (int depth = 0; depth <= _options.Depth; depth++)
        {
            var atoms = Model.Atoms.FindAll(atom => atom.Text is not null);
            int low = -1;
            int high = atoms.Count;
            while (high - low > 1)
            {
                int middle = (low + high) / 2;
                var answer = _probes.Ask(Model.Join(text, atoms[middle].Text!), c);
                if (answer.EqualThrough(1))
                {
                    found.Add(atoms[middle]);
                    return found;
                }

                if (answer.GreaterBy(1))
                {
                    high = middle;
                }
                else
                {
                    low = middle;
                }
            }

            if (low >= 0 && _probes.Ask(c, Model.Join(text, atoms[low].Text!, _omega)).LessBy(1))
            {
                found.Add(atoms[low]);
                text = Model.Join(text, atoms[low].Text!);
                continue;
            }

            found.Add(HiddenAfter(low < 0 ? null : atoms[low], found, unit));
            return found;
        }

        _findings.Contradict("5.4: the contraction " + CodePointText.Hex(c) + " has more than " + _options.Depth + " primaries");
        return found;
    }

    /// <summary>
    /// The atom for a primary just after another one. Where expansions have put hidden atoms into
    /// the same gap, a contraction that is one primary can be compared with them, and may be one.
    /// </summary>
    private Atom HiddenAfter(Atom? before, List<Atom> found, Unit unit)
    {
        int at = before is null ? 0 : before.Position + 1;
        while (at < Model.Atoms.Count && Model.Atoms[at] is { Text: null } hidden)
        {
            if (IsSame(found, hidden.Before.ToList()) && CodePointText.Length(hidden.Defining) > 0)
            {
                // The same primaries in front, so the two hidden ones decide.
                var answer = _probes.Ask(unit.Text, hidden.Defining);
                if (answer.EqualThrough(1))
                {
                    return hidden;
                }

                if (answer.LessBy(1))
                {
                    break;
                }
            }
            else if (found.Count == 0 && hidden.Before.All(atom => atom.Text is not null))
            {
                var answer = _probes.Ask(Model.Join(Model.Join(hidden.Before.Select(atom => atom.Text!)), unit.Text), hidden.Defining);
                if (answer.EqualThrough(1))
                {
                    hidden.Text = unit.Text;
                    return hidden;
                }

                if (answer.LessBy(1))
                {
                    break;
                }
            }

            at++;
        }

        var atom = new Atom
        {
            Defining = unit.Text,
            Text = found.Count == 0 ? unit.Text : null,
            Before = found.ToArray(),
        };
        Model.Atoms.Insert(at, atom);
        Model.NumberAtoms();
        _findings.HiddenAtoms++;
        return atom;
    }

    /// <summary>A contraction without a primary: it is placed among the marks, or the weights of level 3.</summary>
    private void ModelMarkLike(Unit unit)
    {
        int level = unit.FirstLevel;
        var scale = level == 2 ? _scale : TertiaryOnly;
        var anchor = Model.Units[Z1];
        unit.Elements = new[]
        {
            new Element(null, level == 2 ? Model.Variables[2]!.Create(unit.Text) : -1, Model.Variables[3]!.Create(unit.Text)),
        };
        int low = -1;
        int high = scale.Count;
        while (high - low > 1)
        {
            int middle = (low + high) / 2;
            var probe = new Probe(Model.Join(Z1, scale[middle].Text), Model.Join(Z1, unit.Text));
            _probes.Ask(new[] { probe });
            _toRead.Add((new List<Unit> { anchor, scale[middle] }, new List<Unit> { anchor, unit }, probe));
            if (probe.Answer.EqualThrough(level))
            {
                break;
            }

            if (probe.Answer.Sign > 0)
            {
                high = middle;
            }
            else
            {
                low = middle;
            }
        }
    }

    /// <summary>Whether contractions reach over marks (ENGINE 4.3), decided by which setting agrees.</summary>
    private void FindDiscontiguous()
    {
        var probes = new List<Probe>();
        foreach (var unit in Contractions)
        {
            string y = CodePointText.Last(unit.Text);
            string before = unit.Text.Substring(0, unit.Text.Length - y.Length);
            byte highest = _unicode.ClassOf(char.ConvertToUtf32(y, 0));
            var used = new HashSet<byte>();
            foreach (var mark in _scale)
            {
                byte combiningClass = _unicode.ClassOf(char.ConvertToUtf32(mark.Text, 0));
                if (combiningClass != 0 && combiningClass < highest && used.Count < 3 && used.Add(combiningClass))
                {
                    string between = before + mark.Text + y;
                    probes.Add(new Probe(between, unit.Text + mark.Text));

                    // A host that normalizes sees the same string twice in that one; these tell.
                    probes.Add(new Probe(between, unit.Text));
                    if (Model.Separator.Length != 0)
                    {
                        probes.Add(new Probe(between, Model.Join(unit.Text, mark.Text)));
                        probes.Add(new Probe(between, Model.Join(before, mark.Text, y)));
                    }
                }
            }
        }

        if (probes.Count == 0)
        {
            return;
        }

        Probe[] asked = probes.ToArray();
        _probes.Ask(asked);
        int contiguous = Disagreements(asked);
        Model.Discontiguous = true;
        int discontiguous = Disagreements(asked);
        Model.Discontiguous = discontiguous < contiguous;
    }

    private int Disagreements(Probe[] probes)
    {
        var engine = Predict();
        return probes.Count(probe => engine.Relate(probe.First, probe.Second) != Through3(probe.Answer));
    }

    /// <summary>A relation as far as the weighted levels go.</summary>
    private static Relation Through3(Relation relation) => relation.EqualThrough(3) ? Relation.Equal : relation;
}
