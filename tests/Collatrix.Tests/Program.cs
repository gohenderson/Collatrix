// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Diagnostics;
using System.IO;
#if !NET462
using System.Runtime.InteropServices;
#endif

namespace Collatrix.Tests;

/// <summary>
/// The test runner. With no arguments it runs everything on the data in spec/data; "--data DIR"
/// names another place, "--only TEXT" runs the tests whose name contains the text, and
/// "--tables N" sets how many random tables the engine is checked on against the model.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        string? data = Option(args, "--data") ?? FindData();
        if (data is null)
        {
            Console.Error.WriteLine("The folder spec/data was not found; name it with --data.");
            return 2;
        }

        var clock = Stopwatch.StartNew();
        Console.WriteLine("Built for " + BuiltFor + ", running on " + Platform);

        var check = new Check(Option(args, "--only"));
        string unicode = Path.Combine(data, "unicode");
        Model.ReadUnicodeData(Path.Combine(unicode, "ucd-norm.txt"));
        byte[] ducetFile = File.ReadAllBytes(Path.Combine(unicode, "ducet-15.1.txt"));
        var ducet = CollationTable.Load(ducetFile);

        ConformanceTests.Run(check, unicode, ducetFile, ducet);
        NormalizationTests.Run(check);
        TableFormatTests.Run(check, ducetFile);
        RuleTests.Run(check, ducet);
        OffsetTests.Run(check);
        DeltaTests.Run(check, ducet);
        ToolTests.Run(check, ducetFile, ducet);
        RandomTests.Run(check, int.Parse(Option(args, "--tables") ?? "3000"));
        ThreadTests.Run(check, unicode, ducet);
        EarlyDecisionTests.Run(check, ducet);

        Console.WriteLine(check.Passed + " tests passed, " + check.Failures.Count + " failed, in "
            + (clock.ElapsedMilliseconds / 1000.0).ToString("F1") + " s");
        return check.Failures.Count == 0 ? 0 : 1;
    }

    private const string BuiltFor =
#if NET11_0
        "net11.0";
#elif NET10_0
        "net10.0";
#elif NET9_0
        "net9.0";
#elif NET8_0
        "net8.0";
#elif NET7_0
        "net7.0";
#elif NET6_0
        "net6.0";
#elif NET48
        "net48";
#elif NET472
        "net472";
#elif NET462
        "net462";
#endif

    // .NET Framework 4.6.2 has no RuntimeInformation.
    private static string Platform =>
#if NET462
        "CLR " + Environment.Version + ", " + Environment.OSVersion;
#else
        RuntimeInformation.FrameworkDescription + ", " + RuntimeInformation.OSDescription.Trim() + " " + RuntimeInformation.ProcessArchitecture;
#endif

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
