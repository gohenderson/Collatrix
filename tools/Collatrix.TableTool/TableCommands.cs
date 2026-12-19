// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;

namespace Collatrix.TableTool;

/// <summary>The commands of the table tool (SPEC.md section 2.6).</summary>
internal static class TableCommands
{
    private const string Usage =
        "Usage:\n"
        + "  strip TABLE OUT         the same table without comments and spare whitespace\n"
        + "  diff BASE FULL OUT      the delta table that turns BASE into FULL\n"
        + "  apply BASE DELTA OUT    the full table that DELTA gives over BASE\n"
        + "Add --gzip to compress the output. Inputs may be compressed either way.\n";

    /// <summary>Runs one command; 0 on success, 1 when a file is at fault, 2 for wrong usage.</summary>
    public static int Run(string[] args, TextWriter output, TextWriter errors)
    {
        var words = new List<string>(args);
        bool compress = words.RemoveAll(word => word == "--gzip") > 0;
        string command = words.Count > 0 ? words[0] : "";
        int expected = command == "strip" ? 3 : command == "diff" || command == "apply" ? 4 : 0;
        if (expected == 0 || words.Count != expected)
        {
            errors.Write(Usage);
            return 2;
        }

        // The file being read, so that a message can say which of the inputs is at fault.
        string reading = words[1];
        try
        {
            byte[] result;
            if (command == "strip")
            {
                result = TableWriter.Strip(File.ReadAllBytes(words[1]));
            }
            else
            {
                var baseTable = CollationTable.Load(words[1]);
                reading = words[2];
                result = command == "diff"
                    ? TableWriter.WriteDelta(baseTable, CollationTable.Load(words[2]), Path.GetFileName(words[1]))
                    : TableWriter.WriteFull(CollationTable.Load(words[2], baseTable));
            }

            reading = words[words.Count - 1];
            byte[] file = compress ? TableWriter.Compress(result) : result;
            File.WriteAllBytes(reading, file);
            output.WriteLine(reading + ": " + file.Length + " bytes");
            return 0;
        }
        catch (Exception fault) when (
            fault is TableFormatException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            errors.WriteLine(reading + ": " + fault.Message);
            return 1;
        }
    }
}
