// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Collatrix.TableGenerator;

/// <summary>A question to the host: the relation of one string to another.</summary>
internal sealed class Probe
{
    public readonly string First;
    public readonly string Second;
    public Relation Answer;

    public Probe(string first, string second)
    {
        First = first;
        Second = second;
    }
}

/// <summary>A string in the order the host gives, with the relation of the one before to it.</summary>
internal readonly record struct Ranked(string Text, Relation FromPrevious);

/// <summary>
/// The host as the generator sees it: several adapter processes that share out the requests.
/// Which process answers which request changes nothing, as answers go back by position.
/// </summary>
internal sealed class Host : IDisposable
{
    private const int FewProbes = 64;

    private readonly IReadOnlyList<string> _command;
    private readonly AdapterProcess?[] _processes;
    private string? _opened;

    public Host(IReadOnlyList<string> command, int processes)
    {
        _command = command;
        _processes = new AdapterProcess?[processes];
    }

    public string ReadIdentity()
    {
        string identity = Process(0).Request("identity");
        return identity.Length != 0 && identity.IndexOf('#') < 0
            ? identity
            : throw new ConfigurationFailure("the adapter's identity is empty or has a #");
    }

    /// <summary>Creates the collator of a configuration in every process.</summary>
    public void Open(string tag, string settings)
    {
        _opened = "open " + tag + " ; " + settings;
        foreach (var process in _processes)
        {
            process?.Request(_opened);
        }
    }

    public void Answer(string levels, ReadOnlySpan<Probe> probes)
    {
        if (probes.Length == 0)
        {
            return;
        }

        var work = probes.ToArray();
        var failed = new bool[work.Length];
        int parts = work.Length <= FewProbes ? 1 : _processes.Length;
        ForEachPart(parts, part =>
        {
            int from = (int)((long)work.Length * part / parts);
            int to = (int)((long)work.Length * (part + 1) / parts);
            AnswerPart(Process(part), levels, work, failed, from, to);
        });

        // Section 2.4: an error is tried once more, then it ends the configuration.
        for (int i = 0; i < work.Length; i++)
        {
            if (failed[i])
            {
                failed[i] = false;
                AnswerPart(Process(0), levels, work, failed, i, i + 1);
                if (failed[i])
                {
                    throw new ConfigurationFailure("the adapter answered a probe with an error twice: "
                        + CodePointText.Hex(work[i].First) + " ; " + CodePointText.Hex(work[i].Second));
                }
            }
        }
    }

    /// <summary>Sorts each list of strings; a run of equal strings comes back in code point order.</summary>
    public Ranked[][] Sort(string levels, IReadOnlyList<string[]> lists)
    {
        var sorted = new Ranked[lists.Count][];
        long total = 0;
        foreach (string[] list in lists)
        {
            total += list.Length;
        }

        int parts = Math.Min(lists.Count, _processes.Length);
        var ends = new int[parts + 1];
        long sum = 0;
        int part = 0;
        for (int i = 0; i < lists.Count; i++)
        {
            sum += lists[i].Length;
            while (part < parts - 1 && sum * parts >= total * (part + 1))
            {
                ends[++part] = i + 1;
            }
        }

        while (part < parts)
        {
            ends[++part] = lists.Count;
        }

        ForEachPart(parts, index =>
        {
            for (int i = ends[index]; i < ends[index + 1]; i++)
            {
                sorted[i] = SortOne(Process(index), levels, lists[i], out string error)
                    ?? SortOne(Process(index), levels, lists[i], out error)
                    ?? throw new ConfigurationFailure("the adapter answered a sort of " + lists[i].Length + " strings twice with: " + error);
            }
        });
        return sorted;
    }

    /// <summary>Ends every process, so that the next configuration starts with new ones.</summary>
    public void Dispose()
    {
        for (int i = 0; i < _processes.Length; i++)
        {
            _processes[i]?.Dispose();
            _processes[i] = null;
        }
    }

    private AdapterProcess Process(int index)
    {
        if (_processes[index] is { } running)
        {
            return running;
        }

        var process = new AdapterProcess(_command);
        _processes[index] = process;
        if (_opened is not null)
        {
            process.Request(_opened);
        }

        return process;
    }

    private static void ForEachPart(int parts, Action<int> work)
    {
        if (parts == 1)
        {
            work(0);
            return;
        }

        var tasks = new Task[parts];
        for (int i = 0; i < parts; i++)
        {
            int part = i;
            tasks[i] = Task.Factory.StartNew(() => work(part), TaskCreationOptions.LongRunning);
        }

        WaitFor(tasks);
    }

    private static void WaitFor(params Task[] tasks)
    {
        try
        {
            Task.WaitAll(tasks);
        }
        catch (AggregateException faults)
        {
            foreach (var fault in faults.Flatten().InnerExceptions)
            {
                if (fault is ConfigurationFailure failure)
                {
                    throw new ConfigurationFailure(failure.Message);
                }
            }

            throw;
        }
    }

    /// <summary>Writes and reads at the same time when the requests may not fit in the pipes.</summary>
    private static void Exchange(AdapterProcess process, LineBuffer requests, Action read)
    {
        if (requests.Length <= 4096)
        {
            process.Write(requests.Written);
            read();
            return;
        }

        var writing = Task.Factory.StartNew(() => process.Write(requests.Written), TaskCreationOptions.LongRunning);
        read();
        WaitFor(writing);
    }

    private static void AnswerPart(AdapterProcess process, string levels, Probe[] probes, bool[] failed, int from, int to)
    {
        var requests = new LineBuffer();
        for (int i = from; i < to; i++)
        {
            requests.Append("rel ");
            requests.Append(levels);
            requests.Append(' ');
            requests.AppendPair(probes[i].First, probes[i].Second);
            requests.Append('\n');
        }

        Exchange(process, requests, () =>
        {
            for (int i = from; i < to; i++)
            {
                var answer = process.ReadLine();
                if (answer.StartsWith("error"u8))
                {
                    failed[i] = true;
                }
                else if (!answer.StartsWith("ok "u8) || !Relation.TryParse(answer.Slice(3), out probes[i].Answer))
                {
                    throw Malformed(answer);
                }
            }
        });
    }

    /// <summary>Sorts one list, or returns null when the adapter answers with an error.</summary>
    private static Ranked[]? SortOne(AdapterProcess process, string levels, string[] strings, out string error)
    {
        var requests = new LineBuffer();
        requests.Append("sort " + levels + " ");
        requests.Append(strings.Length);
        requests.Append('\n');
        foreach (string text in strings)
        {
            requests.AppendHex(text);
            requests.Append('\n');
        }

        Ranked[]? sorted = null;
        string message = "";
        Exchange(process, requests, () =>
        {
            var answer = process.ReadLine();
            if (answer.StartsWith("error"u8))
            {
                message = System.Text.Encoding.UTF8.GetString(answer);
                return;
            }

            if (!answer.SequenceEqual("ok"u8))
            {
                throw Malformed(answer);
            }

            sorted = new Ranked[strings.Length];
            var seen = new bool[strings.Length];
            for (int i = 0; i < sorted.Length; i++)
            {
                answer = process.ReadLine();
                int space = answer.IndexOf((byte)' ');
                var relation = Relation.Equal;
                if (space <= 0
                    || !int.TryParse(answer.Slice(0, space), out int index) || index < 0 || index >= strings.Length || seen[index]
                    || (i == 0 ? !answer.Slice(space + 1).SequenceEqual("*"u8) : !Relation.TryParse(answer.Slice(space + 1), out relation))
                    || relation.Sign > 0)
                {
                    throw Malformed(answer);
                }

                seen[index] = true;
                sorted[i] = new Ranked(strings[index], relation);
            }
        });

        error = message;
        if (sorted is not null)
        {
            OrderEqualRuns(sorted);
        }

        return sorted;
    }

    private static void OrderEqualRuns(Ranked[] sorted)
    {
        for (int start = 0; start < sorted.Length;)
        {
            int end = start + 1;
            while (end < sorted.Length && sorted[end].FromPrevious == Relation.Equal)
            {
                end++;
            }

            if (end - start > 1)
            {
                var first = sorted[start].FromPrevious;
                Array.Sort(sorted, start, end - start, Comparer<Ranked>.Create((x, y) => CodePointText.Compare(x.Text, y.Text)));
                for (int i = start; i < end; i++)
                {
                    sorted[i] = new Ranked(sorted[i].Text, i == start ? first : Relation.Equal);
                }
            }

            start = end;
        }
    }

    private static ConfigurationFailure Malformed(ReadOnlySpan<byte> answer) =>
        new("the adapter sent a malformed line: \"" + System.Text.Encoding.UTF8.GetString(answer) + "\"");
}
