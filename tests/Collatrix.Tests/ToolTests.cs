// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Text;
using Collatrix.TableTool;

namespace Collatrix.Tests;

/// <summary>The table tool (section 2.6), run through its own command line.</summary>
internal static class ToolTests
{
    public static void Run(Check check, byte[] ducetFile, CollationTable ducet)
    {
        string folder = Path.Combine(Path.GetTempPath(), "collatrix-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            check.Test("tool: order and form of the output", () =>
            {
                const string Loose =
                    "0062 ; [.2.1.1]\n0061 0062 ; [.1.1.1]\n@case-first off # c\n63 62 | 61 ; [+1.1.1][+2]\n@backwards 2\n@source a  b\n"
                    + "62 | 61 ; [*1.1.1][*+2.0.1]\n61 ; [.1.1.1]\n@backwards-chars 2 63 61..62 62\n@key levels\n@contractions contiguous";
                const string Tidy =
                    "@format collatrix 0\n@source a  b\n@levels 3\n@backwards 2\n@backwards-chars 2 0061..0063\n@case-first off\n"
                    + "0061 ; [.0001.0001.0001]\n0062 | 0061 ; [*0001.0001.0001][*+0002.0000.0001]\n0063 0062 | 0061 ; [.0001.0001.0001][+0002.0000.0000]\n"
                    + "0061 0062 ; [.0001.0001.0001]\n0062 ; [.0002.0001.0001]\n@end\n";
                string input = Write(folder, "loose", NormalizationTests.Table(Loose));
                Check.Equal(Tidy, Encoding.UTF8.GetString(Tool(folder, "strip", input)), "stripped text");
            });

            check.Test("tool: strip keeps a delta a delta", () =>
            {
                const string Delta = "@base x # c\n@base-mappings 1\n@case-first lower\n@reorder-leads 10>10\n@unset backwards\n@remove 0061\n0062 ; [.2.1.1]";
                string input = Write(folder, "delta", NormalizationTests.Table(Delta));
                var baseTable = CollationTable.Load(NormalizationTests.Table("@backwards 2\n@case-first upper\n@reorder-leads 10>11 11>10\n0061 ; [.1.1.1]"));
                byte[] stripped = Tool(folder, "strip", input);
                Check.True(Encoding.UTF8.GetString(stripped).IndexOf('#') < 0, "a comment is left");
                Check.True(CollationTable.Load(stripped, baseTable).IsSameAs(CollationTable.Load(File.ReadAllBytes(input), baseTable)), "it loads as another table");
            });

            check.Test("tool: strip of DUCET", () =>
            {
                string input = Write(folder, "ducet", ducetFile);
                byte[] stripped = Tool(folder, "strip", input);
                Check.True(stripped.Length < ducetFile.Length * 3 / 5, "nothing was saved");
                Check.True(CollationTable.Load(stripped).IsSameAs(ducet), "it loads as another table");
                Check.True(Tool(folder, "strip", input).AsSpan().SequenceEqual(stripped), "a second run gives other bytes");
                byte[] compressed = Tool(folder, "strip", input, "--gzip");
                Check.True(compressed[0] == 0x1F && compressed[1] == 0x8B && compressed.Length < stripped.Length / 3, "it is not compressed");
                Check.True(CollationTable.Load(compressed).IsSameAs(ducet), "compressed, it loads as another table");
            });

            check.Test("tool: round trip on DUCET against a changed copy", () =>
            {
                string changedText = Encoding.UTF8.GetString(ducetFile)
                    .Replace("@source Unicode DUCET allkeys.txt 15.1.0", "@source changed\n@backwards 2\n@case-first upper")
                    .Replace("@contractions discontiguous", "")
                    .Replace("\n0061  ; [", "\n0061  ; [.5F0D.0020.0002][")
                    .Replace("\n0062  ;", "\n0062 0062 0062 ;");
                string input = Write(folder, "ducet", ducetFile);
                string changed = Write(folder, "changed", Encoding.UTF8.GetBytes(changedText));
                byte[] delta = Tool(folder, "diff", input, changed);
                Check.True(delta.Length < 1000, "the delta is large: " + delta.Length);
                RoundTrip(folder, ducet, CollationTable.Load(changed), delta, input);
            });

            check.Test("tool: the base is named by its file when it has no source", () =>
            {
                string left = Write(folder, "left", NormalizationTests.Table("0061 ; [.1.1.1]"));
                string right = Write(folder, "right", NormalizationTests.Table("0061 ; [+1.1.1]"));
                Check.Equal("@format collatrix 0\n@base left\n@base-mappings 1\n@end\n", Encoding.UTF8.GetString(Tool(folder, "diff", left, right)), "delta");
            });

            check.Test("tool: wrong use and bad files", () =>
            {
                string good = Write(folder, "good", NormalizationTests.Table("0061 ; [.1.1.1]"));
                string four = Write(folder, "four", NormalizationTests.Table("@levels 4\n0061 ; [.1.1.1]"));
                string bad = Write(folder, "bad", Encoding.ASCII.GetBytes("x"));
                string result = Path.Combine(folder, "none");
                Check.Equal(2, Run(), "no arguments");
                Check.Equal(2, Run("strip", good), "a missing argument");
                Check.Equal(2, Run("convert", good, result), "an unknown command");
                Check.Equal(1, Run("strip", bad, result), "a malformed table");
                Check.Equal(1, Run("strip", Path.Combine(folder, "missing"), result), "a missing file");
                Check.Equal(1, Run("diff", good, four, result), "different numbers of levels");
                Check.Equal(1, Run("apply", good, good, result), "a full table as a delta");
                Check.True(!File.Exists(result), "a failed command wrote a file");
            });
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Full, its delta, and the delta applied must all be the same table (section 2.6).</summary>
    private static void RoundTrip(string folder, CollationTable baseTable, CollationTable full, byte[] delta, string basePath)
    {
        Check.True(CollationTable.Load(delta, baseTable).IsSameAs(full), "the delta gives another table");
        string deltaPath = Write(folder, "made-delta", delta);
        byte[] applied = Tool(folder, "apply", basePath, deltaPath);
        Check.True(CollationTable.Load(applied).IsSameAs(full), "the applied delta gives another table");
    }

    private static string Write(string folder, string name, byte[] data)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static byte[] Tool(string folder, params string[] arguments)
    {
        string result = Path.Combine(folder, "result");
        bool isCompressed = arguments[arguments.Length - 1] == "--gzip";
        var all = new string[arguments.Length + 1];
        arguments.CopyTo(all, 0);
        all[arguments.Length] = result;
        if (isCompressed)
        {
            all[arguments.Length - 1] = result;
            all[arguments.Length] = "--gzip";
        }

        Check.Equal(0, Run(all), "exit code of " + string.Join(" ", arguments));
        return File.ReadAllBytes(result);
    }

    private static int Run(params string[] arguments)
    {
        var errors = new StringWriter();
        int code = TableCommands.Run(arguments, TextWriter.Null, errors);
        Check.True((code == 0) == (errors.ToString().Length == 0), "exit code and messages do not go together");
        return code;
    }
}
