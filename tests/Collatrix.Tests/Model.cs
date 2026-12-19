// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Collatrix.Tests;

/// <summary>
/// A second implementation of SPEC.md sections 3 to 5, written as plainly as the text allows and
/// sharing nothing with the engine, to check the engine against. It builds every list in full,
/// knows no fast path, and takes its rules from fields instead of from a table file.
/// </summary>
internal sealed class Model
{
    public int Levels = 3;
    public string Source = "";
    public uint UnmappedBase = 0xFBC0;
    public bool Discontiguous;
    public bool Backwards;
    public readonly SortedSet<int>?[] BackwardsChars = new SortedSet<int>?[5];
    public SortedSet<int>? Prevowels;
    public SortedSet<int>? PrevowelFollowers;
    public int Position;
    public string CaseFirst = "lower";
    public readonly Dictionary<uint, uint> Leads = new();
    public readonly List<int[]> ImplicitRanges = new();
    public SortedSet<int>? HanCore;
    public SortedSet<int>? HanOther;
    public readonly List<Mapping> Mappings = new();

    public sealed class Mapping
    {
        public int[] Before = new int[0];
        public int[] Points = new int[0];
        public uint[][] Weights = new uint[0][];
        public bool[] Variable = new bool[0];
        public bool[] Group = new bool[0];

        public string Left => (Before.Length == 0 ? "" : Join(Before) + " | ") + Join(Points);
    }

    public sealed class Element
    {
        public uint[] W = new uint[5];
        public bool IsVariable;
        public bool BeginsGroup;
        public int Owner;
        public int Start;
        public int End;
    }

    private sealed class Point
    {
        public int Value;
        public int Class;
        public int Start;
        public int End;
    }

    // Writing the rules down as a table file.

    public string ToText(int seed = 0)
    {
        var lines = new List<string>();
        if (Source.Length != 0)
        {
            lines.Add("@source " + Source);
        }

        lines.Add("@levels " + Levels);
        if (UnmappedBase != 0xFBC0)
        {
            lines.Add("@unmapped uca " + UnmappedBase.ToString("x"));
        }

        if (Discontiguous)
        {
            lines.Add("@contractions discontiguous");
        }

        if (Backwards)
        {
            lines.Add("@backwards 2");
        }

        for (int level = 1; level <= 4; level++)
        {
            if (BackwardsChars[level] is { } set)
            {
                lines.Add("@backwards-chars " + level + " " + Join(set));
            }
        }

        if (Prevowels is not null)
        {
            lines.Add("@reorder-prevowels " + Join(Prevowels) + (PrevowelFollowers is null ? "" : " ; " + Join(PrevowelFollowers)));
        }

        if (Position != 0)
        {
            lines.Add("@position " + Position);
        }

        if (CaseFirst != "lower")
        {
            lines.Add("@case-first " + CaseFirst);
        }

        if (Leads.Count != 0)
        {
            var pairs = new StringBuilder("@reorder-leads");
            foreach (var pair in Leads)
            {
                pairs.Append(' ').Append(pair.Key.ToString("X2")).Append('>').Append(pair.Value.ToString("X2"));
            }

            lines.Add(pairs.ToString());
        }

        if (HanCore is not null)
        {
            lines.Add("@han-core " + Join(HanCore));
        }

        if (HanOther is not null)
        {
            lines.Add("@han-other " + Join(HanOther));
        }

        foreach (var mapping in Mappings)
        {
            var line = new StringBuilder(mapping.Left).Append(" ; ");
            for (int i = 0; i < mapping.Weights.Length; i++)
            {
                line.Append('[').Append(mapping.Variable[i] ? "*" : "").Append(mapping.Group[i] ? "+" : mapping.Variable[i] ? "" : ".");
                for (int level = 0; level < Levels; level++)
                {
                    line.Append(level == 0 ? "" : ".").Append(mapping.Weights[i][level].ToString("X"));
                }

                line.Append(']');
            }

            lines.Add(line.ToString());
        }

        // Directives and mappings may come in any order, so they are written in a shuffled one.
        var random = new Random(seed);
        for (int i = lines.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            string swap = lines[i];
            lines[i] = lines[j];
            lines[j] = swap;
        }

        // The order among these lines does matter.
        foreach (int[] range in ImplicitRanges)
        {
            lines.Add("@implicitweights " + range[0].ToString("X") + ".." + range[1].ToString("X") + "; " + ((uint)range[2]).ToString("X"));
        }

        return "@format collatrix 0\n" + string.Join("\n", lines) + "\n@end\n";
    }

    private static string Join(IEnumerable<int> points)
    {
        var text = new StringBuilder();
        foreach (int point in points)
        {
            text.Append(text.Length == 0 ? "" : " ").Append(point.ToString("X4"));
        }

        return text.ToString();
    }

    // Section 3.

    private static Dictionary<int, int> s_classes = new();
    private static Dictionary<int, int[]> s_canonical = new();
    private static Dictionary<int, int[]> s_compatibility = new();

    public static IEnumerable<int> Decomposable => s_compatibility.Keys;

    public static void ReadUnicodeData(string path)
    {
        foreach (string line in File.ReadAllLines(path))
        {
            if (line.StartsWith("#", StringComparison.Ordinal) || line.Length == 0)
            {
                continue;
            }

            string[] fields = line.Split(';');
            int point = Convert.ToInt32(fields[0], 16);
            s_classes[point] = int.Parse(fields[1]);
            if (fields[2].Length == 0)
            {
                continue;
            }

            bool isCompatibility = fields[2][0] == '<';
            var points = new List<int>();
            foreach (string part in fields[2].Split(' '))
            {
                if (part[0] != '<')
                {
                    points.Add(Convert.ToInt32(part, 16));
                }
            }

            s_compatibility[point] = points.ToArray();
            if (!isCompatibility)
            {
                s_canonical[point] = points.ToArray();
            }
        }
    }

    public static int ClassOf(int point) => s_classes.TryGetValue(point, out int value) ? value : 0;

    private static void Expand(int point, Decomposition decomposition, List<int> into)
    {
        var steps = decomposition == Decomposition.Full ? s_compatibility : s_canonical;
        if (decomposition != Decomposition.None && steps.TryGetValue(point, out int[]? parts))
        {
            foreach (int part in parts)
            {
                Expand(part, decomposition, into);
            }
        }
        else
        {
            into.Add(point);
        }
    }

    private static List<Point> NormalizePoints(string text, Decomposition decomposition)
    {
        var points = new List<Point>();
        for (int i = 0; i < text.Length;)
        {
            int length = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
            int value = length == 2 ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            var parts = new List<int>();
            Expand(value, decomposition, parts);
            foreach (int part in parts)
            {
                points.Add(new Point { Value = part, Class = ClassOf(part), Start = i, End = i + length });
            }

            i += length;
        }

        if (decomposition != Decomposition.None)
        {
            // Canonical ordering as UAX #15 states it: exchange neighbours until none is out of order.
            for (bool changed = true; changed;)
            {
                changed = false;
                for (int i = 1; i < points.Count; i++)
                {
                    if (points[i].Class != 0 && points[i - 1].Class > points[i].Class)
                    {
                        var swap = points[i];
                        points[i] = points[i - 1];
                        points[i - 1] = swap;
                        changed = true;
                    }
                }
            }
        }

        return points;
    }

    public static List<int> Normalize(string text, Decomposition decomposition) =>
        NormalizePoints(text, decomposition).ConvertAll(point => point.Value);

    // Section 4.

    public List<Element> Elements(string text, CollationSettings settings)
    {
        var points = NormalizePoints(text, settings.Decomposition);
        if (Prevowels is not null)
        {
            for (int i = 0; i + 1 < points.Count; i++)
            {
                int next = points[i + 1].Value;
                if (Prevowels.Contains(points[i].Value)
                    && (PrevowelFollowers is null ? !Prevowels.Contains(next) : PrevowelFollowers.Contains(next)))
                {
                    var swap = points[i];
                    points[i] = points[i + 1];
                    points[i + 1] = swap;
                    i++;
                }
            }
        }

        // Code points consumed out of order are removed from the list, as the text describes.
        var result = new List<Element>();
        for (int i = 0; i < points.Count;)
        {
            var taken = new List<Point> { points[i] };
            int owner = points[i].Value;
            var match = FindContext(points, i);
            int length = 1;
            if (match is null)
            {
                match = FindLongest(points, i, out length);
                taken = points.GetRange(i, length);
                if (Discontiguous)
                {
                    var matched = taken.ConvertAll(point => point.Value);
                    var skipped = new List<int>();
                    for (int at = i + length; at < points.Count && points[at].Class != 0;)
                    {
                        var mark = points[at];
                        bool isBlocked = skipped.Exists(other => other >= mark.Class);
                        var longer = new List<int>(matched) { mark.Value };
                        var extension = isBlocked ? null : Find(longer.ToArray());
                        if (extension is null)
                        {
                            skipped.Add(mark.Class);
                            at++;
                        }
                        else
                        {
                            match = extension;
                            matched = longer;
                            taken.Add(mark);
                            points.RemoveAt(at);
                        }
                    }
                }
            }

            int start = int.MaxValue;
            int end = 0;
            foreach (var point in taken)
            {
                start = Math.Min(start, point.Start);
                end = Math.Max(end, point.End);
            }

            foreach (var element in match is null ? Unmapped(owner) : Mapped(match))
            {
                element.Owner = owner;
                element.Start = start;
                element.End = end;
                result.Add(element);
            }

            i += length;
        }

        ApplyElementSteps(result, settings.Shifted);
        return result;
    }

    private Mapping? FindContext(List<Point> points, int at)
    {
        Mapping? best = null;
        foreach (var mapping in Mappings)
        {
            int count = mapping.Before.Length;
            if (count == 0 || count > at || mapping.Points[0] != points[at].Value || (best is not null && best.Before.Length > count))
            {
                continue;
            }

            bool matches = true;
            for (int i = 0; i < count; i++)
            {
                matches &= points[at - count + i].Value == mapping.Before[i];
            }

            best = matches ? mapping : best;
        }

        return best;
    }

    private Mapping? FindLongest(List<Point> points, int at, out int length)
    {
        Mapping? best = null;
        length = 1;
        foreach (var mapping in Mappings)
        {
            int count = mapping.Points.Length;
            if (mapping.Before.Length != 0 || at + count > points.Count || (best is not null && count <= length))
            {
                continue;
            }

            bool matches = true;
            for (int i = 0; i < count; i++)
            {
                matches &= points[at + i].Value == mapping.Points[i];
            }

            if (matches)
            {
                best = mapping;
                length = count;
            }
        }

        return best;
    }

    private Mapping? Find(int[] sequence) =>
        Mappings.Find(mapping => mapping.Before.Length == 0 && Join(mapping.Points) == Join(sequence));

    private static List<Element> Mapped(Mapping mapping)
    {
        var elements = new List<Element>();
        for (int i = 0; i < mapping.Weights.Length; i++)
        {
            var element = new Element { IsVariable = mapping.Variable[i], BeginsGroup = i == 0 || mapping.Group[i] };
            Array.Copy(mapping.Weights[i], 0, element.W, 1, 4);
            elements.Add(element);
        }

        return elements;
    }

    private List<Element> Unmapped(int point)
    {
        uint lead = 0;
        uint trail = 0;
        bool isDone = false;
        foreach (int[] range in ImplicitRanges)
        {
            if (point < range[0] || point > range[1] || isDone)
            {
                continue;
            }

            int origin = range[0];
            foreach (int[] other in ImplicitRanges)
            {
                origin = other[2] == range[2] && other[0] < origin ? other[0] : origin;
            }

            lead = (uint)range[2];
            trail = (uint)(point - origin) | 0x8000;
            isDone = true;
        }

        if (!isDone)
        {
            uint start = HanCore is not null && HanCore.Contains(point) ? 0xFB40
                : HanOther is not null && HanOther.Contains(point) ? 0xFB80
                : UnmappedBase;
            lead = start + (uint)(point >> 15);
            trail = (uint)(point & 0x7FFF) | 0x8000;
        }

        return new List<Element>
        {
            new() { W = new uint[] { 0, lead, 0x20, 2, 0 }, BeginsGroup = true },
            new() { W = new uint[] { 0, trail, 0, 0, uint.MaxValue } },
        };
    }

    // The per-element steps of section 5.

    private void ApplyElementSteps(List<Element> elements, bool shifted)
    {
        bool isWide = IsWide();
        bool afterVariable = false;
        foreach (var element in elements)
        {
            uint[] w = element.W;
            bool isTrail = w[4] == uint.MaxValue && w[2] == 0 && w[3] == 0;
            if (isTrail)
            {
                w[4] = 0;
            }

            if (w[3] != 0)
            {
                w[3] = CaseFirst == "off" ? w[3] & 0xFFFF3FFF : CaseFirst == "upper" ? w[3] ^ 0xC000 : w[3];
            }

            if (shifted)
            {
                if (w[1] == 0 && w[2] == 0 && w[3] == 0)
                {
                    w[4] = 0;
                }
                else if (element.IsVariable)
                {
                    w[4] = MoveLead(w[1], isWide);
                    w[1] = w[2] = w[3] = 0;
                    afterVariable = true;
                }
                else if (w[1] == 0 && afterVariable)
                {
                    w[2] = w[3] = w[4] = 0;
                }
                else
                {
                    afterVariable = afterVariable && w[1] == 0;
                    w[4] = uint.MaxValue;
                }
            }

            w[1] = isTrail ? w[1] : MoveLead(w[1], isWide);
        }
    }

    private uint MoveLead(uint primary, bool isWide)
    {
        if (primary == 0)
        {
            return 0;
        }

        uint size = isWide ? 0x1000000u : 0x100u;
        uint lead = primary / size;
        return (Leads.TryGetValue(lead, out uint moved) ? moved : lead) * size + primary % size;
    }

    private bool IsWide()
    {
        bool isWide = UnmappedBase + 0x21 > 0xFFFF;
        foreach (int[] range in ImplicitRanges)
        {
            isWide |= (uint)range[2] > 0xFFFF;
            for (int point = range[0]; point <= range[1]; point++)
            {
                isWide |= Unmapped(point)[1].W[1] > 0xFFFF;
            }
        }

        foreach (var mapping in Mappings)
        {
            foreach (uint[] weights in mapping.Weights)
            {
                isWide |= weights[0] > 0xFFFF;
            }
        }

        return isWide;
    }

    // Section 5.

    public int Compare(string first, string second, CollationSettings settings)
    {
        int strength = (int)settings.Strength;
        int levels = Math.Min(strength, Levels) + (settings.Shifted && strength >= 4 ? 1 : 0);
        var left = Elements(first, settings);
        var right = Elements(second, settings);
        for (int level = 1; level <= levels; level++)
        {
            int order = Lexicographic(FinishedList(left, level, settings), FinishedList(right, level, settings));
            if (order != 0)
            {
                return order;
            }
        }

        return strength < 5 ? 0 : CompareNormalized(first, second);
    }

    public static int CompareNormalized(string first, string second) => Lexicographic(
        Normalize(first, Decomposition.Canonical).ConvertAll(point => (uint)point),
        Normalize(second, Decomposition.Canonical).ConvertAll(point => (uint)point));

    private static int Lexicographic(List<uint> left, List<uint> right)
    {
        for (int i = 0; i < left.Count && i < right.Count; i++)
        {
            if (left[i] != right[i])
            {
                return left[i] < right[i] ? -1 : 1;
            }
        }

        return left.Count.CompareTo(right.Count);
    }

    private List<uint> FinishedList(List<Element> elements, int level, CollationSettings settings)
    {
        var groups = new List<List<uint>>();
        var owners = new List<int>();
        foreach (var element in elements)
        {
            if (element.BeginsGroup)
            {
                groups.Add(new List<uint>());
                owners.Add(element.Owner);
            }

            if (element.W[level] != 0)
            {
                groups[groups.Count - 1].Add(element.W[level]);
            }
        }

        if (BackwardsChars[level] is { } set)
        {
            for (int i = 0; i < groups.Count; i++)
            {
                int end = i;
                while (end < groups.Count && set.Contains(owners[end]))
                {
                    end++;
                }

                groups.Reverse(i, end - i);
                i = Math.Max(i, end - 1);
            }
        }

        if (level == 2 && (settings.Backwards ?? Backwards))
        {
            groups.Reverse();
            groups.ForEach(group => group.Reverse());
        }

        var list = new List<uint>();
        uint empty = 0;
        foreach (var group in groups)
        {
            if (Position == level)
            {
                if (group.Count == 0)
                {
                    empty++;
                    continue;
                }

                list.Add(1 + empty);
                empty = 0;
            }

            list.AddRange(group);
        }

        return list;
    }
}
