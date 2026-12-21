// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Collatrix.TableGenerator;

/// <summary>One running adapter, spoken to in lines (generator SPEC.md section 2.2).</summary>
internal sealed class AdapterProcess : IDisposable
{
    private readonly Process _process;
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly byte[] _buffer = new byte[1 << 16];
    private byte[] _line = new byte[1 << 10];
    private int _at;
    private int _end;

    public AdapterProcess(IReadOnlyList<string> command)
    {
        var start = new ProcessStartInfo(command[0])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        for (int i = 1; i < command.Count; i++)
        {
            start.ArgumentList.Add(command[i]);
        }

        try
        {
            _process = Process.Start(start)!;
        }
        catch (Exception fault) when (fault is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new ConfigurationFailure("the adapter does not start: " + fault.Message);
        }

        _input = _process.StandardInput.BaseStream;
        _output = _process.StandardOutput.BaseStream;
        if (Request("hello 1") != "1")
        {
            throw new ConfigurationFailure("the adapter does not speak version 1 of the protocol");
        }
    }

    /// <summary>Sends a request that has a one-line answer and returns the answer's fields.</summary>
    public string Request(string request)
    {
        Write(Encoding.UTF8.GetBytes(request + "\n"));
        string answer = Encoding.UTF8.GetString(ReadLine());
        if (answer == "ok" || answer.StartsWith("ok ", StringComparison.Ordinal))
        {
            return answer.Substring(Math.Min(3, answer.Length));
        }

        throw new ConfigurationFailure("the adapter answered \"" + request + "\" with \"" + answer + "\"");
    }

    public void Write(ReadOnlySpan<byte> requests)
    {
        try
        {
            _input.Write(requests);
            _input.Flush();
        }
        catch (IOException fault)
        {
            throw new ConfigurationFailure("the adapter stopped reading: " + fault.Message);
        }
    }

    /// <summary>The next line without its line feed; it stays valid until the next call.</summary>
    public ReadOnlySpan<byte> ReadLine()
    {
        int length = 0;
        while (true)
        {
            if (_at == _end)
            {
                _at = 0;
                _end = _output.Read(_buffer, 0, _buffer.Length);
                if (_end == 0)
                {
                    throw new ConfigurationFailure("the adapter ended without answering");
                }
            }

            var rest = _buffer.AsSpan(_at, _end - _at);
            int feed = rest.IndexOf((byte)'\n');
            var part = feed < 0 ? rest : rest.Slice(0, feed);
            if (length == 0 && feed >= 0)
            {
                _at += feed + 1;
                return TrimReturn(part);
            }

            if (_line.Length < length + part.Length)
            {
                Array.Resize(ref _line, Math.Max(_line.Length * 2, length + part.Length));
            }

            part.CopyTo(_line.AsSpan(length));
            length += part.Length;
            _at += part.Length + (feed < 0 ? 0 : 1);
            if (feed >= 0)
            {
                return TrimReturn(_line.AsSpan(0, length));
            }
        }
    }

    public void Dispose()
    {
        try
        {
            _input.Write("quit\n"u8);
            _input.Dispose();
            if (!_process.WaitForExit(2000))
            {
                _process.Kill();
            }
        }
        catch (Exception fault) when (fault is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // It has ended already.
        }

        _process.Dispose();
    }

    private static ReadOnlySpan<byte> TrimReturn(ReadOnlySpan<byte> line) =>
        line.Length != 0 && line[line.Length - 1] == '\r' ? line.Slice(0, line.Length - 1) : line;
}
