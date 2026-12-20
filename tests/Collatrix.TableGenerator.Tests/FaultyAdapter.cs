// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Collatrix.TableGenerator.Tests;

/// <summary>
/// An adapter written a second time, as simply as the protocol allows, that goes wrong on purpose.
/// </summary>
internal static class FaultyAdapter
{
    public static int Run(string mode, string tablePath)
    {
        using var input = new StreamReader(Console.OpenStandardInput());
        using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true, NewLine = "\n" };
        var order = new EngineOrder(CollationTable.Load(tablePath), Decomposition.Canonical, false, "3");
        var asked = new HashSet<string>();
        int count = 0;
        while (input.ReadLine() is { } line)
        {
            string[] words = line.Split(' ', 3);
            switch (words[0])
            {
                case "hello":
                    output.WriteLine(mode == "old-protocol" ? "error unknown version" : "ok 1");
                    break;
                case "identity":
                    output.WriteLine(mode == "bad-identity" ? "ok a # b" : "ok faulty adapter, " + mode);
                    break;
                case "open":
                    output.WriteLine(mode == "open-error" ? "error this configuration cannot be opened" : "ok");
                    break;
                case "quit":
                    output.WriteLine("ok");
                    return 0;
                case "rel":
                    count++;
                    string[] pair = words[2].Split(" ; ");
                    var relation = order.Relate(Text(pair[0]), Text(pair[1]));
                    bool isRepeated = !asked.Add(line);
                    if (mode == "dying" && count == 200)
                    {
                        return 1;
                    }

                    output.WriteLine(
                        mode == "error" && count >= 200 ? "error out of order"
                        : mode == "error-once" && count % 200 == 0 ? "error try again"
                        : mode == "malformed" && count == 200 ? "ok <7"
                        : "ok " + (mode == "changing" && isRepeated && count % 5 == 0 ? relation.Reversed == relation ? new Relation(1, 3) : relation.Reversed : relation));
                    break;
                case "sort":
                    string[] strings = Enumerable.Range(0, int.Parse(words[2])).Select(_ => Text(input.ReadLine()!)).ToArray();
                    int[] indexes = Enumerable.Range(0, strings.Length).ToArray();
                    Array.Sort(indexes, (x, y) => order.Compare(strings[x], strings[y]));
                    output.WriteLine("ok");
                    for (int i = 0; i < indexes.Length; i++)
                    {
                        output.WriteLine((mode == "bad-index" && i == 1 ? indexes[0] : indexes[i]) + " " + (i == 0 ? "*" : order.Relate(strings[indexes[i - 1]], strings[indexes[i]])));
                    }

                    break;
                default:
                    output.WriteLine("error unknown request");
                    break;
            }
        }

        return 0;
    }

    private static string Text(string hex) => CodePointText.TryParse(Encoding.ASCII.GetBytes(hex), out string text) ? text : throw new InvalidDataException(hex);
}
