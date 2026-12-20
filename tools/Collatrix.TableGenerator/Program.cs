// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;

namespace Collatrix.TableGenerator;

/// <summary>The command line of the table generator (generator SPEC.md section 12).</summary>
internal static class Program
{
    private const string Usage =
        "Usage:\n"
        + "  generate RUNFILE OUTDIR [options]   observe the host and write tables, oracles and a report\n"
        + "  check OUTDIR                        check a run's tables against its oracles and probe logs\n"
        + "  compare RUN_A RUN_B                 compare two runs, configuration by configuration\n"
        + "Options of generate:\n"
        + "  --adapter COMMAND      the adapter's command line; quotes keep spaces together\n"
        + "                         (without it, the probe logs of an earlier run must suffice)\n"
        + "  --processes N          adapter processes to run (4)\n"
        + "  --unicode DIR          folder of UnicodeData.txt and Blocks.txt for the host's version\n"
        + "  --gzip                 write the tables compressed as well\n"
        + "  --depth N              most primaries in an expansion (32)\n"
        + "  --pair-block N         largest block whose pairs are tried as contractions (2000)\n"
        + "  --implicit-part N      fewest code points to leave to implicit weights together (256)\n"
        + "  --outside-sample N     code points outside the repertoire to check (1000)\n"
        + "  --repeat-every N       ask every N-th probe again (100)\n"
        + "Exit code: 0 when all is well, 1 when a table is not conforming or runs differ, 2 for a fault\n"
        + "in what was given.\n";

    private static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    public static int Run(string[] args, TextWriter output, TextWriter errors)
    {
        try
        {
            switch (args.Length == 0 ? "" : args[0])
            {
                case "generate" when args.Length >= 3:
                    var options = ParseOptions(args);
                    var run = RunFile.Read(args[1]);
                    var unicode = UnicodeFiles.Read(options.UnicodeFolder);
                    using (var generation = new Generation(run, unicode, options, args[2], output))
                    {
                        return generation.Run() ? 0 : 1;
                    }

                case "check" when args.Length == 2:
                    return FolderCommands.Check(args[1], output) ? 0 : 1;

                case "compare" when args.Length == 3:
                    return FolderCommands.Compare(args[1], args[2], output) ? 0 : 1;
            }
        }
        catch (Exception fault) when (fault is InputFault or ConfigurationFailure or TableFormatException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(fault.Message);
            return 2;
        }

        errors.Write(Usage);
        return 2;
    }

    private static Options ParseOptions(string[] args)
    {
        var options = new Options();
        for (int i = 3; i < args.Length; i++)
        {
            string name = args[i];
            if (name == "--gzip")
            {
                options.Gzip = true;
                continue;
            }

            string value = ++i < args.Length ? args[i] : throw new InputFault(name, 0, "the option needs a value");
            switch (name)
            {
                case "--adapter": options.Adapter = SplitCommand(value); break;
                case "--processes": options.Processes = Number(name, value, 64); break;
                case "--unicode": options.UnicodeFolder = value; break;
                case "--depth": options.Depth = Number(name, value, 100); break;
                case "--pair-block": options.PairBlock = Number(name, value, 100000); break;
                case "--implicit-part": options.ImplicitPart = Number(name, value, 0x110000); break;
                case "--outside-sample": options.OutsideSample = Number(name, value, 1000000); break;
                case "--repeat-every": options.RepeatEvery = Number(name, value, int.MaxValue); break;
                default: throw new InputFault(name, 0, "the option is unknown");
            }
        }

        return options.UnicodeFolder.Length != 0 ? options : throw new InputFault("--unicode", 0, "the option is required");
    }

    private static int Number(string name, string value, int largest) =>
        int.TryParse(value, out int number) && number >= 1 && number <= largest
            ? number
            : throw new InputFault(name, 0, "expected a number from 1 to " + largest);

    private static List<string> SplitCommand(string command)
    {
        var words = new List<string>();
        string word = "";
        bool isQuoted = false;
        bool isWord = false;
        foreach (char unit in command)
        {
            if (unit == '"')
            {
                isQuoted = !isQuoted;
                isWord = true;
            }
            else if (unit == ' ' && !isQuoted)
            {
                if (isWord)
                {
                    words.Add(word);
                }

                word = "";
                isWord = false;
            }
            else
            {
                word += unit;
                isWord = true;
            }
        }

        if (isWord)
        {
            words.Add(word);
        }

        return words;
    }
}
