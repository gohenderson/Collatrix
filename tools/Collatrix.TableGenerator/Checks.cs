// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Collatrix.TableGenerator;

/// <summary>A pair on which the host and the engine with the generated table differ.</summary>
internal sealed record Disagreement(string First, string Second, Relation Host, Relation Engine);

/// <summary>What one check found: how many disagreements, and the first of them.</summary>
internal sealed class CheckResult
{
    public const int Shown = 100;

    public CheckResult(string name)
    {
        Name = name;
    }

    public string Name { get; }

    public long Pairs { get; set; }

    public long Count { get; private set; }

    public List<Disagreement> First { get; } = new();

    public void Add(Disagreement disagreement)
    {
        Count++;
        if (First.Count < Shown)
        {
            First.Add(disagreement);
        }
    }
}

/// <summary>The checks of generator SPEC.md section 9 that need no host.</summary>
internal static class Checks
{
    private const int Batch = 1 << 16;

    /// <summary>Section 9.1.</summary>
    public static CheckResult AgainstOracle(string name, CollationTable table, Oracle oracle)
    {
        var order = new EngineOrder(table, oracle.Decomposition, oracle.IsShifted, oracle.Levels);
        var result = new CheckResult(name) { Pairs = Math.Max(0, oracle.Lines.Length - 1) };
        var answers = new Relation[Batch];
        for (int from = 1; from < oracle.Lines.Length; from += Batch)
        {
            int count = Math.Min(Batch, oracle.Lines.Length - from);
            Parallel.For(0, count, i => answers[i] = order.Relate(oracle.Lines[from + i - 1].Text, oracle.Lines[from + i].Text));
            for (int i = 0; i < count; i++)
            {
                if (answers[i] != oracle.Lines[from + i].FromPrevious)
                {
                    result.Add(new Disagreement(
                        oracle.Lines[from + i - 1].Text, oracle.Lines[from + i].Text, oracle.Lines[from + i].FromPrevious, answers[i]));
                }
            }
        }

        return result;
    }

    /// <summary>Section 9.2: every logged probe answered by the engine.</summary>
    public static CheckResult AgainstProbes(string name, CollationTable table, Decomposition decomposition, bool isShifted, string levels, string logPath)
    {
        var order = new EngineOrder(table, decomposition, isShifted, levels);
        var result = new CheckResult(name);
        var lines = new byte[Batch][];
        var found = new Disagreement?[Batch];
        using var reader = new LogReader(logPath);
        for (int count = Batch; count == Batch;)
        {
            count = 0;
            while (count < Batch && reader.Next() is { } line)
            {
                lines[count++] = line;
            }

            Parallel.For(0, count, i =>
            {
                var (first, second, answer) = LogReader.Parse(lines[i], logPath);
                var engine = order.Relate(first, second);
                found[i] = engine == answer ? null : new Disagreement(first, second, answer, engine);
            });
            result.Pairs += count;
            for (int i = 0; i < count; i++)
            {
                if (found[i] is { } disagreement)
                {
                    result.Add(disagreement);
                }
            }
        }

        return result;
    }

    /// <summary>Every n-th logged probe, for asking the host again.</summary>
    public static List<Probe> Sample(string logPath, int every)
    {
        var sample = new List<Probe>();
        using var reader = new LogReader(logPath);
        for (long number = 0; reader.Next() is { } line; number++)
        {
            if (number % every == 0)
            {
                var (first, second, answer) = LogReader.Parse(line, logPath);
                sample.Add(new Probe(first, second) { Answer = answer });
            }
        }

        return sample;
    }

    private sealed class LogReader : IDisposable
    {
        private readonly FileStream _file;
        private readonly byte[] _buffer = new byte[1 << 16];
        private int _at;
        private int _end;

        public LogReader(string path)
        {
            _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1);
        }

        public byte[]? Next()
        {
            byte[] start = Array.Empty<byte>();
            while (true)
            {
                if (_at == _end)
                {
                    _at = 0;
                    _end = _file.Read(_buffer, 0, _buffer.Length);
                    if (_end == 0)
                    {
                        return null;
                    }
                }

                int feed = _buffer.AsSpan(_at, _end - _at).IndexOf((byte)'\n');
                int length = feed < 0 ? _end - _at : feed;
                byte[] line = new byte[start.Length + length];
                start.CopyTo(line, 0);
                _buffer.AsSpan(_at, length).CopyTo(line.AsSpan(start.Length));
                _at += length + (feed < 0 ? 0 : 1);
                if (feed >= 0)
                {
                    return line;
                }

                start = line;
            }
        }

        public static (string First, string Second, Relation Answer) Parse(byte[] line, string path)
        {
            if (!ProbeLog.SplitLine(line, out var answer, out var rest) || rest.Length < 2
                || !ProbeLog.SplitPair(rest.Slice(2), out string first, out string second))
            {
                throw new InputFault(path, 0, "malformed line: " + System.Text.Encoding.UTF8.GetString(line));
            }

            return (first, second, answer);
        }

        public void Dispose() => _file.Dispose();
    }
}
