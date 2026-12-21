// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Collatrix.TableGenerator;

namespace Collatrix.TableAdapters.Simulated;

/// <summary>
/// The simulated host of generator SPEC.md section 11.1: answers the adapter protocol of section 2
/// by loading a table into the engine. The table named on the command line gives the identity;
/// the tag of "open" is the path of the table to use.
/// </summary>
internal static class Program
{
    private static readonly Dictionary<string, CollationTable> Loaded = new();

    private static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: Collatrix.TableAdapters.Simulated TABLE");
            return 2;
        }

        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        var answer = new LineBuffer();
        var line = new LineBuffer();
        CollationTable? table = null;
        string settings = "";
        var orders = new Dictionary<string, EngineOrder>();

        EngineOrder Order(string levels)
        {
            if (!orders.TryGetValue(levels, out var order))
            {
                order = Create(table ?? throw new InvalidDataException("no configuration is open"), settings, levels);
                orders.Add(levels, order);
            }

            return order;
        }

        while (ReadLine(input, output, answer, line))
        {
            int mark = answer.Length;
            string request = line.ToString();
            try
            {
                string[] words = request.Split(' ', 3);
                switch (words[0])
                {
                    case "hello" when request == "hello 1":
                        answer.Append("ok 1\n");
                        break;

                    case "identity" when words.Length == 1:
                        answer.Append("ok simulated; table " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(args[0]))) + "\n");
                        break;

                    case "open":
                        string[] parts = request.Substring(5).Split(" ; ");
                        table = Load(parts[0]);
                        settings = parts.Length > 1 ? parts[1] : "";
                        orders.Clear();
                        Order("3");
                        answer.Append("ok\n");
                        break;

                    case "rel":
                        int middle = line.Written.IndexOf(" ; "u8);
                        int start = words[0].Length + words[1].Length + 2;
                        answer.Append("ok ");
                        answer.Append(Order(words[1]).Relate(Parse(line.Written[start..middle]), Parse(line.Written[(middle + 3)..])).ToString());
                        answer.Append('\n');
                        break;

                    case "sort":
                        // The strings follow whatever is wrong with the request, so they are read first.
                        var strings = new string[int.Parse(words[2])];
                        for (int i = 0; i < strings.Length; i++)
                        {
                            ReadLine(input, output, answer, line);
                            strings[i] = Parse(line.Written);
                        }

                        mark = answer.Length;
                        Sort(Order(words[1]), strings, answer);
                        break;

                    case "quit":
                        answer.Append("ok\n");
                        output.Write(answer.Written);
                        return 0;

                    default:
                        answer.Append("error unknown request\n");
                        break;
                }
            }
            catch (Exception fault) when (fault is not OutOfMemoryException)
            {
                answer.Truncate(mark);
                answer.Append("error " + fault.Message.Replace('\n', ' ') + "\n");
            }
        }

        return 0;
    }

    private static CollationTable Load(string path)
    {
        string key = Path.GetFullPath(path);
        if (!Loaded.TryGetValue(key, out var table))
        {
            table = CollationTable.Load(path);
            Loaded.Add(key, table);
        }

        return table;
    }

    private static EngineOrder Create(CollationTable table, string settings, string levels)
    {
        var decomposition = Decomposition.Canonical;
        bool isShifted = false;
        foreach (string setting in settings.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (setting)
            {
                case "decomposition=none": decomposition = Decomposition.None; break;
                case "decomposition=canonical": decomposition = Decomposition.Canonical; break;
                case "decomposition=full": decomposition = Decomposition.Full; break;
                case "shifted=on": isShifted = true; break;
                case "shifted=off": isShifted = false; break;
                default: throw new InvalidDataException("unknown setting " + setting);
            }
        }

        return new EngineOrder(table, decomposition, isShifted, levels);
    }

    private static void Sort(EngineOrder order, string[] strings, LineBuffer answer)
    {
        var indexes = new int[strings.Length];
        for (int i = 0; i < indexes.Length; i++)
        {
            indexes[i] = i;
        }

        Array.Sort(strings, indexes, Comparer<string>.Create(order.Compare));
        answer.Append("ok\n");
        for (int i = 0; i < strings.Length; i++)
        {
            answer.Append(indexes[i]);
            answer.Append(' ');
            answer.Append(i == 0 ? "*" : order.Relate(strings[i - 1], strings[i]).ToString());
            answer.Append('\n');
        }
    }

    private static string Parse(ReadOnlySpan<byte> hex) =>
        CodePointText.TryParse(hex, out string text) ? text : throw new InvalidDataException("malformed string");

    /// <summary>Reads a line, sending the answers so far when there is nothing left to read.</summary>
    private static bool ReadLine(Stream input, Stream output, LineBuffer answer, LineBuffer line)
    {
        line.Clear();
        while (true)
        {
            int unit = s_at < s_end ? s_buffer[s_at++] : Refill(input, output, answer);
            if (unit < 0)
            {
                return line.Length != 0;
            }

            if (unit == '\n')
            {
                return true;
            }

            line.Append((char)unit);
        }
    }

    private static readonly byte[] s_buffer = new byte[1 << 16];
    private static int s_at;
    private static int s_end;

    private static int Refill(Stream input, Stream output, LineBuffer answer)
    {
        if (answer.Length != 0)
        {
            output.Write(answer.Written);
            output.Flush();
            answer.Clear();
        }

        s_at = 0;
        s_end = input.Read(s_buffer, 0, s_buffer.Length);
        return s_end == 0 ? -1 : s_buffer[s_at++];
    }
}
