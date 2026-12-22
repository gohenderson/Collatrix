// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Collatrix.TableGenerator;

/// <summary>The weight variables of one level and the order facts between them (section 5.6).</summary>
internal sealed class WeightVariables
{
    private readonly List<string> _created = new();
    private readonly List<string> _defining = new();
    private readonly List<int> _same = new();
    private readonly List<(int Low, int High, string First, string Second)> _facts = new();

    public int Create(string defining)
    {
        _created.Add(defining);
        _defining.Add(defining);
        _same.Add(_same.Count);
        return _same.Count - 1;
    }

    /// <summary>Forgets every fact, so that they can be read again from a model that has changed.</summary>
    public void Forget()
    {
        _facts.Clear();
        for (int i = 0; i < _same.Count; i++)
        {
            _same[i] = i;
            _defining[i] = _created[i];
        }
    }

    /// <summary>The variable that stands for all that were found equal to this one.</summary>
    public int Find(int variable)
    {
        while (_same[variable] != variable)
        {
            _same[variable] = _same[_same[variable]];
            variable = _same[variable];
        }

        return variable;
    }

    /// <summary>Makes two variables one; the lesser defining string stays.</summary>
    public void Join(int first, int second)
    {
        first = Find(first);
        second = Find(second);
        if (first != second)
        {
            int kept = Math.Min(first, second);
            string defining = CodePointText.Compare(_defining[first], _defining[second]) <= 0 ? _defining[first] : _defining[second];
            _same[Math.Max(first, second)] = kept;
            _defining[kept] = defining;
        }
    }

    public string DefiningOf(int variable) => _defining[Find(variable)];

    public void AddFact(int first, int second, int sign, IReadOnlyList<Unit> left, IReadOnlyList<Unit> right)
    {
        string one = string.Concat(Texts(left));
        string other = string.Concat(Texts(right));
        _facts.Add(sign < 0 ? (first, second, one, other) : (second, first, other, one));
    }

    /// <summary>
    /// Section 6.1: the variables by rank, the length of the longest chain of facts that ends at each.
    /// Variables of one rank share a value. Facts that contradict others are left out first, and the
    /// variables that no fact orders against the common one join it before ranks are counted.
    /// </summary>
    /// <param name="common">The common variable of the level, or -1 while there is none.</param>
    /// <param name="hostOrder">The place of each defining string in the host's order.</param>
    /// <param name="conflicts">Receives the probes of facts that contradict one another.</param>
    public WeightOrder Arrange(int common, IReadOnlyDictionary<string, int> hostOrder, List<string> conflicts)
    {
        var arranged = Sort(hostOrder, conflicts);
        if (arranged.Count == 0)
        {
            return new WeightOrder(new List<string>(), Array.Empty<int>(), -1);
        }

        var (lower, higher) = Neighbours(arranged);
        var stands = new int[_same.Count];
        foreach (int variable in arranged)
        {
            stands[variable] = variable;
        }

        if (common >= 0)
        {
            // One that joins brings its facts: what lies below or above it now lies below or above the common one.
            int joined = Find(common);
            var below = new HashSet<int>();
            var above = new HashSet<int>();
            Reach(lower, joined, below);
            Reach(higher, joined, above);
            // In the order of the facts, ties broken by the host's order of the defining strings and then
            // their code points (see Sort): nothing joins before a variable that a fact puts below it.
            foreach (int variable in arranged)
            {
                if (variable != joined && !below.Contains(variable) && !above.Contains(variable))
                {
                    stands[variable] = joined;
                    Reach(lower, variable, below);
                    Reach(higher, variable, above);
                }
            }
        }

        // Ranks over the joined variables, in an order in which every fact goes upwards.
        var into = new Dictionary<int, List<int>>();
        var waiting = new Dictionary<int, int>();
        foreach (int variable in arranged)
        {
            waiting.TryAdd(stands[variable], 0);
        }

        foreach (var (high, lows) in lower)
        {
            foreach (int low in lows)
            {
                int from = stands[low];
                int to = stands[high];
                if (!into.TryGetValue(from, out var next))
                {
                    into.Add(from, next = new List<int>());
                }

                next.Add(to);
                waiting[to]++;
            }
        }

        var rank = new int[_same.Count];
        var ready = new Queue<int>(arranged.Where(variable => stands[variable] == variable && waiting[variable] == 0));
        while (ready.TryDequeue(out int at))
        {
            foreach (int next in into.GetValueOrDefault(at) ?? new List<int>())
            {
                rank[next] = Math.Max(rank[next], rank[at] + 1);
                if (--waiting[next] == 0)
                {
                    ready.Enqueue(next);
                }
            }
        }

        var places = new int[_same.Count];
        for (int variable = 0; variable < places.Length; variable++)
        {
            places[variable] = rank[stands[Find(variable)]];
        }

        var defining = new string?[arranged.Max(variable => places[variable]) + 1];
        foreach (int variable in arranged)
        {
            ref string? kept = ref defining[places[variable]];
            kept = kept is null || CodePointText.Compare(_defining[variable], kept) < 0 ? _defining[variable] : kept;
        }

        return new WeightOrder(defining.ToList()!, places, common < 0 ? -1 : places[common]);
    }

    private static void Reach(Dictionary<int, List<int>> next, int from, HashSet<int> reached)
    {
        var waiting = new Stack<int>();
        waiting.Push(from);
        while (waiting.TryPop(out int at))
        {
            foreach (int other in next.GetValueOrDefault(at) ?? new List<int>())
            {
                if (reached.Add(other))
                {
                    waiting.Push(other);
                }
            }
        }
    }

    /// <summary>The variables that facts put below and above each, but for facts that the order had to break.</summary>
    private (Dictionary<int, List<int>> Lower, Dictionary<int, List<int>> Higher) Neighbours(List<int> arranged)
    {
        var places = new int[_same.Count];
        for (int i = 0; i < arranged.Count; i++)
        {
            places[arranged[i]] = i;
        }

        var lower = new Dictionary<int, List<int>>();
        var higher = new Dictionary<int, List<int>>();
        var seen = new HashSet<(int, int)>();
        foreach (var fact in _facts)
        {
            int low = Find(fact.Low);
            int high = Find(fact.High);
            if (places[low] < places[high] && seen.Add((low, high)))
            {
                Add(lower, high, low);
                Add(higher, low, high);
            }
        }

        return (lower, higher);

        static void Add(Dictionary<int, List<int>> next, int from, int to)
        {
            if (!next.TryGetValue(from, out var others))
            {
                next.Add(from, others = new List<int>());
            }

            others.Add(to);
        }
    }

    /// <summary>A topological order of the facts, with the conflicts among them.</summary>
    private List<int> Sort(IReadOnlyDictionary<string, int> hostOrder, List<string> conflicts)
    {
        var following = new Dictionary<int, List<int>>();
        var waitingFor = new Dictionary<int, int>();
        var seen = new HashSet<(int, int)>();
        foreach (var fact in _facts)
        {
            int low = Find(fact.Low);
            int high = Find(fact.High);
            if (low == high)
            {
                conflicts.Add(CodePointText.Hex(fact.First) + " ; " + CodePointText.Hex(fact.Second));
            }
            else if (seen.Add((low, high)))
            {
                if (!following.TryGetValue(low, out var highs))
                {
                    following.Add(low, highs = new List<int>());
                }

                highs.Add(high);
                waitingFor[high] = waitingFor.GetValueOrDefault(high) + 1;
            }
        }

        var order = Comparer<int>.Create((x, y) =>
        {
            int byHost = hostOrder.GetValueOrDefault(_defining[x], int.MaxValue).CompareTo(hostOrder.GetValueOrDefault(_defining[y], int.MaxValue));
            int byText = byHost != 0 ? byHost : CodePointText.Compare(_defining[x], _defining[y]);
            return byText != 0 ? byText : x.CompareTo(y);
        });
        var ready = new PriorityQueue<int, int>(order);
        var left = new SortedSet<int>(order);
        for (int variable = 0; variable < _same.Count; variable++)
        {
            if (Find(variable) != variable)
            {
                continue;
            }

            if (waitingFor.ContainsKey(variable))
            {
                left.Add(variable);
            }
            else
            {
                ready.Enqueue(variable, variable);
            }
        }

        var arranged = new List<int>();
        while (ready.Count != 0 || left.Count != 0)
        {
            if (ready.Count == 0)
            {
                // Only a cycle leaves nothing ready. It is reported, and broken at its first member.
                int broken = left.Min;
                foreach (var fact in _facts)
                {
                    if (Find(fact.High) == broken && left.Contains(Find(fact.Low)))
                    {
                        conflicts.Add(CodePointText.Hex(fact.First) + " ; " + CodePointText.Hex(fact.Second));
                    }
                }

                left.Remove(broken);
                ready.Enqueue(broken, broken);
            }

            int next = ready.Dequeue();
            arranged.Add(next);
            if (following.TryGetValue(next, out var highs))
            {
                foreach (int high in highs)
                {
                    if (--waitingFor[high] == 0 && left.Remove(high))
                    {
                        ready.Enqueue(high, high);
                    }
                }
            }
        }

        return arranged;
    }

    private static IEnumerable<string> Texts(IReadOnlyList<Unit> units)
    {
        foreach (var unit in units)
        {
            yield return unit.Text;
        }
    }
}

/// <summary>The variables of a level as weights in ascending order (section 6.1).</summary>
/// <param name="Defining">The defining string of each weight.</param>
/// <param name="Places">For each variable, the place of its weight in the order.</param>
/// <param name="Common">The place of the common weight, or -1.</param>
internal sealed record WeightOrder(List<string> Defining, int[] Places, int Common);
