// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Diagnostics;
using System.IO;
using Collatrix.Tests;

namespace Collatrix.TableGenerator.Tests;

/// <summary>
/// The generator's test runner (generator SPEC.md section 11.2). With no arguments it runs everything on
/// spec/data. "--data DIR" names another place, "--only TEXT" picks tests by name, "--skip-ducet"
/// leaves out the long one, "--random-hosts N" sets how many random tables are tried,
/// "--ducet-output DIR" keeps the long one's output folder, and "--ducet-without-seeds" makes it the informative run of section 11.2.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--faulty-adapter")
        {
            return FaultyAdapter.Run(args[1], args[2]);
        }

        string? data = Option(args, "--data") ?? FindData();
        if (data is null)
        {
            Console.Error.WriteLine("The folder spec/data was not found; name it with --data.");
            return 2;
        }

        var clock = Stopwatch.StartNew();
        var check = new Check(Option(args, "--only"));
        using (var workshop = new Workshop(Path.Combine(data, "unicode")))
        {
            HandMadeTests.Run(check, workshop);
            RunTests.Run(check, workshop);
            RandomHostTests.Run(check, workshop, int.Parse(Option(args, "--random-hosts") ?? "100"));
            if (Array.IndexOf(args, "--skip-ducet") < 0)
            {
                DucetTests.Run(check, workshop, Option(args, "--ducet-output"), Array.IndexOf(args, "--ducet-without-seeds") >= 0);
            }
        }

        Console.WriteLine(check.Passed + " tests passed, " + check.Failures.Count + " failed, in "
            + (clock.ElapsedMilliseconds / 1000.0).ToString("F1") + " s");
        return check.Failures.Count == 0 ? 0 : 1;
    }

    private static string? Option(string[] args, string name)
    {
        int at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }

    private static string? FindData()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            string data = Path.Combine(folder.FullName, "spec", "data");
            if (Directory.Exists(data))
            {
                return data;
            }
        }

        return null;
    }
}
