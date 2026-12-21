// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace Collatrix.TableGenerator;

/// <summary>
/// The probes of one configuration under one group of host settings: answered from the log where
/// it has them and by the host otherwise, and logged in the order they were made.
/// </summary>
internal sealed class ProbeSession : IDisposable
{
    private const int BatchSize = 1 << 16;

    private readonly Host? _host;
    private readonly ProbeLog _log;

    public ProbeSession(Host? host, string logPath, string levels)
    {
        _host = host;
        _log = new ProbeLog(logPath);
        LogPath = logPath;
        Levels = levels;
    }

    public string LogPath { get; }

    /// <summary>The highest level examined: "3", "4" or "I".</summary>
    public string Levels { get; }

    public long Count => _log.Answered + _log.Written;

    /// <summary>The probes that the host itself answered in this run.</summary>
    public long Live => _log.Written;

    private Host LiveHost => _host ?? throw new ConfigurationFailure("the probe log does not go on, and no adapter was given");

    public Relation Ask(string first, string second)
    {
        var probe = new Probe(first, second);
        Ask(new[] { probe });
        return probe.Answer;
    }

    public void Ask(Probe[] probes)
    {
        for (int start = 0; start < probes.Length; start += BatchSize)
        {
            var batch = probes.AsSpan(start, Math.Min(BatchSize, probes.Length - start));
            int known = 0;
            while (known < batch.Length && _log.TryAnswer(Levels, batch[known]))
            {
                known++;
            }

            if (known < batch.Length)
            {
                var rest = batch.Slice(known);
                LiveHost.Answer(Levels, rest);
                foreach (var probe in rest)
                {
                    _log.Write(Levels, probe.First, probe.Second, probe.Answer);
                }
            }
        }
    }

    public Ranked[] Sort(string[] strings) => Sort(new[] { strings })[0];

    public Ranked[][] Sort(IReadOnlyList<string[]> lists)
    {
        var sorted = new Ranked[lists.Count][];
        int known = 0;
        while (known < lists.Count && _log.TrySort(Levels, lists[known], out sorted[known]))
        {
            known++;
        }

        if (known < lists.Count)
        {
            var rest = new List<string[]>();
            for (int i = known; i < lists.Count; i++)
            {
                rest.Add(lists[i]);
            }

            var answers = LiveHost.Sort(Levels, rest);
            for (int i = 0; i < answers.Length; i++)
            {
                sorted[known + i] = answers[i];
                _log.Write(Levels, answers[i]);
            }
        }

        return sorted;
    }

    /// <summary>
    /// Runs many searches side by side. Each yields the probe it needs next and reads its answer when
    /// it goes on; one probe of each makes a batch. The order of the batch is the order of the
    /// searches, so nothing depends on timing.
    /// </summary>
    public void RunTogether(IEnumerable<IEnumerable<Probe>> searches)
    {
        var running = new List<IEnumerator<Probe>>();
        foreach (var search in searches)
        {
            running.Add(search.GetEnumerator());
        }

        var probes = new List<Probe>();
        while (running.Count != 0)
        {
            probes.Clear();
            int kept = 0;
            for (int i = 0; i < running.Count; i++)
            {
                var search = running[i];
                if (search.MoveNext())
                {
                    probes.Add(search.Current);
                    running[kept++] = search;
                }
            }

            running.RemoveRange(kept, running.Count - kept);
            Ask(probes.ToArray());
        }
    }

    public void Flush() => _log.Flush();

    public void Dispose() => _log.Dispose();
}
