// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace Collatrix.TableGenerator;

/// <summary>Section 5.8: code points the host orders as if they came after the next one.</summary>
internal sealed partial class ModelBuilder
{
    private const int PrevowelBatch = 1 << 18;

    /// <summary>The engine with the model so far, for what the model predicts.</summary>
    private EngineOrder Predict()
    {
        var weights = ModelWeights.Assign(Model, _hostOrder, _unicode.Blocks, Repertoire, _options.ImplicitPart, 0, null, new List<string>(), new List<string>());
        return new EngineOrder(ModelTable.Create(Model, weights, ""), _configuration.EngineDecomposition, false, "3");
    }

    private void FindPrevowels()
    {
        // This runs before 5.7, so that the pairs the directive explains are not found again as
        // contractions.
        var engine = Predict();
        var candidates = new SortedSet<string>(CodePointText.Order);
        var probes = new List<Probe>();

        void Examine()
        {
            Probe[] asked = probes.ToArray();
            probes.Clear();
            _probes.Ask(asked);
            foreach (var probe in asked)
            {
                // Swapping back gives the same answer, so one probe tells about both orders.
                if (probe.Answer.EqualThrough(3) && !engine.Relate(probe.First, probe.Second).EqualThrough(3))
                {
                    foreach (string pair in new[] { probe.First, probe.Second })
                    {
                        string follower = CodePointText.Last(pair);
                        if (BeginsWith(pair, follower))
                        {
                            candidates.Add(pair.Substring(0, pair.Length - follower.Length));
                        }
                    }
                }
            }
        }

        foreach (var block in _unicode.Blocks)
        {
            var singles = SinglesIn(block, 1);
            foreach (string c in singles)
            {
                if (c != Z1)
                {
                    probes.Add(new Probe(c + Z1, Z1 + c));
                }
            }

            if (IsPaired(block))
            {
                var atoms = singles.FindAll(single => Model.Units[single] is { } unit && AtomOf(unit)?.Text == single);
                var isAtom = new HashSet<string>(atoms);
                foreach (string c in singles)
                {
                    foreach (string y in atoms)
                    {
                        if (AtomOf(Model.Units[c])?.Text != y && !(isAtom.Contains(c) && CodePointText.Compare(y, c) < 0))
                        {
                            probes.Add(new Probe(c + y, y + c));
                        }
                    }

                    if (probes.Count >= PrevowelBatch)
                    {
                        Examine();
                    }
                }
            }
        }

        Examine();
        if (candidates.Count != 0)
        {
            SetPrevowels(candidates, engine);
        }
    }

    private void SetPrevowels(SortedSet<string> candidates, EngineOrder engine)
    {
        var followers = new List<SortedSet<int>>();
        foreach (string c in candidates)
        {
            var atoms = Model.Atoms.FindAll(atom => atom.Text is not null && atom.Text != c);
            var found = new List<string>();
            foreach (string y in Following(c, atoms.ConvertAll(atom => atom.Text!), engine))
            {
                foreach (var member in _members[KeyOf(new List<Atom> { AtomOf(Model.Units[y])! })])
                {
                    found.Add(member.Text);
                }
            }

            // F holds code points and not classes, so the other members are asked about as well.
            var set = new SortedSet<int>();
            foreach (string y in Following(c, found, engine))
            {
                set.Add(char.ConvertToUtf32(y, 0));
            }

            followers.Add(set);
        }

        if (followers.Exists(set => !set.SetEquals(followers[0])))
        {
            int at = 0;
            foreach (string c in candidates)
            {
                foreach (int y in followers[at++])
                {
                    _prevowelPairs.Add(c + CodePointText.Of(y));
                }
            }

            _findings.PrevowelPairs = _prevowelPairs.Count;
            _findings.Notes.Add("5.8: " + candidates.Count + " code points are ordered after the next one, but not all before the same "
                + "followers, so their " + _prevowelPairs.Count + " pairs are mapped as contractions and not by a directive: " + List(candidates));
            return;
        }

        Model.Prevowels = new SortedSet<int>();
        foreach (string c in candidates)
        {
            Model.Prevowels.Add(char.ConvertToUtf32(c, 0));
        }

        Model.PrevowelFollowers = followers[0];
        bool isEveryOther = true;
        foreach (var entry in FirstLevels)
        {
            isEveryOther &= entry.Value != 1 || Model.Prevowels.Contains(entry.Key) || followers[0].Contains(entry.Key);
        }

        // Without F, a pre-vowel also goes after a mark that follows it.
        string prevowel = candidates.Min!;
        if (isEveryOther && (Marks.Count == 0 || _probes.Ask(prevowel + Marks[0].Text, Marks[0].Text + prevowel).EqualThrough(3)))
        {
            Model.PrevowelFollowers = null;
        }
    }

    /// <summary>The strings y that the host puts before c when they follow it.</summary>
    private List<string> Following(string c, List<string> strings, EngineOrder engine)
    {
        Probe[] probes = strings.ConvertAll(y => new Probe(c + y, y + c)).ToArray();
        _probes.Ask(probes);
        var following = new List<string>();
        for (int i = 0; i < probes.Length; i++)
        {
            if (probes[i].Answer.EqualThrough(3)
                && !engine.Relate(probes[i].First, probes[i].Second).EqualThrough(3)
                && BeginsWith(probes[i].First, strings[i]))
            {
                following.Add(strings[i]);
            }
        }

        return following;
    }

    /// <summary>Whether the host orders a string as one whose first primaries are those of another.</summary>
    private bool BeginsWith(string text, string start) =>
        _probes.Ask(start, text).LessBy(1) && _probes.Ask(text, Model.Join(start, _omega)).LessBy(1);

    /// <summary>The singles of a block with a first level from 1 to a highest one.</summary>
    private List<string> SinglesIn(Block block, int highestLevel)
    {
        var singles = new List<string>();
        if (_ordered.Length == 0)
        {
            _ordered = new int[FirstLevels.Count];
            FirstLevels.Keys.CopyTo(_ordered, 0);
        }

        int at = Array.BinarySearch(_ordered, block.First);
        for (int i = at < 0 ? ~at : at; i < _ordered.Length && _ordered[i] <= block.Last; i++)
        {
            int level = FirstLevels[_ordered[i]];
            if (level >= 1 && level <= highestLevel)
            {
                singles.Add(CodePointText.Of(_ordered[i]));
            }
        }

        return singles;
    }

    /// <summary>Whether a block is small enough for its pairs to be probed (the limit P of 5.7).</summary>
    private bool IsPaired(Block block)
    {
        int first = Repertoire.BinarySearch(block.First);
        int last = Repertoire.BinarySearch(block.Last);
        return (last < 0 ? ~last : last + 1) - (first < 0 ? ~first : first) <= _options.PairBlock;
    }

    private int[] _ordered = Array.Empty<int>();

    private static Atom? AtomOf(Unit unit)
    {
        var primaries = Model.PrimariesOf(new[] { unit });
        return primaries.Count == 1 && primaries[0].Text is not null ? primaries[0] : null;
    }

    private static string List(IEnumerable<string> strings) =>
        string.Join(", ", System.Linq.Enumerable.Select(strings, CodePointText.Hex));
}
