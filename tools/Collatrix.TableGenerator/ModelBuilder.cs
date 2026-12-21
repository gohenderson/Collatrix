// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Collatrix.TableGenerator;

/// <summary>
/// Builds the model of one configuration from the host's answers (generator SPEC.md section 5).
/// This part has the steps over single code points, 5.1 to 5.5; the others are in the files
/// named after them.
/// </summary>
internal sealed partial class ModelBuilder
{
    private const string SinglesStep = "5.6 (singles)";

    private readonly Configuration _configuration;
    private readonly UnicodeFiles _unicode;
    private readonly Options _options;
    private readonly ProbeSession _probes;
    private readonly Findings _findings;

    /// <summary>The primary classes of 5.3 and, later, of the contractions, by their primaries.</summary>
    private readonly Dictionary<string, List<Unit>> _members = new();
    private readonly List<PrimaryClass> _classes = new();

    /// <summary>The place of each unit's text in the host's order, for section 6.1.</summary>
    private readonly Dictionary<string, int> _hostOrder = new();

    /// <summary>Whether something may contract with an anchor, which is then kept apart from marks.</summary>
    private bool _anchorContracts;

    /// <summary>The greatest primary class's representative D + 1 times, written ω.</summary>
    private string _omega = "";

    public ModelBuilder(Configuration configuration, UnicodeFiles unicode, Options options, ProbeSession probes, Findings findings)
    {
        _configuration = configuration;
        _unicode = unicode;
        _options = options;
        _probes = probes;
        _findings = findings;
        Repertoire = configuration.Repertoire ?? unicode.Assigned;
        Model = new Model { Anchor = configuration.FirstAnchor };
    }

    public Model Model { get; }

    public List<int> Repertoire { get; }

    /// <summary>The singles the table maps, with their first level (0 for completely ignorable).</summary>
    public SortedDictionary<int, int> FirstLevels { get; } = new();

    /// <summary>The marks and the singles of first level 3 in the host's order.</summary>
    public List<Unit> Marks { get; } = new();

    public List<Unit> TertiaryOnly { get; } = new();

    public IReadOnlyDictionary<string, int> HostOrder => _hostOrder;

    private string Z1 => _configuration.FirstAnchor;

    private string Z2 => _configuration.SecondAnchor;

    /// <summary>Steps 5.1 to 5.8 and 5.11's directive; 5.9 follows with the shifted settings.</summary>
    public void Build()
    {
        CheckDecompositions();
        FindIgnorables();
        SortSingles();
        FindAtoms();
        FindDirections();
        ModelLowerWeights();
        FindPrevowels();
        FindContractions();
        CheckAnchors();
    }

    /// <summary>The classes with more than one member, for the oracle.</summary>
    public IEnumerable<List<Unit>> SharedClasses()
    {
        foreach (var members in _members.Values)
        {
            if (members.Count > 1)
            {
                yield return members;
            }
        }
    }

    /// <summary>Section 5.1, and which singles need a mapping.</summary>
    private void CheckDecompositions()
    {
        var probes = new List<Probe>();
        foreach (int point in Repertoire)
        {
            string single = CodePointText.Of(point);
            string canonical = _unicode.Normalize(single, false);
            string full = _unicode.Normalize(single, true);
            if (canonical != single)
            {
                probes.Add(new Probe(single, canonical));
            }

            if (_configuration.EngineDecomposition == Decomposition.Full && full != single && full != canonical)
            {
                probes.Add(new Probe(single, full));
            }

            if (Normalize(single) == single)
            {
                FirstLevels.Add(point, 0);
            }
        }

        Probe[] asked = probes.ToArray();
        _probes.Ask(asked);
        if (_configuration.EngineDecomposition != Decomposition.None)
        {
            foreach (var probe in asked)
            {
                if (!probe.Answer.EqualThrough(3))
                {
                    _findings.Contradict("5.1: the host orders " + CodePointText.Hex(probe.First) + " apart from its decomposition "
                        + CodePointText.Hex(probe.Second) + " (" + probe.Answer + "); engine-decomposition none would allow that");
                }
            }
        }
    }

    /// <summary>A string as the engine will see it under the configuration's decomposition setting.</summary>
    private string Normalize(string text) =>
        _configuration.EngineDecomposition == Decomposition.None
            ? text
            : _unicode.Normalize(text, _configuration.EngineDecomposition == Decomposition.Full);

    /// <summary>Section 5.2.</summary>
    private void FindIgnorables()
    {
        int named = _configuration.Ignorable;
        if (named >= 0 && _unicode.ClassOf(named) != 0)
        {
            throw new ConfigurationFailure("3: the ignorable code point " + CodePointText.Hex(CodePointText.Of(named)) + " is not of combining class 0");
        }

        var points = new List<int>(FirstLevels.Keys);
        var separators = new SortedSet<int>();
        var probes = new Probe[points.Count * 4];
        for (int i = 0; i < points.Count; i++)
        {
            string c = CodePointText.Of(points[i]);
            probes[i * 4] = new Probe(Z1, Z1 + c);
            probes[(i * 4) + 1] = new Probe(Z1, c + Z1);
            probes[(i * 4) + 2] = new Probe(Z2, Z2 + c);
            probes[(i * 4) + 3] = new Probe(Z2, c + Z2);
        }

        _probes.Ask(probes);
        var contracting = new List<int>();
        for (int i = 0; i < points.Count; i++)
        {
            int firstLevel = LowestLevel(probes.AsSpan(i * 4, 4), out bool isSame);
            FirstLevels[points[i]] = firstLevel;
            if (!isSame)
            {
                contracting.Add(points[i]);
                string c = CodePointText.Of(points[i]);
                foreach (string pair in new[] { Z1 + c, c + Z1, Z2 + c, c + Z2 })
                {
                    _markedPairs.Add(pair);
                }
            }

            if (firstLevel == 0)
            {
                string ignorable = CodePointText.Of(points[i]);
                Model.Add(new Unit { Text = ignorable, FirstLevel = 0, Step = "5.2" });
                _findings.CompletelyIgnorable++;
                if (_unicode.ClassOf(points[i]) == 0)
                {
                    separators.Add(points[i]);
                }
            }
        }

        // Section 5.7: U+0000 only when it is the only one, since a host may end text at it.
        if (named >= 0 && !separators.Contains(named))
        {
            throw new ConfigurationFailure("3: the ignorable code point " + CodePointText.Hex(CodePointText.Of(named)) + " is not completely ignorable");
        }

        int separator = named >= 0 ? named : separators.FirstOrDefault(point => point != 0, separators.Count != 0 ? 0 : -1);
        Model.Separator = separator < 0 ? "" : CodePointText.Of(separator);
        if (Model.Separator.Length != 0)
        {
            // A mark that contracts with an anchor would pass for a letter. Kept apart from the
            // anchors, it shows the level it has by itself.
            foreach (int point in contracting)
            {
                var apart = ProbesWithAnchors(CodePointText.Of(point));
                _probes.Ask(apart);
                FirstLevels[point] = LowestLevel(apart, out _);
                _anchorContracts = true;
            }
        }

        if (FirstLevels.GetValueOrDefault(char.ConvertToUtf32(Z1, 0)) != 1 || FirstLevels.GetValueOrDefault(char.ConvertToUtf32(Z2, 0)) != 1)
        {
            throw new ConfigurationFailure("the anchors are not letters of the repertoire with primaries of their own");
        }
    }

    /// <summary>The first anchor with something after it.</summary>
    private string AfterAnchor(string text) => _anchorContracts ? Model.Join(Z1, text) : Z1 + text;

    /// <summary>The four probes of 5.2 with the separator between the anchor and the string.</summary>
    private Probe[] ProbesWithAnchors(string text) => new[]
    {
        new Probe(Z1, Model.Join(Z1, text)), new Probe(Z1, Model.Join(text, Z1)),
        new Probe(Z2, Model.Join(Z2, text)), new Probe(Z2, Model.Join(text, Z2)),
    };

    /// <summary>The lowest level at which any of the probes differs, 0 when none does by level 3.</summary>
    private static int LowestLevel(ReadOnlySpan<Probe> probes, out bool isSame)
    {
        int lowest = 0;
        isSame = true;
        for (int i = 0; i < probes.Length; i++)
        {
            int level = probes[i].Answer.EqualThrough(3) ? 0 : probes[i].Answer.Level;
            isSame &= i == 0 || level == (probes[0].Answer.EqualThrough(3) ? 0 : probes[0].Answer.Level);
            lowest = lowest == 0 || (level != 0 && level < lowest) ? level : lowest;
        }

        return lowest;
    }

    /// <summary>Section 5.3: the classes of the singles.</summary>
    private void SortSingles()
    {
        var sorted = _probes.Sort(SinglesOf(1, ""));
        PrimaryClass? current = null;
        foreach (var ranked in sorted)
        {
            if (current is null || ranked.FromPrevious.LessBy(1))
            {
                current = new PrimaryClass();
                _classes.Add(current);
            }

            current.Members.Add(ranked);
            if (current.Representative.Length == 0 || CodePointText.Compare(ranked.Text, current.Representative) < 0)
            {
                current.Representative = ranked.Text;
            }
        }

        _findings.PrimaryClasses = _classes.Count;
        _omega = string.Concat(System.Linq.Enumerable.Repeat(_classes[^1].Representative, _options.Depth + 1));
    }

    private string[] SinglesOf(int firstLevel, string before)
    {
        var strings = new List<string>();
        foreach (var entry in FirstLevels)
        {
            if (entry.Value == firstLevel)
            {
                strings.Add(before + CodePointText.Of(entry.Key));
            }
        }

        return strings.ToArray();
    }

    /// <summary>Section 5.4.</summary>
    private void FindAtoms()
    {
        // Pass 1. Whether a class is an atom depends on the atom before it, so a window of
        // classes is asked about as if each were one, and asked again from where that fails.
        int lastAtom = 0;
        int window = 64;
        MakeAtom(_classes[0]);
        for (int from = 1; from < _classes.Count;)
        {
            var probes = new Probe[Math.Min(window, _classes.Count - from)];
            for (int i = 0; i < probes.Length; i++)
            {
                string before = _classes[i == 0 ? lastAtom : from + i - 1].Representative;
                probes[i] = new Probe(_classes[from + i].Representative, Model.Join(before, _omega));
            }

            _probes.Ask(probes);
            window = Math.Min(window * 2, 1 << 14);
            foreach (var probe in probes)
            {
                var each = _classes[from++];
                if (probe.Answer.GreaterBy(1))
                {
                    MakeAtom(each);
                    lastAtom = from - 1;
                }
                else
                {
                    each.Primaries.Add(Model.Atoms[^1]);
                    window = 64;
                    break;
                }
            }
        }

        // Pass 2, with every atom known. Hidden ones are put in afterwards, in class order.
        var atoms = Model.Atoms.ToArray();
        Model.NumberAtoms();
        var expansions = _classes.FindAll(each => each.Atom is null);
        var after = new int[expansions.Count];
        _probes.RunTogether(System.Linq.Enumerable.Select(expansions, (each, i) => Resolve(each, atoms, after, i)));
        var inserted = new Dictionary<int, int>();
        for (int i = 0; i < expansions.Count; i++)
        {
            if (after[i] == int.MinValue)
            {
                continue;
            }

            var hidden = new Atom { Defining = expansions[i].Representative, Before = expansions[i].Primaries.ToArray() };
            expansions[i].Primaries.Add(hidden);
            int place = after[i] < 0 ? 0 : Model.Atoms.IndexOf(atoms[after[i]]) + 1;
            int already = inserted.GetValueOrDefault(after[i]);
            inserted[after[i]] = already + 1;
            Model.Atoms.Insert(place + already, hidden);
            _findings.HiddenAtoms++;
        }

        Model.NumberAtoms();
        _findings.Expansions = expansions.Count;
        foreach (var each in expansions)
        {
            foreach (string anchor in new[] { Z1, Z2 })
            {
                if (each.Members.Exists(member => member.Text == anchor))
                {
                    throw new ConfigurationFailure("3: the anchor " + CodePointText.Hex(anchor) + " has no primary of its own");
                }
            }
        }

        int order = 0;
        foreach (var each in _classes)
        {
            foreach (var member in each.Members)
            {
                _hostOrder.Add(member.Text, order++);
            }
        }
    }

    private void MakeAtom(PrimaryClass each)
    {
        each.Atom = new Atom { Defining = each.Representative, Text = each.Representative };
        each.Primaries.Add(each.Atom);
        Model.Atoms.Add(each.Atom);
    }

    /// <summary>Pass 2 of 5.4 for one expansion.</summary>
    /// <param name="each">The class, whose primaries are added to.</param>
    /// <param name="atoms">The atoms of pass 1.</param>
    /// <param name="after">Receives the index of the atom a hidden one follows, -1 for the front,
    /// or the least integer when there is no hidden atom.</param>
    /// <param name="index">The place in <paramref name="after"/>.</param>
    private IEnumerable<Probe> Resolve(PrimaryClass each, Atom[] atoms, int[] after, int index)
    {
        after[index] = int.MinValue;
        string c = each.Representative;
        string found = each.Primaries[0].Text!;
        var first = new Probe(found, c);
        yield return first;
        if (first.Answer.EqualThrough(1))
        {
            yield break;
        }

        for (int depth = 0; depth < _options.Depth; depth++)
        {
            int low = -1;
            int high = atoms.Length;
            bool isEqual = false;
            while (high - low > 1 && !isEqual)
            {
                int middle = (low + high) / 2;
                var probe = new Probe(Model.Join(found, atoms[middle].Text!), c);
                yield return probe;
                isEqual = probe.Answer.EqualThrough(1);
                if (probe.Answer.GreaterBy(1))
                {
                    high = middle;
                }
                else
                {
                    low = middle;
                }
            }

            if (isEqual)
            {
                each.Primaries.Add(atoms[low]);
                yield break;
            }

            if (low >= 0)
            {
                var within = new Probe(c, Model.Join(found, atoms[low].Text!, _omega));
                yield return within;
                if (within.Answer.LessBy(1))
                {
                    each.Primaries.Add(atoms[low]);
                    found = Model.Join(found, atoms[low].Text!);
                    continue;
                }
            }

            after[index] = low;
            yield break;
        }

        _findings.Contradict("5.4: the expansion " + CodePointText.Hex(c) + " has more than " + _options.Depth + " primaries");
    }

    /// <summary>Section 5.5.</summary>
    private void FindDirections()
    {
        var atoms = Model.Atoms.FindAll(atom => atom.Text is not null);
        if (atoms.Count > 1
            && !_probes.Ask(Model.Join(atoms[0].Text!, atoms[1].Text!), Model.Join(atoms[1].Text!, atoms[0].Text!)).LessBy(1))
        {
            _findings.Contradict("5.5: the host does not read level 1 forward");
        }

        for (int level = 2; level <= 3; level++)
        {
            var asked = new List<(PrimaryClass? Class, Probe Probe)>();
            foreach (var each in _classes)
            {
                for (int i = 1; i < each.Members.Count; i++)
                {
                    if (each.Members[i].FromPrevious.Level == level)
                    {
                        string c = each.Members[i - 1].Text;
                        string other = each.Members[i].Text;
                        asked.Add((each, new Probe(c + other, other + c)));
                        break;
                    }
                }
            }

            // The anchor with and without a mark is a pair of its own kind: it tells the direction
            // of a host whose letters all have the same secondary.
            string[] attached = SinglesOf(level, "");
            if (attached.Length != 0)
            {
                asked.Add((null, new Probe(Z1 + Z1 + attached[0], Z1 + attached[0] + Z1)));
            }

            _probes.Ask(asked.ConvertAll(each => each.Probe).ToArray());
            var backward = asked.FindAll(each => each.Probe.Answer.Level == level && each.Probe.Answer.Sign > 0);
            if (backward.Count == 0)
            {
                continue;
            }

            if (level == 2 && asked.TrueForAll(each => each.Probe.Answer.Level != level || each.Probe.Answer.Sign > 0))
            {
                Model.Backwards = true;
                continue;
            }

            var set = new SortedSet<int>();
            foreach (var (each, _) in backward)
            {
                foreach (var member in each?.Members ?? new List<Ranked>())
                {
                    set.Add(char.ConvertToUtf32(member.Text, 0));
                }
            }

            Model.BackwardsChars[level] = set.Count == 0 ? null : set;
        }
    }

    /// <summary>
    /// Finds the atoms that the host orders above the code points outside the repertoire. They get
    /// primaries above the unmapped base; DUCET has one, for U+FFFD.
    /// </summary>
    public void FindAbove(string greatestOutside)
    {
        int low = -1;
        int high = Model.Atoms.Count;
        while (high - low > 1)
        {
            int middle = (low + high) / 2;
            int at = middle;
            while (at > low && Model.Atoms[at].Text is null)
            {
                at--;
            }

            if (at == low)
            {
                low = middle;
            }
            else if (_probes.Ask(Model.Atoms[at].Text!, greatestOutside).LessBy(1))
            {
                low = middle;
            }
            else
            {
                high = at;
            }
        }

        Model.AtomsAbove = Model.Atoms.Count - high;
        if (Model.AtomsAbove != 0)
        {
            _findings.Notes.Add("5.11: the host orders " + Model.AtomsAbove + " primaries of the repertoire above the code points outside it, from "
                + CodePointText.Hex(Model.Atoms[high].Defining) + " on");
        }
    }

    private void CheckAnchors()
    {
        foreach (string anchor in new[] { Z1, Z2 })
        {
            foreach (var unit in Model.Units.Values)
            {
                if (unit.Text.Length > anchor.Length && unit.Text.Contains(anchor, StringComparison.Ordinal))
                {
                    _findings.Contradict("3: the anchor " + CodePointText.Hex(anchor) + " takes part in the contraction " + CodePointText.Hex(unit.Text));
                    break;
                }
            }
        }
    }

    /// <summary>A class of singles that are equal at level 1 (section 5.3).</summary>
    private sealed class PrimaryClass
    {
        public List<Ranked> Members { get; } = new();

        public string Representative = "";

        /// <summary>The atom, when the class has a primary of its own.</summary>
        public Atom? Atom;

        public List<Atom> Primaries { get; } = new();
    }
}
