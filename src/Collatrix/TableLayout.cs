// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Collatrix;

/// <summary>
/// The arrays lookups run on, worked out once from a table's mappings and directives and never
/// changed afterwards. The steps that depend only on the table (case-first and lead-byte
/// reordering, SPEC.md sections 5.1.5 and 5.1.7) are already applied to the elements here.
/// </summary>
internal sealed class TableLayout
{
    // A code point's cell: where the elements of its simple mapping begin (22 bits), how many there
    // are (3 bits, 0 when the cell does not hold them), and these marks.
    public const uint IndexMask = 0x003FFFFF;
    public const int CountShift = 22;
    public const uint CountMask = 7;

    /// <summary>It can continue a contraction or a prefix context begun before it.</summary>
    public const uint Continues = 1u << 25;

    /// <summary>It would be plain but for the contractions it begins.</summary>
    public const uint IsPlainAlone = 1u << 26;

    /// <summary>More than a simple mapping begins with it: see <see cref="OpeningAt"/>.</summary>
    public const uint IsOpening = 1u << 27;
    public const uint HasCanonical = 1u << 28;
    public const uint HasFull = 1u << 29;
    public const uint IsVariable = 1u << 30;

    /// <summary>
    /// Anything but a starter outside the surrogates that maps to exactly one element with a
    /// primary, whatever its neighbours are.
    /// </summary>
    public const uint NotPlain = 1u << 31;

    // Roles a code point can play for its neighbours.

    public const byte Prevowel = 1;
    public const byte PrevowelFollower = 2;

    /// <summary>Some mapping that begins with it begins with an element the shifted rule could silence.</summary>
    public const byte OpensSoftly = 4;

    public const uint ImplicitSecondary = 0x20;
    private const uint ImplicitTertiary = 2;
    private const uint CaseBits = 0xC000;
    private const uint HanCoreBase = 0xFB40;
    private const uint HanOtherBase = 0xFB80;
    private const int BlockBits = 7;
    private const int BlockMask = (1 << BlockBits) - 1;

    public readonly TableRules Rules;
    public readonly ushort[] Blocks = new ushort[(CodePoints.Last >> BlockBits) + 1];
    public readonly uint[] Cells;
    public readonly byte[] Roles;

    /// <summary>For cells with <see cref="IsOpening"/>, the index of their opening.</summary>
    public readonly int[] OpeningAt;
    public readonly CollationElement[] Elements;
    public readonly Opening[] Openings;
    public readonly SequenceNode[] Nodes;
    public readonly int[] EdgePoints;
    public readonly int[] EdgeNodes;

    /// <summary>The longest <c>before</c> of any prefix context; 0 when the table has none.</summary>
    public readonly int LongestContext;

    /// <summary>The bytes a key gives each weight of levels 1 to 4 (index 0 is unused).</summary>
    public readonly int[] KeyWidths = new int[TableRules.MaxLevels + 1];

    /// <summary>The same for the quaternary level that the shifted setting adds.</summary>
    public readonly int ShiftedKeyWidth;

    /// <summary>Whether an unmapped code point can have a lead element without a primary.</summary>
    public readonly bool UnmappedOpensSoftly;

    private readonly int _leadShift;
    private readonly uint _implicitTertiary;
    private readonly int[] _implicitOrigins;

    public TableLayout(TableRules rules, Dictionary<MappingKey, CollationElement[]> mappings)
    {
        Rules = rules;
        _implicitOrigins = FindOrigins(rules.ImplicitRanges);
        bool isWide = NeedsWidePrimaries(rules, mappings);
        _leadShift = isWide ? 24 : 8;
        _implicitTertiary = ApplyCaseFirst(ImplicitTertiary);

        int blockCount = 1;
        foreach (var key in mappings.Keys)
        {
            foreach (int point in key.Before)
            {
                Claim(point, ref blockCount);
            }

            foreach (int point in key.Points)
            {
                Claim(point, ref blockCount);
            }
        }

        ClaimAll(rules.Prevowels, ref blockCount);
        ClaimAll(rules.PrevowelFollowers, ref blockCount);
        Cells = new uint[blockCount << BlockBits];
        Roles = new byte[blockCount << BlockBits];
        OpeningAt = new int[blockCount << BlockBits];
        Cells.AsSpan().Fill(NotPlain);

        var elements = new List<CollationElement>();
        var openings = new Dictionary<int, OpeningDraft>();
        var inContexts = new HashSet<int>();
        foreach (var mapping in mappings)
        {
            var key = mapping.Key;
            int point = key.Points[0];
            int start = elements.Count;
            foreach (var element in mapping.Value)
            {
                elements.Add(Transform(element));
            }

            if (!LeavesShiftedStateClear(elements[start]))
            {
                Roles[Slot(point)] |= OpensSoftly;
            }

            if (key.HasContext)
            {
                LongestContext = Math.Max(LongestContext, key.Before.Length);
                Draft(openings, point).Contexts.Reach(key.Before, backwards: true).Take(start, mapping.Value.Length);
                inContexts.UnionWith(key.Before);
                MarkContinuing(key.Before);
                Cells[Slot(point)] |= Continues;
            }
            else if (key.Points.Length > 1 || mapping.Value.Length > CountMask || start > IndexMask)
            {
                Draft(openings, point).Sequences.Reach(key.Points.AsSpan(1), backwards: false).Take(start, mapping.Value.Length);
                MarkContinuing(key.Points);
            }
            else
            {
                Cells[Slot(point)] |= ((uint)mapping.Value.Length << CountShift) | (uint)start;
            }
        }

        Elements = elements.ToArray();
        MarkSet(rules.Prevowels, Prevowel);
        MarkSet(rules.PrevowelFollowers, PrevowelFollower);

        var nodes = new List<SequenceNode>();
        var edgePoints = new List<int>();
        var edgeNodes = new List<int>();
        var openingList = new List<Opening>();
        foreach (var entry in openings)
        {
            ref uint cell = ref Cells[Slot(entry.Key)];
            if (((cell >> CountShift) & CountMask) != 0)
            {
                entry.Value.Sequences.Take((int)(cell & IndexMask), (int)((cell >> CountShift) & CountMask));
            }

            cell |= IsOpening;
            OpeningAt[Slot(entry.Key)] = openingList.Count;
            int sequences = Flatten(entry.Value.Sequences, nodes, edgePoints, edgeNodes);
            int contexts = entry.Value.Contexts.Next.Count == 0
                ? -1
                : Flatten(entry.Value.Contexts, nodes, edgePoints, edgeNodes);
            openingList.Add(new Opening(sequences, contexts));
        }

        Openings = openingList.ToArray();
        Nodes = nodes.ToArray();
        EdgePoints = edgePoints.ToArray();
        EdgeNodes = edgeNodes.ToArray();
        MarkPlainCells(mappings, inContexts);

        UnmappedOpensSoftly = rules.UnmappedBase == 0 || rules.ImplicitRanges.Exists(range => range.Base == 0);
        ShiftedKeyWidth = SetKeyWidths(isWide);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint CellOf(int codePoint) =>
        Cells[(Blocks[codePoint >> BlockBits] << BlockBits) | (codePoint & BlockMask)];

    /// <summary>
    /// Whether the code unit at a position is read as a plain code point: its cell has none of the
    /// bits that rule it out, or only begins contractions that what follows cannot continue.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsPlainAt(ReadOnlySpan<char> text, int position, uint cell, uint notPlain) =>
        (cell & notPlain) == 0 || (IsPlainIfAlone(cell, notPlain) && StandsAlone(text, position, notPlain));

    private static bool IsPlainIfAlone(uint cell, uint notPlain) =>
        (cell & ((notPlain & ~NotPlain) | IsPlainAlone)) == IsPlainAlone;

    private bool StandsAlone(ReadOnlySpan<char> text, int position, uint notPlain)
    {
        if (position + 1 == text.Length)
        {
            return true;
        }

        // The next one is a starter that does not decompose, so no mark can follow this one.
        uint next = CellOf(text[position + 1]);
        return (next & Continues) == 0 && ((next & notPlain) == 0 || IsPlainIfAlone(next, notPlain));
    }

    public Opening OpeningOf(int codePoint) => Openings[OpeningAt[Slot(codePoint)]];

    public byte RolesOf(int codePoint) => Roles[Slot(codePoint)];

    /// <summary>The node reached from another by one code point, or -1.</summary>
    public int Follow(int node, int codePoint)
    {
        int low = Nodes[node].EdgeStart;
        int high = low + Nodes[node].EdgeCount - 1;
        while (low <= high)
        {
            int middle = (low + high) >> 1;
            int point = EdgePoints[middle];
            if (point == codePoint)
            {
                return EdgeNodes[middle];
            }

            if (point < codePoint)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return -1;
    }

    /// <summary>The two elements of a code point without a mapping (SPEC.md section 4.5).</summary>
    public void Unmapped(int codePoint, out CollationElement lead, out CollationElement trail)
    {
        uint leadPrimary;
        uint trailPrimary;
        int range = ImplicitRangeOf(codePoint);
        if (range >= 0)
        {
            leadPrimary = Rules.ImplicitRanges[range].Base;
            trailPrimary = (uint)(codePoint - _implicitOrigins[range]) | 0x8000;
        }
        else
        {
            uint start = Rules.HanCore is { } core && core.Contains(codePoint) ? HanCoreBase
                : Rules.HanOther is { } other && other.Contains(codePoint) ? HanOtherBase
                : Rules.UnmappedBase;
            leadPrimary = start + (uint)(codePoint >> 15);
            trailPrimary = ((uint)codePoint & 0x7FFF) | 0x8000;
        }

        lead = new CollationElement(MoveLead(leadPrimary), ImplicitSecondary, _implicitTertiary);
        trail = new CollationElement(trailPrimary, 0, 0);
    }

    private static int[] FindOrigins(List<ImplicitRange> ranges)
    {
        var origins = new int[ranges.Count];
        for (int i = 0; i < origins.Length; i++)
        {
            origins[i] = ranges[i].First;
            foreach (var other in ranges)
            {
                if (other.Base == ranges[i].Base)
                {
                    origins[i] = Math.Min(origins[i], other.First);
                }
            }
        }

        return origins;
    }

    private bool NeedsWidePrimaries(TableRules rules, Dictionary<MappingKey, CollationElement[]> mappings)
    {
        uint largest = rules.UnmappedBase + (CodePoints.Last >> 15);
        for (int i = 0; i < rules.ImplicitRanges.Count; i++)
        {
            var range = rules.ImplicitRanges[i];
            largest = Math.Max(largest, Math.Max(range.Base, (uint)(range.Last - _implicitOrigins[i])));
        }

        foreach (var elements in mappings.Values)
        {
            foreach (var element in elements)
            {
                largest = Math.Max(largest, element.W1);
            }
        }

        return largest > ushort.MaxValue;
    }

    private int ImplicitRangeOf(int codePoint)
    {
        var ranges = Rules.ImplicitRanges;
        for (int i = 0; i < ranges.Count; i++)
        {
            if (codePoint >= ranges[i].First && codePoint <= ranges[i].Last)
            {
                return i;
            }
        }

        return -1;
    }

    private CollationElement Transform(CollationElement element) =>
        new(MoveLead(element.W1), element.W2, ApplyCaseFirst(element.W3), element.W4, element.IsVariable, element.BeginsGroup);

    private uint MoveLead(uint primary)
    {
        if (primary == 0)
        {
            return 0;
        }

        byte lead = (byte)(primary >> _leadShift);
        return (primary & ~(0xFFu << _leadShift)) | ((uint)Rules.LeadMap[lead] << _leadShift);
    }

    private uint ApplyCaseFirst(uint tertiary) =>
        tertiary == 0 ? 0
        : Rules.CaseFirst == CaseFirst.Off ? tertiary & ~CaseBits
        : Rules.CaseFirst == CaseFirst.Upper ? tertiary ^ CaseBits
        : tertiary;

    /// <summary>Whether the shifted rule treats what follows the same, whatever came before the element.</summary>
    private static bool LeavesShiftedStateClear(CollationElement element) =>
        element.W1 != 0 || (element.IsVariable && (element.W2 | element.W3) != 0);

    private int Slot(int codePoint) => (Blocks[codePoint >> BlockBits] << BlockBits) | (codePoint & BlockMask);

    private void Claim(int codePoint, ref int blockCount)
    {
        ref ushort block = ref Blocks[codePoint >> BlockBits];
        if (block == 0)
        {
            block = (ushort)blockCount++;
        }
    }

    private void ClaimAll(CodePointSet? set, ref int blockCount)
    {
        for (int i = 0; set is not null && i < set.RangeCount; i++)
        {
            var range = set.Range(i);
            for (int block = range.First >> BlockBits; block <= range.Last >> BlockBits; block++)
            {
                Claim(block << BlockBits, ref blockCount);
            }
        }
    }

    private void MarkSet(CodePointSet? set, byte role)
    {
        for (int i = 0; set is not null && i < set.RangeCount; i++)
        {
            var range = set.Range(i);
            for (int point = range.First; point <= range.Last; point++)
            {
                Roles[Slot(point)] |= role;
            }
        }
    }

    private void MarkContinuing(int[] sequence)
    {
        for (int i = 1; i < sequence.Length; i++)
        {
            Cells[Slot(sequence[i])] |= Continues;
        }
    }

    private void MarkPlainCells(Dictionary<MappingKey, CollationElement[]> mappings, HashSet<int> inContexts)
    {
        foreach (var key in mappings.Keys)
        {
            int point = key.Points[0];
            int slot = Slot(point);
            uint cell = Cells[slot];
            if (((cell >> CountShift) & CountMask) != 1)
            {
                continue;
            }

            var element = Elements[cell & IndexMask];
            bool isPlain = element.W1 != 0
                && (point < 0xD800 || point > 0xDFFF)
                && NormalizationData.ClassOf(point) == 0
                && (Roles[slot] & Prevowel) == 0
                && !inContexts.Contains(point);
            if (isPlain && (cell & IsOpening) == 0)
            {
                cell &= ~NotPlain;
            }
            else if (isPlain && Openings[OpeningAt[slot]].Contexts < 0)
            {
                cell |= IsPlainAlone;
            }

            bool isHangul = NormalizationData.IsHangulSyllable(point);
            cell |= isHangul || !NormalizationData.Decompose(point, false).IsEmpty ? HasCanonical : 0;
            cell |= isHangul || !NormalizationData.Decompose(point, true).IsEmpty ? HasFull : 0;
            cell |= element.IsVariable ? IsVariable : 0;
            Cells[slot] = cell;
        }
    }

    private int SetKeyWidths(bool isWide)
    {
        uint second = ImplicitSecondary;
        uint third = _implicitTertiary;
        uint fourth = 0;
        uint variable = 0;
        foreach (var element in Elements)
        {
            second = Math.Max(second, element.W2);
            third = Math.Max(third, element.W3);
            fourth = Math.Max(fourth, element.W4);
            variable = Math.Max(variable, element.IsVariable ? element.W1 : 0);
        }

        KeyWidths[1] = isWide ? 4 : 2;
        KeyWidths[2] = BytesFor(second);
        KeyWidths[3] = BytesFor(third);
        KeyWidths[4] = BytesFor(fourth);
        if (Rules.PositionLevel != 0)
        {
            // The group counts of section 5.1.6 can be as large as the string is long.
            KeyWidths[Rules.PositionLevel] = 4;
        }

        // The largest quaternary is written as all ones, which must stay above every primary.
        return variable < ushort.MaxValue ? 2 : 4;
    }

    private static int BytesFor(uint weight) => weight <= byte.MaxValue ? 1 : weight <= ushort.MaxValue ? 2 : 4;

    private static OpeningDraft Draft(Dictionary<int, OpeningDraft> drafts, int codePoint)
    {
        if (!drafts.TryGetValue(codePoint, out var draft))
        {
            draft = new OpeningDraft();
            drafts.Add(codePoint, draft);
        }

        return draft;
    }

    private static int Flatten(NodeDraft draft, List<SequenceNode> nodes, List<int> edgePoints, List<int> edgeNodes)
    {
        // Breadth first with a queue: a contraction may be longer than a call stack is deep.
        int root = nodes.Count;
        int numbered = root + 1;
        var waiting = new Queue<NodeDraft>();
        waiting.Enqueue(draft);
        while (waiting.Count != 0)
        {
            var node = waiting.Dequeue();
            nodes.Add(new SequenceNode(node.ElementStart, node.ElementCount, edgePoints.Count, node.Next.Count));
            foreach (var next in node.Next)
            {
                edgePoints.Add(next.Key);
                edgeNodes.Add(numbered++);
                waiting.Enqueue(next.Value);
            }
        }

        return root;
    }

    /// <summary>What can begin at a code point besides its simple mapping.</summary>
    internal readonly struct Opening
    {
        /// <summary>The node for the code point itself; its edges lead on into contractions.</summary>
        public readonly int Sequences;

        /// <summary>The node whose edges lead backwards through the prefix contexts, or -1.</summary>
        public readonly int Contexts;

        public Opening(int sequences, int contexts)
        {
            Sequences = sequences;
            Contexts = contexts;
        }
    }

    /// <summary>A sequence of code points that is a mapping or the beginning of one.</summary>
    internal readonly struct SequenceNode
    {
        public readonly int ElementStart;

        /// <summary>0 when the sequence only begins longer mappings and is not one itself.</summary>
        public readonly int ElementCount;
        public readonly int EdgeStart;
        public readonly int EdgeCount;

        public SequenceNode(int elementStart, int elementCount, int edgeStart, int edgeCount)
        {
            ElementStart = elementStart;
            ElementCount = elementCount;
            EdgeStart = edgeStart;
            EdgeCount = edgeCount;
        }
    }

    private sealed class OpeningDraft
    {
        public readonly NodeDraft Sequences = new();
        public readonly NodeDraft Contexts = new();
    }

    private sealed class NodeDraft
    {
        public readonly SortedDictionary<int, NodeDraft> Next = new();
        public int ElementStart;
        public int ElementCount;

        public void Take(int elementStart, int elementCount)
        {
            ElementStart = elementStart;
            ElementCount = elementCount;
        }

        public NodeDraft Reach(ReadOnlySpan<int> points, bool backwards)
        {
            var node = this;
            for (int i = 0; i < points.Length; i++)
            {
                int point = points[backwards ? points.Length - 1 - i : i];
                if (!node.Next.TryGetValue(point, out var next))
                {
                    next = new NodeDraft();
                    node.Next.Add(point, next);
                }

                node = next;
            }

            return node;
        }
    }
}
