// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace Collatrix.TableGenerator;

/// <summary>Section 5.6: the elements of each single, and where its weights of levels 2 and 3 lie.</summary>
internal sealed partial class ModelBuilder
{
    /// <summary>
    /// The first place for marks in a candidate, counted in the reading direction. Marks follow
    /// letters, so none goes before the first letter; read backward, that is the last place.
    /// </summary>
    private int FirstPlace => Model.Backwards ? 0 : 1;

    /// <summary>The marks with one secondary weight, one for each weight, in ascending order.</summary>
    private readonly List<Unit> _scale = new();

    /// <summary>The greatest mark D times, written ω2.</summary>
    private readonly List<Unit> _scaleEnd = new();

    /// <summary>
    /// Every probe that can tell about weights, with what its strings are made of. They are read
    /// again whenever the order of the weights is needed, because a later step may have moved a
    /// weight of a unit to another of its elements, and a fact is only as good as the model then.
    /// </summary>
    private readonly List<(IReadOnlyList<Unit> First, IReadOnlyList<Unit> Second, Probe Probe)> _toRead = new();

    /// <summary>
    /// For each single, the singles with the same primaries and the same weights of level 2, in the
    /// host's order and one for each weight of level 3.
    /// </summary>
    private readonly Dictionary<string, List<string>> _runs = new();

    /// <summary>For each atom, the first of each such run in its class.</summary>
    private readonly Dictionary<Atom, List<string>> _heads = new();

    private Element Common => Model.Units[Z1].Elements[0];

    private void ModelLowerWeights()
    {
        // The anchor comes first, because its weights are the common ones.
        var anchorClass = _classes.Find(each => each.Members.Exists(member => member.Text == Z1))!;
        Model.Add(new Unit
        {
            Text = Z1,
            FirstLevel = 1,
            Elements = new[] { new Element(anchorClass.Primaries[0], Model.Variables[2]!.Create(Z1), Model.Variables[3]!.Create(Z1)) },
            Step = SinglesStep,
        });
        foreach (var each in _classes)
        {
            if (each.Atom is { } atom)
            {
                atom.Standard = each == anchorClass ? Model.Units[Z1] : null;
            }
        }

        foreach (var each in _classes)
        {
            var heads = FindRuns(each.Members);
            if (each.Atom is { } atom)
            {
                _heads.Add(atom, heads);
            }
        }

        ModelMarks();
        var atoms = _classes.FindAll(each => each.Atom is not null);
        var expansions = _classes.FindAll(each => each.Atom is null);
        expansions.Sort((x, y) => x.Primaries.Count != y.Primaries.Count
            ? x.Primaries.Count.CompareTo(y.Primaries.Count)
            : CodePointText.Compare(x.Representative, y.Representative));

        // What a candidate is made of must have a model first: the atoms, with every variant they
        // have, then shorter expansions before longer ones, as one may be another one twice. In each
        // of these, singles without a decomposition come before those made of them.
        var groups = new List<List<PrimaryClass>> { atoms };
        foreach (var sameLength in System.Linq.Enumerable.GroupBy(expansions, each => each.Primaries.Count))
        {
            groups.Add(System.Linq.Enumerable.ToList(sameLength));
        }

        foreach (var classes in groups)
        {
            foreach (bool isDecomposable in new[] { false, true })
            {
                _probes.RunTogether(System.Linq.Enumerable.Select(classes, each => ModelClass(each, isDecomposable)));
            }
        }

        foreach (var each in _classes)
        {
            var units = new List<Unit>();
            foreach (var member in each.Members)
            {
                units.Add(Model.Units[member.Text]);
                if (units.Count > 1)
                {
                    Remember(new[] { units[^2] }, new[] { units[^1] }, member.FromPrevious);
                }
            }

            _members.TryAdd(KeyOf(each.Primaries), units);
        }

        ReadProbes();
        PlaceAmongMarks(System.Linq.Enumerable.Where(Model.Units.Values, unit => unit.FirstLevel == 1));
        CompareBackwardLetters();
    }

    /// <summary>
    /// Where letters are read backwards in runs, a pair of them can be compared with the same pair
    /// held apart, which shows how their weights at that level lie to each other.
    /// </summary>
    private void CompareBackwardLetters()
    {
        foreach (int level in new[] { 2, 3 })
        {
            if (Model.BackwardsChars[level] is not { } set || Model.Separator.Length == 0)
            {
                continue;
            }

            // The letters of the set in the order of their weights, found by inserting each.
            var ordered = new List<Unit>();
            foreach (int point in set)
            {
                if (!Model.Units.TryGetValue(CodePointText.Of(point), out var letter) || letter.Elements.Length != 1)
                {
                    continue;
                }

                int low = -1;
                int high = ordered.Count;
                while (high - low > 1)
                {
                    int middle = (low + high) / 2;
                    var pair = new List<Unit> { ordered[middle], letter };
                    var probe = new Probe(ordered[middle].Text + letter.Text, Model.Join(pair));
                    _probes.Ask(new[] { probe });
                    _toRead.Add((pair, Model.Spread(pair), probe));
                    if (probe.Answer.EqualThrough(level))
                    {
                        low = middle;
                        break;
                    }

                    // Read backwards, the pair's second letter comes first.
                    if (probe.Answer.Sign > 0)
                    {
                        low = middle;
                    }
                    else
                    {
                        high = middle;
                    }
                }

                ordered.Insert(low + 1, letter);
            }
        }

        ReadProbes();
    }

    /// <summary>Records the runs of a class and returns the first member of each.</summary>
    private List<string> FindRuns(List<Ranked> members)
    {
        var heads = new List<string>();
        var run = new List<string>();
        foreach (var member in members)
        {
            if (heads.Count == 0 || member.FromPrevious.Level is 1 or 2)
            {
                heads.Add(member.Text);
                run = new List<string>();
            }

            if (run.Count == 0 || member.FromPrevious.Level == 3)
            {
                run.Add(member.Text);
            }

            _runs.Add(member.Text, run);
        }

        return heads;
    }

    private void Remember(IReadOnlyList<Unit> first, IReadOnlyList<Unit> second, Relation relation) =>
        _toRead.Add((first, second, new Probe("", "") { Answer = relation }));

    private void ReadProbes()
    {
        Model.Variables[2]!.Forget();
        Model.Variables[3]!.Forget();
        foreach (var (first, second, probe) in _toRead)
        {
            Model.ReadFact(first, second, probe.Answer);
        }
    }

    /// <summary>The marks and the singles of first level 3, by their sorts of 5.3.</summary>
    private void ModelMarks()
    {
        var anchor = Model.Units[Z1];
        int order = -1 - FirstLevels.Count;
        foreach (int level in new[] { 3, 2 })
        {
            string[] strings = SinglesOf(level, AfterAnchor("\0")[..^1]);
            if (strings.Length == 0)
            {
                continue;
            }

            var sorted = _probes.Sort(strings);
            FindRuns(new List<Ranked>(System.Linq.Enumerable.Select(
                sorted, ranked => new Ranked(ranked.Text.Substring(strings[0].Length - CodePointText.Last(strings[0]).Length), ranked.FromPrevious))));
            var units = new List<Unit>();
            foreach (var ranked in sorted)
            {
                units.Add(new Unit { Text = ranked.Text.Substring(strings[0].Length - CodePointText.Last(strings[0]).Length), FirstLevel = level, Step = "5.6 (marks)" });
                _hostOrder.Add(units[^1].Text, order++);
            }

            if (level == 3)
            {
                foreach (var unit in units)
                {
                    unit.Elements = new[] { new Element(null, -1, Model.Variables[3]!.Create(unit.Text)) };
                    Model.Add(unit);
                    TertiaryOnly.Add(unit);
                }
            }
            else
            {
                ModelMarks(units, sorted);
                Marks.AddRange(units);
            }

            for (int i = 1; i < units.Count; i++)
            {
                Remember(new[] { anchor, units[i - 1] }, new[] { anchor, units[i] }, sorted[i].FromPrevious);
            }
        }
    }

    /// <summary>
    /// A mark may itself be worth several, as a ligature of two marks is. As in 5.4, the marks with
    /// a secondary weight of their own are found first, and the others made of them.
    /// </summary>
    private void ModelMarks(List<Unit> units, Ranked[] sorted)
    {
        var heads = new List<int>();
        for (int i = 0; i < units.Count; i++)
        {
            if (i == 0 || sorted[i].FromPrevious.Level == 2)
            {
                heads.Add(i);
            }
        }

        string greatest = units[heads[^1]].Text;
        string end = Model.Join(System.Linq.Enumerable.Repeat(greatest, _options.Depth));
        var compound = new List<int>();
        foreach (int head in heads)
        {
            var mark = units[head];
            if (_scale.Count != 0)
            {
                // Read in the direction of 5.5, the mark's string begins with that of the mark before.
                string before = _scale[^1].Text;
                string beyond = Model.Backwards ? Model.Join(Z1, end, before) : Model.Join(Z1, before, end);
                if (_probes.Ask(AfterAnchor(mark.Text), beyond).LessBy(2))
                {
                    compound.Add(head);
                    continue;
                }
            }

            mark.Elements = new[] { new Element(null, Model.Variables[2]!.Create(mark.Text), Model.Variables[3]!.Create(mark.Text)) };
            Model.Add(mark);
            _scale.Add(mark);
        }

        for (int i = 0; i < _options.Depth; i++)
        {
            _scaleEnd.Add(_scale[^1]);
        }

        var anchor = new List<Unit> { Model.Units[Z1] };
        _probes.RunTogether(System.Linq.Enumerable.Select(compound, head => ModelCompound(units[head], anchor)));
        for (int i = 1; i < units.Count; i++)
        {
            if (units[i].Elements.Length != 0)
            {
                continue;
            }

            // Equal at level 2 to the one before it.
            units[i].Elements = (Element[])units[i - 1].Elements.Clone();
            if (sorted[i].FromPrevious.Level == 3)
            {
                units[i].Elements[0] = units[i].Elements[0] with { Tertiary = Model.Variables[3]!.Create(units[i].Text) };
            }

            Model.Add(units[i]);
        }
    }

    private IEnumerable<Probe> ModelCompound(Unit mark, List<Unit> anchor)
    {
        var search = new MarkSearch(mark.Text, AfterAnchor(mark.Text), anchor);
        foreach (var probe in Append(search, FirstPlace))
        {
            yield return probe;
        }

        mark.Elements = search.Elements.GetRange(1, search.Elements.Count - 1).ToArray();
        if (!search.Last.EqualThrough(3))
        {
            mark.Elements[0] = mark.Elements[0] with { Tertiary = Model.Variables[3]!.Create(mark.Text) };
        }

        Model.Add(mark);
        if (search.Last.EqualThrough(2))
        {
            Remember(Model.Spread(new List<Unit> { anchor[0], mark }), Model.Spread(new List<Unit>(search.Pieces)), search.Last);
        }
    }

    /// <summary>Models the members of one class one after another, in the host's order.</summary>
    private IEnumerable<Probe> ModelClass(PrimaryClass each, bool isDecomposable)
    {
        Unit? previous = null;
        var fromPrevious = Relation.Equal;
        foreach (var member in each.Members)
        {
            // Between members that do not follow one another, the lowest level on the way counts.
            if (member.FromPrevious.Level != 0 && (fromPrevious.Level == 0 || member.FromPrevious.Level < fromPrevious.Level))
            {
                fromPrevious = member.FromPrevious;
            }

            if (!Model.Units.TryGetValue(member.Text, out var unit))
            {
                string decomposed = _unicode.Normalize(member.Text, true);
                bool isLeast = each.Atom is not null && member == each.Members[0];
                if (decomposed != member.Text != isDecomposable && !isLeast)
                {
                    // The least member of an atom's class comes first in any case, as the others'
                    // weights are found against it.
                    continue;
                }

                unit = new Unit { Text = member.Text, FirstLevel = 1, Step = SinglesStep };
                var candidates = new List<List<Unit>?>
                {
                    SegmentSingles(_unicode.Normalize(member.Text, false), member.Text),
                    SegmentSingles(decomposed, member.Text),
                };
                AddHalves(candidates, each.Primaries);
                AddStandards(candidates, each.Primaries);
                foreach (var probe in ModelUnit(unit, each.Primaries, candidates, previous, fromPrevious))
                {
                    yield return probe;
                }

                Model.Add(unit);
                if (each.Atom is { Standard: null } atom)
                {
                    atom.Standard = unit;
                }
            }

            previous = unit;
            fromPrevious = Relation.Equal;
        }
    }

    /// <summary>A decomposition as singles, when it is one and all its parts have a model.</summary>
    private List<Unit>? SegmentSingles(string decomposed, string original)
    {
        var units = new List<Unit>();
        foreach (int point in CodePointText.CodePoints(decomposed))
        {
            if (decomposed == original || !Model.Units.TryGetValue(CodePointText.Of(point), out var unit))
            {
                return null;
            }

            units.Add(unit);
        }

        return units;
    }

    /// <summary>For primaries that are the same ones twice, adds a string that has them once, twice.</summary>
    private void AddHalves(List<List<Unit>?> candidates, List<Atom> primaries)
    {
        int half = primaries.Count / 2;
        if (half > 1 && primaries.Count % 2 == 0 && IsSame(primaries.GetRange(0, half), primaries.GetRange(half, half)))
        {
            var each = _classes.Find(other => IsSame(other.Primaries, primaries.GetRange(0, half)));
            string? text = each?.Members.Find(member => Model.Units.ContainsKey(member.Text)).Text;
            if (text is not null)
            {
                candidates.Add(new List<Unit> { Model.Units[text], Model.Units[text] });
            }
        }
    }

    /// <summary>Adds the string of representatives and the string of each class's least member.</summary>
    private void AddStandards(List<List<Unit>?> candidates, List<Atom> primaries)
    {
        var representatives = new List<Unit>();
        var least = new List<Unit>();
        foreach (var atom in primaries)
        {
            if (atom.Text is null || atom.Standard is null)
            {
                return;
            }

            least.Add(atom.Standard);
            representatives.Add(Model.Units.GetValueOrDefault(atom.Text, atom.Standard));
        }

        candidates.Add(representatives);
        candidates.Add(least);
    }

    /// <summary>
    /// Gives a unit its elements: the first candidate it equals at levels 1 to 3 explains it
    /// entirely; otherwise the nearest one does in part.
    /// </summary>
    private IEnumerable<Probe> ModelUnit(
        Unit unit, List<Atom> primaries, List<List<Unit>?> candidates, Unit? previous, Relation fromPrevious)
    {
        List<Unit>? nearest = null;
        List<Unit>? below = null;
        int nearestLevel = 0;
        bool hasOwnSecondary = false;
        var asked = new HashSet<string> { unit.Text };
        foreach (var candidate in candidates)
        {
            string text;
            if (candidate is null || !asked.Add(text = Model.Join(candidate)) || !IsSame(Model.PrimariesOf(candidate), primaries))
            {
                continue;
            }

            var probe = new Probe(unit.Text, text);
            yield return probe;
            _toRead.Add((new List<Unit> { unit }, Model.Spread(candidate), probe));
            int level = probe.Answer.EqualThrough(3) ? 3 : probe.Answer.Level - 1;
            if (level > nearestLevel)
            {
                nearest = candidate;
                nearestLevel = level;
            }

            if (level == 1 && probe.Answer.Sign > 0)
            {
                // The later candidates are plainer, and nothing in them has to be taken away again.
                below = candidate;
            }

            if (level == 3)
            {
                break;
            }
        }

        if (nearestLevel < 3 && previous is not null)
        {
            int level = fromPrevious.EqualThrough(3) ? 3 : fromPrevious.Level - 1;
            if (level > nearestLevel)
            {
                nearest = new List<Unit> { previous };
                nearestLevel = level;
            }
        }

        if (nearestLevel == 1 && below is not null && _scale.Count != 0)
        {
            var search = new MarkSearch(unit.Text, unit.Text, below);
            foreach (var probe in FindExtra(search, below.Count > 1 && !Model.Backwards && Model.BackwardsChars[2] is null))
            {
                yield return probe;
            }

            unit.Elements = search.Elements.ToArray();
            nearestLevel = search.Last.EqualThrough(3) ? 3 : 2;
            hasOwnSecondary = true;
            unit.Pieces = search.HasOwnMark ? null : search.Pieces;
        }
        else if (nearest is not null)
        {
            unit.Elements = ElementsOf(nearest);
            unit.Pieces = nearest.Count == 1 ? nearest[0].Pieces : nearest;
            unit.OwnPiece = nearest.Count == 1 ? nearest[0].OwnPiece : -1;
            unit.SettledPieces = nearest.Count == 1 ? nearest[0].SettledPieces : -1;
        }
        else if (primaries.Count > 1)
        {
            // Nothing can be compared with it because of its hidden primary. The others are taken to
            // be as their atoms are, and what is its own to lie on the hidden one.
            var last = new Unit { Text = "", FirstLevel = 1 };
            last.Elements = new[]
            {
                new Element(primaries[^1], Model.Variables[2]!.Create(unit.Text), Model.Variables[3]!.Create(unit.Text)),
            };
            unit.Pieces = primaries.GetRange(0, primaries.Count - 1).ConvertAll(StandardOf);
            unit.Pieces.Add(last);
            unit.Elements = ElementsOf(unit.Pieces);
            unit.OwnPiece = primaries.Count - 1;
            unit.SettledPieces = 0;
            yield break;
        }
        else
        {
            unit.Elements = new[] { new Element(primaries[0], Common.Secondary, Common.Tertiary) };
        }

        if (nearestLevel == 2 && unit.Pieces is { Count: > 1 } pieces && Model.BackwardsChars[3] is null)
        {
            var search = new VariantSearch(unit.Text, unit, pieces.ConvertAll(VariantsOf), 0);
            foreach (var probe in FindVariants(search))
            {
                yield return probe;
            }

            unit.Elements = ElementsOf(search.Chosen);
            unit.Pieces = search.Chosen;
            unit.OwnPiece = unit.SettledPieces = search.Own;
            if (search.Own >= 0)
            {
                GiveOwnTertiary(unit, search.Own);
            }
        }
        else if (nearestLevel < 3)
        {
            // A string that lies below all it can be compared with at level 2 has a lesser weight
            // than one of them, and where does not show; the last place leaves the others as they are.
            int at = nearestLevel == 1 && below is null ? Array.FindLastIndex(unit.Elements, element => element.Primary is not null) : 0;
            unit.Elements[at] = unit.Elements[at] with
            {
                Secondary = nearestLevel < 2 && !hasOwnSecondary ? Model.Variables[2]!.Create(unit.Text) : unit.Elements[at].Secondary,
                Tertiary = Model.Variables[3]!.Create(unit.Text),
            };
        }
    }

    /// <summary>Gives the first element of one of a unit's pieces a tertiary weight of its own.</summary>
    private void GiveOwnTertiary(Unit unit, int piece)
    {
        int index = 0;
        for (int before = 0; before < piece; before++)
        {
            index += unit.Pieces![before].Elements.Length;
        }

        unit.Elements[index] = unit.Elements[index] with { Tertiary = Model.Variables[3]!.Create(unit.Text) };
    }

    /// <summary>
    /// Level 3 of a string that equals a list of pieces at level 2. Its list is settled from the
    /// front: each piece is exchanged for the variant of it, with the same weights of level 2, that
    /// comes nearest from below. A weight between two variants is one of the string's own.
    /// </summary>
    private IEnumerable<Probe> FindVariants(VariantSearch search)
    {
        var chosen = search.Chosen;
        for (int at = search.From; at < chosen.Count; at++)
        {
            var variants = search.Variants[at];
            int low = -1;
            int high = variants.Count;
            while (high - low > 1)
            {
                int middle = (low + high) / 2;
                chosen[at] = variants[middle];
                var probe = AskAbout(search, chosen);
                yield return probe;
                if (probe.Answer.EqualThrough(3))
                {
                    yield break;
                }

                if (probe.Answer.Sign < 0)
                {
                    high = middle;
                }
                else
                {
                    low = middle;
                }
            }

            chosen[at] = variants[Math.Max(low, 0)];
            search.OwnPlace = low + 1;
            if (low < 0 || at == chosen.Count - 1)
            {
                search.Own = at;
                yield break;
            }

            var highest = new List<Unit>(chosen);
            for (int after = at + 1; after < chosen.Count; after++)
            {
                highest[after] = search.Variants[after][^1];
            }

            var above = AskAbout(search, highest);
            yield return above;
            if (above.Answer.EqualThrough(3))
            {
                search.Chosen = highest;
                yield break;
            }

            if (above.Answer.Sign > 0)
            {
                search.Own = at;
                yield break;
            }
        }
    }

    private Probe AskAbout(VariantSearch search, List<Unit> candidate)
    {
        var probe = new Probe(search.Text, Model.Join(candidate));
        _toRead.Add((new List<Unit> { search.Self }, Model.Spread(new List<Unit>(candidate)), probe));
        return probe;
    }

    /// <summary>The variants of a piece that have a model, in order; the piece alone if none is known.</summary>
    private List<Unit> VariantsOf(Unit piece)
    {
        var variants = new List<Unit>();
        foreach (string text in _runs.GetValueOrDefault(piece.Text) ?? new List<string>())
        {
            if (Model.Units.TryGetValue(text, out var variant))
            {
                variants.Add(variant);
            }
        }

        return variants.Count != 0 ? variants : new List<Unit> { piece };
    }

    /// <summary>
    /// Finds what a string has at level 2 beyond a candidate. First, its letter may have a greater
    /// weight than the candidate's and not an extra one. That cannot be told when it lies below
    /// every mark, and then makes no difference; otherwise swapping it with the least mark shows it.
    /// </summary>
    private IEnumerable<Probe> FindExtra(MarkSearch search, bool isLetterByLetter)
    {
        if (!Model.Backwards)
        {
            var swapped = new Probe(Model.Join(_scale[0].Text, search.Text), Model.Join(search.Text, _scale[0].Text));
            yield return swapped;
            _toRead.Add((Model.Spread(new List<Unit> { _scale[0], search.Self }), Model.Spread(new List<Unit> { search.Self, _scale[0] }), swapped));
            if (swapped.Answer.LessBy(2))
            {
                search.FinishWithOwnFirst(Model.Variables[2]!.Create(search.Defining));
                yield break;
            }
        }

        foreach (var probe in isLetterByLetter ? AppendToEach(search) : Append(search, FirstPlace))
        {
            yield return probe;
        }
    }

    /// <summary>
    /// Finds the marks to put into a candidate to make it equal to a string at level 2 ("Extra
    /// secondary elements"). In the reading direction of 5.5, what is in front is settled first.
    /// </summary>
    /// <param name="search">The string and the candidate.</param>
    /// <param name="from">The first place, counted in the reading direction, where marks may go.</param>
    private IEnumerable<Probe> Append(MarkSearch search, int from)
    {
        var pieces = search.Pieces;
        bool isAfterMark = false;
        int LastPlace() => Model.Backwards ? pieces.Count - 1 : pieces.Count;
        for (int step = 0; step < _options.Depth; step++)
        {
            // The furthest place at which the greatest marks would put the candidate above.
            int place = from - 1;
            int above = LastPlace() + 1;
            while (above - place > 1)
            {
                int middle = (place + above) / 2;
                var probe = search.Ask(Insert(pieces, middle, _scaleEnd), this);
                yield return probe;
                if (probe.Answer.LessBy(2))
                {
                    place = middle;
                }
                else
                {
                    above = middle;
                }
            }

            if (place < from)
            {
                // Above the last mark found with anything after it: a weight between two marks
                // takes that mark's place. At the first step, one above every mark.
                if (isAfterMark)
                {
                    pieces.RemoveAt(IndexOf(pieces.Count - 1, from - 1));
                    search.Finish(IndexOf(pieces.Count, from - 1), OwnMark(search.Defining));
                }
                else
                {
                    search.Finish(IndexOf(pieces.Count, from), OwnMark(search.Defining));
                }

                yield break;
            }

            int low = -1;
            int high = _scale.Count;
            bool isEqual = false;
            while (high - low > 1 && !isEqual)
            {
                int middle = (low + high) / 2;
                var probe = search.Ask(Insert(pieces, place, new[] { _scale[middle] }), this);
                yield return probe;
                isEqual = probe.Answer.EqualThrough(2);
                search.Last = probe.Answer;
                if (probe.Answer.LessBy(2))
                {
                    high = middle;
                }
                else
                {
                    low = middle;
                }
            }

            if (low < 0)
            {
                // Below the least mark here; or, when something follows, above every mark after it.
                search.Finish(IndexOf(pieces.Count, Math.Min(place + 1, LastPlace())), OwnMark(search.Defining));
                yield break;
            }

            pieces.Insert(IndexOf(pieces.Count, place), _scale[low]);
            if (isEqual)
            {
                search.Finish();
                yield break;
            }

            from = place + 1;
            isAfterMark = true;
        }

        _findings.Contradict("5.6: " + CodePointText.Hex(search.Defining) + " has more than " + _options.Depth + " extra secondary weights");
        search.Finish();
    }

    /// <summary>
    /// The same for a candidate of several letters, each of which may have to be another member of
    /// its class: one that differs at level 2 is tried in its place before marks are.
    /// </summary>
    private IEnumerable<Probe> AppendToEach(MarkSearch search)
    {
        var pieces = search.Pieces;
        for (int place = 0; place < pieces.Count; place++)
        {
            int index = Model.Backwards ? pieces.Count - 1 - place : place;
            var heads = HeadsOf(pieces[index]);
            int low = -1;
            int high = heads.Count;
            while (high - low > 1)
            {
                int middle = (low + high) / 2;
                pieces[index] = heads[middle];
                var probe = search.Ask(new List<Unit>(pieces), this);
                yield return probe;
                search.Last = probe.Answer;
                if (probe.Answer.EqualThrough(2))
                {
                    search.Finish();
                    yield break;
                }

                if (probe.Answer.Sign < 0)
                {
                    high = middle;
                }
                else
                {
                    low = middle;
                }
            }

            pieces[index] = heads[Math.Max(low, 0)];
            if (place == pieces.Count - 1)
            {
                break;
            }

            // With a mark after it, the letter's extra weights are found before the next letter's.
            var marked = search.Ask(Insert(pieces, place + 1, new[] { _scale[0] }), this);
            yield return marked;
            if (!marked.Answer.LessBy(2))
            {
                foreach (var probe in Append(search, place + 1))
                {
                    yield return probe;
                }

                yield break;
            }
        }

        foreach (var probe in Append(search, pieces.Count))
        {
            yield return probe;
        }
    }

    /// <summary>The members of a letter's class that differ at level 2 and have a model.</summary>
    private List<Unit> HeadsOf(Unit letter)
    {
        var heads = new List<Unit>();
        if (letter.Elements.Length != 0 && letter.Elements[0].Primary is { } atom && _heads.TryGetValue(atom, out var texts))
        {
            foreach (string text in texts)
            {
                if (Model.Units.TryGetValue(text, out var unit))
                {
                    heads.Add(unit);
                }
            }
        }

        return heads.Count != 0 ? heads : new List<Unit> { letter };
    }

    /// <summary>The index in text order of a place counted in the reading direction.</summary>
    private int IndexOf(int count, int place) => Model.Backwards ? count - place : place;

    private List<Unit> Insert(List<Unit> pieces, int place, IEnumerable<Unit> marks)
    {
        var inserted = new List<Unit>(pieces);
        inserted.InsertRange(IndexOf(pieces.Count, place), marks);
        return inserted;
    }

    private Element OwnMark(string defining) => new(null, Model.Variables[2]!.Create(defining), Common.Tertiary);

    /// <summary>
    /// Places each secondary and tertiary weight that only one unit has among those of the marks and
    /// of the singles of first level 3, by swapping the two.
    /// </summary>
    private void PlaceAmongMarks(IEnumerable<Unit> units)
    {
        var alone = new List<Unit>();
        foreach (var unit in units)
        {
            if (unit.Elements.Length == 1)
            {
                alone.Add(unit);
            }
        }

        bool tertiaryIsBackward(Unit unit) => Model.BackwardsChars[3]?.Contains(unit.FirstCodePoint) ?? false;
        _probes.RunTogether(System.Linq.Enumerable.Select(
            alone.FindAll(unit => Model.Variables[2]!.DefiningOf(unit.Elements[0].Secondary) == unit.Text),
            unit => Place(unit, _scale, 2, Model.Backwards)));
        _probes.RunTogether(System.Linq.Enumerable.Select(
            alone.FindAll(unit => Model.Variables[3]!.DefiningOf(unit.Elements[0].Tertiary) == unit.Text),
            unit => Place(unit, TertiaryOnly, 3, tertiaryIsBackward(unit))));
        ReadProbes();
    }

    /// <summary>
    /// A search that starts at the least mark and doubles its stride, since nearly every letter's
    /// weight lies below all of them.
    /// </summary>
    private IEnumerable<Probe> Place(Unit unit, List<Unit> scale, int level, bool isBackward)
    {
        int low = -1;
        int high = scale.Count;
        for (int stride = 1; high - low > 1;)
        {
            int middle = stride > 0 && low + stride < high ? low + stride : (low + high) / 2;
            var mark = scale[middle];
            var probe = new Probe(Model.Join(mark.Text, unit.Text), Model.Join(unit.Text, mark.Text));
            yield return probe;
            _toRead.Add((Model.Spread(new List<Unit> { mark, unit }), Model.Spread(new List<Unit> { unit, mark }), probe));
            if (probe.Answer.Level != level)
            {
                yield break;
            }

            if (probe.Answer.Sign < 0 != isBackward)
            {
                low = middle;
                stride *= 2;
            }
            else
            {
                high = middle;
                stride = 0;
            }
        }
    }

    /// <summary>The unit that stands for an atom, or one made up for an atom that has none yet.</summary>
    private Unit StandardOf(Atom atom) => atom.Standard ?? new Unit
    {
        Text = atom.Text ?? "",
        FirstLevel = 1,
        Elements = new[] { new Element(atom, Common.Secondary, Common.Tertiary) },
    };

    private static Element[] ElementsOf(List<Unit> units)
    {
        var elements = new List<Element>();
        foreach (var unit in units)
        {
            elements.AddRange(unit.Elements);
        }

        return elements.ToArray();
    }

    private static bool IsSame(List<Atom> first, List<Atom> second) =>
        System.Linq.Enumerable.SequenceEqual(first, second);

    private static string KeyOf(List<Atom> primaries)
    {
        var key = new System.Text.StringBuilder();
        foreach (var atom in primaries)
        {
            key.Append(atom.Defining).Append('\uFFFF');
        }

        return key.ToString();
    }

    /// <summary>The state of one search for tertiary weights.</summary>
    private sealed class VariantSearch
    {
        /// <param name="text">The string whose weights are searched.</param>
        /// <param name="self">What has its elements when the probes are read as facts.</param>
        /// <param name="variants">For each piece, its variants in ascending order.</param>
        /// <param name="from">The first piece that is not settled already.</param>
        public VariantSearch(string text, Unit self, List<List<Unit>> variants, int from)
        {
            Text = text;
            Self = self;
            Variants = variants;
            From = from;
            Chosen = variants.ConvertAll(run => run[0]);
        }

        public string Text { get; }

        public Unit Self { get; }

        public List<List<Unit>> Variants { get; }

        public int From { get; }

        public List<Unit> Chosen { get; set; }

        /// <summary>The piece with a weight of the string's own, or -1 when its pieces explain it.</summary>
        public int Own { get; set; } = -1;

        /// <summary>Where that weight belongs among the variants of its piece.</summary>
        public int OwnPlace { get; set; }
    }

    /// <summary>The state of one search for extra secondary elements.</summary>
    private sealed class MarkSearch
    {
        private readonly List<Unit> _self;

        public MarkSearch(string defining, string text, List<Unit> candidate)
        {
            Defining = defining;
            Text = text;
            Pieces = new List<Unit>(candidate);
            Self = new Unit { Text = text, FirstLevel = 1 };
            _self = new List<Unit> { Self };
        }

        public string Defining { get; }

        public string Text { get; }

        public List<Unit> Pieces { get; }

        public List<Element> Elements { get; } = new();

        public Relation Last { get; set; }

        public bool HasOwnMark { get; private set; }

        /// <summary>Stands for the searched string in the facts until its elements are known.</summary>
        public Unit Self { get; }

        public Probe Ask(List<Unit> candidate, ModelBuilder builder)
        {
            var probe = new Probe(Text, builder.Model.Join(candidate));
            builder._toRead.Add((_self, builder.Model.Spread(candidate), probe));
            return probe;
        }

        /// <summary>The candidate's elements, the first with a secondary weight of the string's own.</summary>
        public void FinishWithOwnFirst(int secondary)
        {
            Finish();
            Elements[0] = Elements[0] with { Secondary = secondary };
            Self.Elements = Elements.ToArray();
            HasOwnMark = true;
            Last = new Relation(1, 2);
        }

        public void Finish(int index = -1, Element own = default)
        {
            for (int i = 0; i <= Pieces.Count; i++)
            {
                if (i == index)
                {
                    Elements.Add(own);
                    HasOwnMark = true;
                    Last = new Relation(1, 2);
                }

                if (i < Pieces.Count)
                {
                    Elements.AddRange(Pieces[i].Elements);
                }
            }

            Self.Elements = Elements.ToArray();
        }
    }
}
