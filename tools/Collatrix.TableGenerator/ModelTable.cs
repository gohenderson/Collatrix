// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Collatrix.TableGenerator;

/// <summary>Writes a model as table text and loads it (generator SPEC.md sections 5.10 and 7).</summary>
internal static class ModelTable
{
    public static CollationTable Create(Model model, ModelWeights weights, string source)
    {
        var text = new StringBuilder("@format collatrix 0\n");
        if (source.Length != 0)
        {
            text.Append("@source ").Append(source).Append('\n');
        }

        text.Append("@levels 3\n@unmapped uca ").Append(Hex(weights.UnmappedBase)).Append('\n');
        if (model.Discontiguous)
        {
            text.Append("@contractions discontiguous\n");
        }

        if (model.Backwards)
        {
            text.Append("@backwards 2\n");
        }

        for (int level = 2; level <= 3; level++)
        {
            if (model.BackwardsChars[level] is { } set)
            {
                text.Append("@backwards-chars ").Append(level).Append(' ').Append(Join(set)).Append('\n');
            }
        }

        if (model.Prevowels is { } prevowels)
        {
            text.Append("@reorder-prevowels ").Append(Join(prevowels));
            text.Append(model.PrevowelFollowers is { } followers ? " ; " + Join(followers) : "").Append('\n');
        }

        foreach (var (first, last, primary) in weights.Parts
            .SelectMany(part => part.Intervals().Select(each => (each.First, each.Last, part.Base))).OrderBy(each => each.First))
        {
            text.Append("@implicitweights ").Append(Hex((uint)first)).Append("..").Append(Hex((uint)last)).Append("; ").Append(Hex(primary)).Append('\n');
        }

        uint top = 0;
        foreach (var unit in model.Units.Values)
        {
            if (weights.IsImplicit(unit))
            {
                continue;
            }

            int skip = 0;
            if (unit.IsPrefixContext)
            {
                string last = CodePointText.Last(unit.Text);
                string before = unit.Text.Substring(0, unit.Text.Length - last.Length);
                text.Append(CodePointText.Hex(before)).Append(" | ").Append(CodePointText.Hex(last));
                skip = PrefixElements(model, unit);
            }
            else
            {
                text.Append(CodePointText.Hex(unit.Text));
            }

            text.Append(" ; ");
            for (int i = skip; i < unit.Elements.Length; i++)
            {
                var element = unit.Elements[i];
                uint primary = element.Primary is { } atom ? weights.Primary(atom) : 0;
                bool isVariable = element.Primary is { IsVariable: true };
                top = isVariable ? Math.Max(top, primary) : top;
                text.Append(isVariable ? "[*" : "[.").Append(Hex(primary))
                    .Append('.').Append(Hex(element.Secondary < 0 ? 0 : weights.Lower(2, element.Secondary)))
                    .Append('.').Append(Hex(element.Tertiary < 0 ? 0 : weights.Lower(3, element.Tertiary))).Append(']');
                if (element.Primary is { } implicitAtom && weights.Trail(implicitAtom) is not 0 and uint trail)
                {
                    text.Append("[.").Append(Hex(trail)).Append(".0.0]");
                }
            }

            text.Append(unit.Elements.Length == 0 ? "[.0.0.0]\n" : "\n");
        }

        if (top != 0)
        {
            text.Append("@variable-top ").Append(Hex(top)).Append('\n');
        }

        return CollationTable.Load(Encoding.UTF8.GetBytes(text.Append("@end\n").ToString()));
    }

    /// <summary>
    /// The number of elements the units before a contraction's last code point have, when the
    /// contraction begins with just those and so can be a prefix context; otherwise 0.
    /// </summary>
    public static int PrefixElements(Model model, Unit contraction)
    {
        string last = CodePointText.Last(contraction.Text);
        var before = model.Segment(contraction.Text.Substring(0, contraction.Text.Length - last.Length));
        int count = 0;
        foreach (var unit in before ?? new List<Unit>())
        {
            foreach (var element in unit.Elements)
            {
                if (count >= contraction.Elements.Length || contraction.Elements[count++] != element)
                {
                    return 0;
                }
            }
        }

        return count < contraction.Elements.Length ? count : 0;
    }

    private static string Hex(uint value) => value.ToString("X", CultureInfo.InvariantCulture);

    /// <summary>A set of code points as ranges.</summary>
    private static string Join(SortedSet<int> set)
    {
        var text = new StringBuilder();
        int first = -1;
        int last = -2;

        void Write()
        {
            if (first >= 0)
            {
                text.Append(text.Length == 0 ? "" : " ").Append(Hex((uint)first)).Append(last > first ? ".." + Hex((uint)last) : "");
            }
        }

        foreach (int point in set)
        {
            if (point != last + 1)
            {
                Write();
                first = point;
            }

            last = point;
        }

        Write();
        return text.ToString();
    }
}
