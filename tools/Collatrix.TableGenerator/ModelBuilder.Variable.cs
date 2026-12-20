// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;

namespace Collatrix.TableGenerator;

/// <summary>Section 5.9: which primaries move to level 4 under the host's shifted settings.</summary>
internal sealed partial class ModelBuilder
{
    /// <param name="shifted">Probes of the adapter opened with <c>host-settings-shifted</c>.</param>
    public void FindVariable(ProbeSession shifted)
    {
        var atoms = Model.Atoms.FindAll(atom => atom.Text is not null);
        var probes = new Probe[atoms.Count * 2];
        for (int i = 0; i < atoms.Count; i++)
        {
            string c = atoms[i].Text!;
            bool isSingle = CodePointText.Length(c) == 1;
            probes[i * 2] = new Probe(Z1, isSingle ? Z1 + c : Model.Join(Z1, c));
            probes[(i * 2) + 1] = new Probe(Z1, isSingle ? c + Z1 : Model.Join(c, Z1));
        }

        shifted.Ask(probes);
        for (int i = 0; i < atoms.Count; i++)
        {
            atoms[i].IsVariable = probes[i * 2].Answer.Level == 4 && probes[(i * 2) + 1].Answer.Level == 4;
        }

        // A hidden atom is the last primary of its expansion. If it is variable, the expansion's
        // primaries are those of what comes before it.
        foreach (var atom in Model.Atoms)
        {
            if (atom.Text is null && atom.Before.All(before => before.Text is not null))
            {
                atom.IsVariable = shifted.Ask(Model.Join(atom.Before.Select(before => before.Text!)), atom.Defining).EqualThrough(1);
            }
        }

        FindHiddenTertiaries(shifted);
        _findings.VariableCodePoints = Model.Units.Values.Count(unit =>
            CodePointText.Length(unit.Text) == 1 && unit.Elements.Any(element => element.Primary is { IsVariable: true }));
    }

    /// <summary>
    /// In a unit like ⑴ the tertiary weight of its own that 5.6 found may lie on a variable
    /// element, and then nothing was learnt about those after it. Under the shifted settings the
    /// variable elements leave level 3, and the rest can be settled against the visible pieces.
    /// Units of which one piece stays visible come first: they serve as variants of it for the rest.
    /// </summary>
    private void FindHiddenTertiaries(ProbeSession shifted)
    {
        var variants = new Dictionary<string, List<Unit>>();
        List<Unit> VisibleVariantsOf(Unit piece)
        {
            var known = VariantsOf(piece);
            if (!variants.TryGetValue(known[0].Text, out var extended))
            {
                variants.Add(known[0].Text, extended = known);
            }

            return extended;
        }

        var searches = new List<(Unit Unit, List<int> Visible, VariantSearch Search)>();
        foreach (var unit in Model.Units.Values.Where(unit => unit.OwnPiece >= 0 && IsVariable(unit)))
        {
            var visible = VisiblePieces(unit);
            if (visible.Count == 1 && visible[0] >= unit.SettledPieces)
            {
                var known = VisibleVariantsOf(unit.Pieces![visible[0]]);
                var search = new VariantSearch(unit.Text, new Unit { Text = unit.Text, FirstLevel = 1 }, new List<List<Unit>> { known }, 0);
                shifted.RunTogether(new[] { FindVariants(search) });
                Settle(unit, visible, search);
                if (search.Own >= 0)
                {
                    known.Insert(search.OwnPlace, search.Self);
                }
            }
        }

        // Others may have the weights that have just got a variant to show them, as ﬀ has that of ⒡.
        bool HasNewVariant(Unit piece) => _runs.TryGetValue(piece.Text, out var run) && variants.ContainsKey(run[0]);
        foreach (var unit in Model.Units.Values.Where(unit => unit.OwnPiece >= 0 && (IsVariable(unit) || unit.Pieces!.Exists(HasNewVariant))))
        {
            var visible = VisiblePieces(unit);
            int from = visible.FindIndex(index => index >= unit.SettledPieces);
            if (visible.Count > 1 && from >= 0)
            {
                // What is in front of the weight found by 5.6 stays as it is.
                var known = visible.ConvertAll(index =>
                    index < unit.SettledPieces ? new List<Unit> { unit.Pieces![index] } : VisibleVariantsOf(unit.Pieces![index]));
                searches.Add((unit, visible, new VariantSearch(unit.Text, new Unit { Text = unit.Text, FirstLevel = 1 }, known, from)));
            }
        }

        shifted.RunTogether(searches.Select(each => FindVariants(each.Search)));
        foreach (var (unit, visible, search) in searches)
        {
            Settle(unit, visible, search);
        }
    }

    /// <summary>
    /// Reads every fact there is from the finished model, the sorted corpora among them: those
    /// settle weights that no search has compared.
    /// </summary>
    public void ReadAllFacts(Ranked[] sorted, Ranked[]? sortedShifted)
    {
        ReadProbes();
        ReadFacts(sorted, false);
        if (sortedShifted is not null)
        {
            ReadFacts(sortedShifted, true);
        }
    }

    private void ReadFacts(Ranked[] sorted, bool isShifted)
    {
        IReadOnlyList<Unit>? previous = null;
        foreach (var ranked in sorted)
        {
            var units = Model.Segment(Normalize(ranked.Text));
            if (isShifted && units is not null)
            {
                units = VisibleOf(units);
            }

            if (units is not null && previous is not null)
            {
                Model.ReadFact(previous, units, ranked.FromPrevious);
            }

            previous = units;
        }
    }

    /// <summary>A list of units with only the elements that the shifted rule leaves at levels 1 to 3.</summary>
    private static List<Unit> VisibleOf(List<Unit> units)
    {
        var visible = new List<Unit>();
        bool afterVariable = false;
        foreach (var unit in units)
        {
            var elements = new List<Element>();
            foreach (var element in unit.Elements)
            {
                afterVariable = element.Primary?.IsVariable ?? afterVariable;
                if (!afterVariable)
                {
                    elements.Add(element);
                }
            }

            visible.Add(new Unit { Text = unit.Text, FirstLevel = unit.FirstLevel, Elements = elements.ToArray() });
        }

        return visible;
    }

    /// <summary>The pieces of a unit that keep weights at levels 1 to 3 under the shifted rule.</summary>
    private static List<int> VisiblePieces(Unit unit)
    {
        var visible = new List<int>();
        bool afterVariable = false;
        for (int i = 0; i < unit.Pieces!.Count; i++)
        {
            bool hasPrimary = unit.Pieces[i].Elements.Any(element => element.Primary is not null);
            afterVariable = hasPrimary ? IsVariable(unit.Pieces[i]) : afterVariable;
            if (!afterVariable)
            {
                visible.Add(i);
            }
        }

        return visible;
    }

    /// <summary>Takes over the tertiary weights that a search found for a unit's visible pieces.</summary>
    private void Settle(Unit unit, List<int> visible, VariantSearch search)
    {
        unit.Elements = (Element[])unit.Elements.Clone();
        var seen = new List<Element>();
        int displaced = -1;
        for (int i = 0; i < visible.Count; i++)
        {
            int start = unit.Pieces!.Take(visible[i]).Sum(piece => piece.Elements.Length);
            for (int at = 0; at < unit.Pieces![visible[i]].Elements.Length; at++)
            {
                var element = unit.Elements[start + at];
                int found = search.Own == i && at == 0 && visible[i] != unit.OwnPiece
                    ? Model.Variables[3]!.Create(unit.Text)
                    : search.Own == i && at == 0 ? element.Tertiary
                    : search.Chosen[i].Elements[at].Tertiary;
                if (i >= search.From && found != element.Tertiary)
                {
                    if (visible[i] == unit.OwnPiece && at == 0)
                    {
                        displaced = element.Tertiary;
                    }

                    unit.Elements[start + at] = element with { Tertiary = found };
                }

                seen.Add(unit.Elements[start + at]);
            }
        }

        search.Self.Elements = seen.ToArray();
        int hidden = Enumerable.Range(0, unit.Pieces!.Count).FirstOrDefault(index => index > unit.OwnPiece && !visible.Contains(index), -1);
        if (displaced >= 0 && hidden >= 0)
        {
            // The piece has a variant's weight after all, so the one that makes the unit greater is
            // on an element that the shifted rule hides.
            int start = unit.Pieces.Take(hidden).Sum(piece => piece.Elements.Length);
            unit.Elements[start] = unit.Elements[start] with { Tertiary = displaced };
            unit.OwnPiece = hidden;
        }
    }

    private static bool IsVariable(Unit unit) => unit.Elements.Any(element => element.Primary is { IsVariable: true });
}
