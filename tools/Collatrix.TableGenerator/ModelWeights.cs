// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Collatrix.TableGenerator;

/// <summary>A part of the primary order that the engine's implicit weights express (generator SPEC.md section 6.4).</summary>
/// <param name="Base">The lead primary of its code points.</param>
/// <param name="Points">Its code points, in ascending order.</param>
internal sealed record ImplicitPart(uint Base, List<int> Points)
{
    /// <summary>The maximal intervals of consecutive code points.</summary>
    public IEnumerable<(int First, int Last)> Intervals()
    {
        for (int i = 0; i < Points.Count;)
        {
            int end = i;
            while (end + 1 < Points.Count && Points[end + 1] == Points[end] + 1)
            {
                end++;
            }

            yield return (Points[i], Points[end]);
            i = end + 1;
        }
    }
}

/// <summary>The values the generator gives to a model's weight variables (generator SPEC.md section 6).</summary>
internal sealed class ModelWeights
{
    /// <summary>The lower weights that the engine gives to implicit code points (ENGINE 4.5).</summary>
    private static readonly uint[] ImplicitWeights = { 0, 0, 0x20, 2 };

    private static readonly Scale[] Narrow = { new(0, 0, 0), new(0x100, 2, 0xFBBF), new(0x10, 0x10, 0xFFFF), new(4, 4, 0xFFFF) };
    private static readonly Scale[] Wide = { new(0, 0, 0), new(0x100000, 0x100, 0xFBBFFFFF), new(0x100000, 0x100, uint.MaxValue), new(0x100000, 0x100, uint.MaxValue) };

    private readonly Dictionary<Atom, uint> _primaries = new();
    private readonly HashSet<Unit> _implicit = new();
    private readonly Dictionary<Atom, uint> _trails = new();
    private readonly uint[]?[] _lower = new uint[4][];

    /// <summary>For each level, the defining strings in weight order with their values.</summary>
    private readonly List<(string Defining, uint Value)>[] _given = { new(), new(), new(), new() };
    private readonly bool[] _isWide = new bool[4];

    public uint UnmappedBase => _isWide[1] ? 0xFBC00000 : 0xFBC0;

    /// <summary>The parts whose code points get no mapping, by primary.</summary>
    public List<ImplicitPart> Parts { get; } = new();

    public uint Primary(Atom atom) => _primaries[atom];

    /// <summary>
    /// For an atom of an implicit part, the primary of the second element that the engine gives its
    /// representative, which every other use of the atom writes after it; 0 for other atoms.
    /// </summary>
    public uint Trail(Atom atom) => _trails.GetValueOrDefault(atom);

    /// <summary>Whether the implicit weights give a unit its elements without a mapping.</summary>
    public bool IsImplicit(Unit unit) => _implicit.Contains(unit);

    public uint Lower(int level, int variable) => _lower[level]![variable];

    public int CountOf(int level) => _given[level].Count;

    public int WidthOf(int level) => _isWide[level] ? 32 : 16;

    /// <param name="model">The model whose variables get values.</param>
    /// <param name="hostOrder">The place of each defining string in the host's order.</param>
    /// <param name="blocks">The blocks of <c>Blocks.txt</c>, in ascending order; a run stays within one.</param>
    /// <param name="repertoire">The code points of the repertoire; a part that has all of its block's is implicit.</param>
    /// <param name="leastPart">The least number of code points in an implicit part of any other.</param>
    /// <param name="primaryWidth">The width of the primaries that the run file asks for, or 0.</param>
    /// <param name="relativeTo">The weights of the base configuration, if there is one.</param>
    /// <param name="conflicts">Receives the probes whose facts contradict one another.</param>
    /// <param name="notes">Receives what section 6 says the report lists.</param>
    public static ModelWeights Assign(
        Model model,
        IReadOnlyDictionary<string, int> hostOrder,
        IReadOnlyList<Block> blocks,
        IReadOnlyCollection<int> repertoire,
        int leastPart,
        int primaryWidth,
        ModelWeights? relativeTo,
        List<string> conflicts,
        List<string> notes)
    {
        var weights = new ModelWeights();
        var common = model.Units.TryGetValue(model.Anchor, out var anchor) && anchor.Elements.Length != 0 ? anchor.Elements[0] : new Element(null, -1, -1);
        var orders = new WeightOrder?[]
        {
            null, null,
            model.Variables[2]!.Arrange(common.Secondary, hostOrder, conflicts),
            model.Variables[3]!.Arrange(common.Tertiary, hostOrder, conflicts),
        };
        var runs = new List<List<(Atom Atom, Unit Unit)>>();
        int crowded = Array.FindIndex(orders, order => order is not null && order.Common >= ImplicitWeights[Array.IndexOf(orders, order)]);
        if (crowded < 0)
        {
            runs = weights.Divide(model, orders, blocks, repertoire, leastPart);
        }
        else
        {
            notes.Add("6.2: " + orders[crowded]!.Common + " weights of level " + crowded
                + " lie below the common one, which leaves no room for them, so there are no implicit ranges");
        }

        weights.NumberPrimaries(model, runs, primaryWidth, relativeTo, notes);
        for (int level = 2; level <= 3; level++)
        {
            var order = orders[level]!;
            uint[] values = weights.Number(level, order.Defining, runs.Count != 0 ? order.Common : -1, 0, relativeTo, notes);
            weights._lower[level] = Array.ConvertAll(order.Places, place => values[place]);
        }

        return weights;
    }

    /// <summary>
    /// The implicit parts of section 6.4, as lists of atoms with their implicit members: the least
    /// member of the atom's class with the common lower weights. Other strings may use the primary.
    /// A run stays within one block; a code point outside every block is in none. A part is implicit
    /// when it is long enough, or when it has every code point of the repertoire in its block.
    /// </summary>
    private List<List<(Atom Atom, Unit Unit)>> Divide(Model model, WeightOrder?[] orders, IReadOnlyList<Block> blocks, IReadOnlyCollection<int> repertoire, int leastPart)
    {
        var representatives = new Dictionary<Atom, Unit>();
        var prevowelPrimaries = new HashSet<Atom>();
        foreach (var unit in model.Units.Values)
        {
            if (CodePointText.Length(unit.Text) != 1)
            {
                continue;
            }

            if (model.Prevowels?.Contains(unit.FirstCodePoint) == true)
            {
                prevowelPrimaries.UnionWith(unit.Elements.Where(each => each.Primary is not null).Select(each => each.Primary!));
            }

            if (unit.Elements is [{ Primary: { } atom } element]
                && element.Secondary >= 0 && orders[2]!.Places[element.Secondary] == orders[2]!.Common
                && element.Tertiary >= 0 && orders[3]!.Places[element.Tertiary] == orders[3]!.Common
                && (!representatives.TryGetValue(atom, out var other) || unit.FirstCodePoint < other.FirstCodePoint))
            {
                representatives[atom] = unit;
            }
        }

        bool Qualifies(Atom atom) => atom.Text is not null && !atom.IsVariable && !prevowelPrimaries.Contains(atom);

        var inBlock = new Dictionary<Block, int>();
        foreach (int point in repertoire)
        {
            if (BlockOf(point) is { } block)
            {
                inBlock[block] = inBlock.GetValueOrDefault(block) + 1;
            }
        }

        var parts = new List<List<(Atom, Unit)>>();
        var part = new List<(Atom Atom, Unit Unit)>();
        for (int i = 0; i <= model.Atoms.Count; i++)
        {
            var unit = i < model.Atoms.Count && representatives.TryGetValue(model.Atoms[i], out var found)
                && Qualifies(model.Atoms[i]) ? found : null;
            if (part.Count != 0
                && (unit is null
                    || i == model.Atoms.Count - model.AtomsAbove
                    || unit.FirstCodePoint <= part[^1].Unit.FirstCodePoint
                    || BlockOf(unit.FirstCodePoint) is not { } block || block != BlockOf(part[0].Unit.FirstCodePoint)
                    || unit.FirstCodePoint >= part[0].Unit.FirstCodePoint + 0x8000))
            {
                if (part.Count >= leastPart || part.Count == inBlock[BlockOf(part[0].Unit.FirstCodePoint)!.Value])
                {
                    parts.Add(part);
                }

                part = new List<(Atom, Unit)>();
            }

            if (unit is not null)
            {
                part.Add((model.Atoms[i], unit));
            }
        }

        return parts;

        Block? BlockOf(int point)
        {
            int low = 0;
            int high = blocks.Count - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                if (point < blocks[middle].First)
                {
                    high = middle - 1;
                }
                else if (point > blocks[middle].Last)
                {
                    low = middle + 1;
                }
                else
                {
                    return blocks[middle];
                }
            }

            return null;
        }
    }

    /// <summary>Gives every atom its primary. An implicit part takes one value, in the place of its first atom.</summary>
    private void NumberPrimaries(
        Model model, List<List<(Atom Atom, Unit Unit)>> runs, int primaryWidth, ModelWeights? relativeTo, List<string> notes)
    {
        var first = new Dictionary<Atom, List<(Atom Atom, Unit Unit)>>();
        var later = new HashSet<Atom>();
        foreach (var run in runs)
        {
            first.Add(run[0].Atom, run);
            for (int i = 1; i < run.Count; i++)
            {
                later.Add(run[i].Atom);
            }
        }

        var atoms = model.Atoms.FindAll(atom => !later.Contains(atom));
        int below = atoms.FindIndex(atom => atom.Position >= model.Atoms.Count - model.AtomsAbove);
        below = below < 0 ? atoms.Count : below;
        uint[] values = Number(1, atoms.GetRange(0, below).ConvertAll(atom => atom.Defining), -1, atoms.Count - below, relativeTo, notes, primaryWidth);

        // Above the unmapped code points: their leads end below FC00 (FC000000).
        uint start = _isWide[1] ? 0xFC000000 : 0xFC00;
        for (int i = 0; i < atoms.Count; i++)
        {
            uint value = i < below ? values[i] : start + (uint)(i - below);
            _primaries.Add(atoms[i], value);
            if (first.TryGetValue(atoms[i], out var run))
            {
                Parts.Add(new ImplicitPart(value, run.ConvertAll(each => each.Unit.FirstCodePoint)));
                foreach (var (atom, unit) in run)
                {
                    _primaries[atom] = value;
                    _trails.Add(atom, (uint)(unit.FirstCodePoint - run[0].Unit.FirstCodePoint) | 0x8000);
                    _implicit.Add(unit);
                }
            }
        }
    }

    /// <param name="level">The level.</param>
    /// <param name="defining">The defining strings of its weights, in order.</param>
    /// <param name="common">The place of the common weight when it must have the value of the implicit weights, or -1.</param>
    /// <param name="above">How many more primaries there are above the unmapped code points.</param>
    private uint[] Number(
        int level, List<string> defining, int common, int above, ModelWeights? relativeTo, List<string> notes, int width = 0)
    {
        uint[]? values = null;
        if (relativeTo is not null)
        {
            _isWide[level] = relativeTo._isWide[level];
            width = level == 1 ? relativeTo.WidthOf(1) : 0;
            values = NumberFromBase(level, defining, relativeTo._given[level], _isWide[level] ? Wide[level] : Narrow[level], notes);
            if (values is not null && common >= 0 && values[common] != ImplicitWeights[level])
            {
                notes.Add("6.2: level " + level + " is numbered as if it had no base, for the common weight to be that of the implicit ranges");
                values = null;
            }
        }

        values ??= NumberAlone(level, defining.Count, common, above, width, notes);
        for (int i = 0; i < values.Length; i++)
        {
            _given[level].Add((defining[i], values[i]));
        }

        return values;
    }

    /// <summary>Section 6.2: evenly spaced values, in 16 bits when they fit.</summary>
    private uint[] NumberAlone(int level, int count, int common, int above, int width, List<string> notes)
    {
        foreach (bool isWide in width == 0 ? new[] { false, true } : new[] { width == 32 })
        {
            var scale = isWide ? Wide[level] : Narrow[level];
            uint fixedValue = common < 0 ? 0 : ImplicitWeights[level];
            uint least = common < 0 ? scale.Start : fixedValue;

            // From the common weight on when that is fixed, otherwise from the start.
            long spaced = Math.Max(0, count - Math.Max(common, 0) - 1);
            long step = spaced == 0 ? scale.Step : Math.Min(scale.Step, (scale.Limit - least) / spaced);
            if (step == 0 || above > (isWide ? int.MaxValue : 0x400))
            {
                continue;
            }

            if (step != scale.Step)
            {
                notes.Add("6.2: level " + level + " uses the step " + step.ToString("X") + ", the largest that fits its " + count + " weights");
            }

            _isWide[level] = isWide;
            var values = new uint[count];
            for (int i = 0; i < count; i++)
            {
                values[i] = i < common ? 1 + (uint)(i * (long)(fixedValue - 1) / common) : least + (uint)((i - Math.Max(common, 0)) * step);
            }

            return values;
        }

        throw new ConfigurationFailure("6.2: the " + (count + above) + " weights of level " + level + " do not fit in " + (width == 0 ? 32 : width) + " bits");
    }

    /// <summary>Section 6.3: the base's values where the order is the same, new ones between them.</summary>
    private static uint[]? NumberFromBase(
        int level, List<string> defining, List<(string Defining, uint Value)> given, Scale scale, List<string> notes)
    {
        var places = new Dictionary<(string, int), int>();
        var uses = new Dictionary<string, int>();
        for (int i = 0; i < given.Count; i++)
        {
            places.Add((given[i].Defining, NextUse(uses, given[i].Defining)), i);
        }

        uses.Clear();
        var inBase = new int[defining.Count];
        for (int i = 0; i < inBase.Length; i++)
        {
            inBase[i] = places.GetValueOrDefault((defining[i], NextUse(uses, defining[i])), -1);
        }

        var kept = CommonOrder.Longest(inBase);
        var values = new uint[defining.Count];
        int next = 0;
        uint low = 0;
        for (int k = 0; k <= kept.Count; k++)
        {
            int end = k < kept.Count ? kept[k] : defining.Count;
            int between = end - next;
            ulong high = k < kept.Count ? given[inBase[end]].Value : Math.Min(scale.Limit + 1UL, low + ((ulong)(between + 1) * scale.Step));
            if (high - low <= (ulong)between)
            {
                notes.Add("level " + level + " has no room between two weights of the base and is numbered as if it had none");
                return null;
            }

            for (int i = 0; i < between; i++)
            {
                values[next + i] = (uint)(low + ((high - low) * (ulong)(i + 1) / (ulong)(between + 1)));
            }

            if (k < kept.Count)
            {
                values[end] = low = (uint)high;
                next = end + 1;
            }
        }

        return values;
    }

    private static int NextUse(Dictionary<string, int> uses, string defining)
    {
        int use = uses.GetValueOrDefault(defining);
        uses[defining] = use + 1;
        return use;
    }

    /// <summary>The START, the STEP and the greatest value of a level at one width.</summary>
    private readonly record struct Scale(uint Start, uint Step, uint Limit);
}

/// <summary>What two orders of the same things have in common.</summary>
internal static class CommonOrder
{
    /// <summary>
    /// The indexes of the longest ascending subsequence of positions, leaving out negative ones;
    /// among the longest, the one whose positions, read in order, are least.
    /// </summary>
    public static List<int> Longest(IReadOnlyList<int> positions)
    {
        // From the back: the longest chain that starts at each index. best[k] is the greatest
        // position that starts a chain of k + 1, and those fall as k grows.
        var chain = new int[positions.Count];
        var best = new List<int>();
        for (int i = positions.Count - 1; i >= 0; i--)
        {
            if (positions[i] < 0)
            {
                continue;
            }

            int low = 0;
            int high = best.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (best[middle] > positions[i])
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            if (low == best.Count)
            {
                best.Add(positions[i]);
            }
            else
            {
                best[low] = positions[i];
            }

            chain[i] = low + 1;
        }

        var byChain = new List<int>?[best.Count + 1];
        for (int i = 0; i < chain.Length; i++)
        {
            if (chain[i] != 0)
            {
                (byChain[chain[i]] ??= new List<int>()).Add(i);
            }
        }

        // Of the starts of equally long chains, a later one has a lesser position.
        var kept = new List<int>();
        int last = -1;
        for (int length = best.Count; length > 0; length--)
        {
            var starts = byChain[length]!;
            for (int i = starts.Count - 1; i >= 0; i--)
            {
                if (last < 0 || (starts[i] > last && positions[starts[i]] > positions[last]))
                {
                    last = starts[i];
                    break;
                }
            }

            kept.Add(last);
        }

        return kept;
    }
}
