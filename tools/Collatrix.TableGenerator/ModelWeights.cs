// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace Collatrix.TableGenerator;

/// <summary>The values the generator gives to a model's weight variables (generator SPEC.md section 6).</summary>
internal sealed class ModelWeights
{
    public const uint UnmappedBase = 0xFBC00000;

    /// <summary>Where the primaries start that lie above every implicit weight.</summary>
    private const uint AboveUnmapped = 0xFC000000;

    private static readonly uint[] Starts = { 0, 0x00100000, 0x10, 4 };
    private static readonly uint[] Steps = { 0, 0x100, 0x10, 4 };

    private readonly Dictionary<Atom, uint> _primaries = new();
    private readonly uint[]?[] _lower = new uint[4][];

    /// <summary>For each level, the defining strings in weight order with their values.</summary>
    private readonly List<(string Defining, uint Value)>[] _given = { new(), new(), new(), new() };

    /// <summary>The greatest primary below the unmapped base.</summary>
    public uint LargestPrimary { get; private set; }

    public uint Primary(Atom atom) => _primaries[atom];

    public uint Lower(int level, int variable) => _lower[level]![variable];

    public int CountOf(int level) => _given[level].Count;

    /// <param name="model">The model whose variables get values.</param>
    /// <param name="hostOrder">The place of each defining string in the host's order.</param>
    /// <param name="relativeTo">The weights of the base configuration, if there is one.</param>
    /// <param name="conflicts">Receives the probes whose facts contradict one another.</param>
    /// <param name="notes">Receives what section 6 says the report lists.</param>
    public static ModelWeights Assign(
        Model model,
        IReadOnlyDictionary<string, int> hostOrder,
        ModelWeights? relativeTo,
        List<string> conflicts,
        List<string> notes)
    {
        var weights = new ModelWeights();
        int below = model.Atoms.Count - model.AtomsAbove;
        var primaries = weights.Number(1, model.Atoms.GetRange(0, below).ConvertAll(atom => atom.Defining), relativeTo, UnmappedBase, notes);
        for (int i = 0; i < model.Atoms.Count; i++)
        {
            weights._primaries.Add(model.Atoms[i], i < below ? primaries[i] : AboveUnmapped + ((uint)(i - below) * Steps[1]));
            weights.LargestPrimary = Math.Max(weights.LargestPrimary, i < below ? primaries[i] : 0);
        }

        for (int level = 2; level <= 3; level++)
        {
            var variables = model.Variables[level]!;
            var arranged = variables.Arrange(hostOrder, conflicts);
            uint[] values = weights.Number(level, arranged.ConvertAll(variables.DefiningOf), relativeTo, uint.MaxValue, notes);
            uint[] byVariable = new uint[variables.Count];
            for (int i = 0; i < arranged.Count; i++)
            {
                byVariable[arranged[i]] = values[i];
            }

            for (int variable = 0; variable < byVariable.Length; variable++)
            {
                byVariable[variable] = byVariable[variables.Find(variable)];
            }

            weights._lower[level] = byVariable;
        }

        return weights;
    }

    private uint[] Number(int level, List<string> defining, ModelWeights? relativeTo, uint limit, List<string> notes)
    {
        uint[] values = (relativeTo is null ? null : NumberFromBase(level, defining, relativeTo._given[level], limit, notes))
            ?? NumberAlone(level, defining.Count, limit, notes);
        for (int i = 0; i < values.Length; i++)
        {
            _given[level].Add((defining[i], values[i]));
        }

        return values;
    }

    /// <summary>Section 6.2: evenly spaced values.</summary>
    private static uint[] NumberAlone(int level, int count, uint limit, List<string> notes)
    {
        uint step = Steps[level];
        ulong room = limit - Starts[level];
        if (count > 0 && (ulong)(count - 1) * step >= room)
        {
            step = (uint)((room - 1) / (ulong)(count - 1));
            notes.Add("level " + level + " uses the step " + step.ToString("X") + ", the largest that fits its " + count + " weights");
            if (step == 0)
            {
                throw new ConfigurationFailure("level " + level + " has too many weights for 32 bits");
            }
        }

        var values = new uint[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = Starts[level] + ((uint)i * step);
        }

        return values;
    }

    /// <summary>Section 6.3: the base's values where the order is the same, new ones between them.</summary>
    private static uint[]? NumberFromBase(
        int level, List<string> defining, List<(string Defining, uint Value)> given, uint limit, List<string> notes)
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
            ulong high = k < kept.Count ? given[inBase[end]].Value : Math.Min(limit, low + ((ulong)(between + 1) * Steps[level]));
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
