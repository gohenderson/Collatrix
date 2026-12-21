// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.IO;

namespace Collatrix.TableGenerator;

/// <summary>
/// The log of a configuration's probes (generator SPEC.md section 11.3), which is also the cache. A
/// run asks the same questions in the same order as the run before it, so the old log is read
/// along from the start; from the first question it does not answer, it is cut off there and
/// written on.
/// </summary>
internal sealed class ProbeLog : IDisposable
{
    private readonly FileStream _file;
    private readonly byte[] _buffer = new byte[1 << 16];
    private readonly LineBuffer _pending = new();
    private readonly LineBuffer _expected = new();
    private byte[] _line = new byte[1 << 10];
    private int _at;
    private int _end;
    private long _bufferStart;
    private bool _isWriting;

    public ProbeLog(string path)
    {
        _file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1);
    }

    /// <summary>The number of answers taken from the log.</summary>
    public long Answered { get; private set; }

    public long Written { get; private set; }

    private long Position => _bufferStart + _at;

    /// <summary>Looks a probe up. After the first that is not found, nothing is.</summary>
    public bool TryAnswer(string levels, Probe probe)
    {
        if (_isWriting)
        {
            return false;
        }

        long start = Position;
        if (ReadLine(out var line) && SplitLine(line, out probe.Answer, out var rest))
        {
            _expected.Clear();
            _expected.Append(levels);
            _expected.Append(' ');
            _expected.AppendPair(probe.First, probe.Second);
            if (rest.SequenceEqual(_expected.Written))
            {
                Answered++;
                return true;
            }
        }

        StartWriting(start);
        return false;
    }

    /// <summary>Puts a sorted list back together from its neighbouring pairs.</summary>
    public bool TrySort(string levels, string[] strings, out Ranked[] sorted)
    {
        sorted = Array.Empty<Ranked>();
        if (_isWriting)
        {
            return false;
        }

        long start = Position;
        var left = new System.Collections.Generic.HashSet<string>(strings);
        var found = new Ranked[strings.Length];
        _expected.Clear();
        _expected.Append(levels);
        _expected.Append(' ');
        for (int i = 1; i < strings.Length; i++)
        {
            if (!ReadLine(out var line) || !SplitLine(line, out var relation, out var rest) || !rest.StartsWith(_expected.Written)
                || !SplitPair(rest.Slice(_expected.Length), out string first, out string second)
                || (i == 1 ? !left.Remove(first) : first != found[i - 1].Text)
                || !left.Remove(second))
            {
                StartWriting(start);
                return false;
            }

            if (i == 1)
            {
                found[0] = new Ranked(first, Relation.Equal);
            }

            found[i] = new Ranked(second, relation);
        }

        if (strings.Length == 1)
        {
            found[0] = new Ranked(strings[0], Relation.Equal);
        }

        Answered += Math.Max(0, strings.Length - 1);
        sorted = found;
        return true;
    }

    public void Write(string levels, string first, string second, Relation answer)
    {
        Written++;
        _pending.Append(answer.ToString());
        _pending.Append(' ');
        _pending.Append(levels);
        _pending.Append(' ');
        _pending.AppendPair(first, second);
        _pending.Append('\n');
        if (_pending.Length > 1 << 16)
        {
            Flush();
        }
    }

    public void Write(string levels, Ranked[] sorted)
    {
        for (int i = 1; i < sorted.Length; i++)
        {
            Write(levels, sorted[i - 1].Text, sorted[i].Text, sorted[i].FromPrevious);
        }
    }

    public void Flush()
    {
        _file.Write(_pending.Written);
        _pending.Clear();
    }

    /// <summary>Ends the log after the last probe, dropping lines of an older run that go on.</summary>
    public void Dispose()
    {
        if (!_file.CanWrite)
        {
            return;
        }

        if (!_isWriting)
        {
            StartWriting(Position);
        }

        Flush();
        _file.Dispose();
    }

    /// <summary>Splits a log line into the relation and what follows it.</summary>
    public static bool SplitLine(ReadOnlySpan<byte> line, out Relation relation, out ReadOnlySpan<byte> rest)
    {
        int space = line.IndexOf((byte)' ');
        rest = space < 0 ? default : line.Slice(space + 1);
        relation = Relation.Equal;
        return space > 0 && Relation.TryParse(line.Slice(0, space), out relation);
    }

    public static bool SplitPair(ReadOnlySpan<byte> pair, out string first, out string second)
    {
        first = second = "";
        int middle = pair.IndexOf(" ; "u8);
        return middle > 0
            && CodePointText.TryParse(pair.Slice(0, middle), out first)
            && CodePointText.TryParse(pair.Slice(middle + 3), out second);
    }

    private void StartWriting(long position)
    {
        _isWriting = true;
        _file.SetLength(position);
        _file.Position = position;
    }

    /// <summary>Reads a whole line; the last one may have been cut short and then does not count.</summary>
    private bool ReadLine(out ReadOnlySpan<byte> line)
    {
        int length = 0;
        while (true)
        {
            if (_at == _end)
            {
                _bufferStart += _end;
                _at = 0;
                _end = _file.Read(_buffer, 0, _buffer.Length);
                if (_end == 0)
                {
                    line = default;
                    return false;
                }
            }

            var rest = _buffer.AsSpan(_at, _end - _at);
            int feed = rest.IndexOf((byte)'\n');
            var part = feed < 0 ? rest : rest.Slice(0, feed);
            _at += part.Length + (feed < 0 ? 0 : 1);
            if (length == 0 && feed >= 0)
            {
                line = part;
                return true;
            }

            if (_line.Length < length + part.Length)
            {
                Array.Resize(ref _line, Math.Max(_line.Length * 2, length + part.Length));
            }

            part.CopyTo(_line.AsSpan(length));
            length += part.Length;
            if (feed >= 0)
            {
                line = _line.AsSpan(0, length);
                return true;
            }
        }
    }
}
