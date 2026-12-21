// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Collatrix.TableGenerator;

/// <summary>A block of <c>Blocks.txt</c>.</summary>
internal readonly record struct Block(int First, int Last, string Name);

/// <summary>
/// The Unicode data the generator works from: the assigned code points and blocks of the host's
/// version (generator SPEC.md section 4), and the engine's normalization data.
/// </summary>
internal sealed class UnicodeFiles
{
    private readonly Dictionary<int, byte> _classes = new();
    private readonly Dictionary<int, (bool IsCompatibility, int[] Points)> _decompositions = new();

    private UnicodeFiles()
    {
    }

    /// <summary>Every assigned code point but surrogates and private use, in ascending order.</summary>
    public List<int> Assigned { get; } = new();

    public List<Block> Blocks { get; } = new();

    /// <param name="folder">The folder with the files of the host's Unicode version; the engine's
    /// <c>ucd-norm.txt</c> is there or in the folder above.</param>
    public static UnicodeFiles Read(string folder)
    {
        var files = new UnicodeFiles();
        int rangeStart = -1;
        ReadFields(Path.Combine(folder, "UnicodeData.txt"), 15, (fields, _) =>
        {
            int point = Hex(fields[0]);
            if (fields[1].EndsWith(", First>", StringComparison.Ordinal))
            {
                rangeStart = point;
                return;
            }

            for (int each = rangeStart >= 0 ? rangeStart : point; each <= point && fields[2] is not ("Cs" or "Co"); each++)
            {
                files.Assigned.Add(each);
            }

            rangeStart = -1;
        });
        ReadFields(Path.Combine(folder, "Blocks.txt"), 2, (fields, _) =>
        {
            string[] ends = fields[0].Split("..");
            files.Blocks.Add(new Block(Hex(ends[0]), Hex(ends[1]), fields[1].Trim()));
        });

        string normalization = Path.Combine(folder, "ucd-norm.txt");
        if (!File.Exists(normalization))
        {
            normalization = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar))!, "ucd-norm.txt");
        }

        ReadFields(normalization, 3, (fields, _) =>
        {
            int point = Hex(fields[0]);
            if (fields[1] != "0")
            {
                files._classes.Add(point, byte.Parse(fields[1], CultureInfo.InvariantCulture));
            }

            if (fields[2].Length != 0)
            {
                string[] parts = fields[2].Split(' ');
                int skip = parts[0][0] == '<' ? 1 : 0;
                files._decompositions.Add(point, (skip == 1, Array.ConvertAll(parts[skip..], Hex)));
            }
        });
        return files;
    }

    public byte ClassOf(int codePoint) => _classes.GetValueOrDefault(codePoint);

    /// <summary>The combining class of a string's last code point.</summary>
    public byte LastClass(string text)
    {
        string last = CodePointText.Last(text);
        return ClassOf(char.ConvertToUtf32(last, 0));
    }

    /// <summary>Normalization form NFD, or NFKD when <paramref name="full"/> is set.</summary>
    public string Normalize(string text, bool full)
    {
        var points = new List<int>();
        foreach (int point in CodePointText.CodePoints(text))
        {
            Expand(point, full, points);
        }

        for (int i = 1; i < points.Count; i++)
        {
            int moving = points[i];
            byte combiningClass = ClassOf(moving);
            int to = i;
            while (combiningClass != 0 && to > 0 && ClassOf(points[to - 1]) > combiningClass)
            {
                points[to] = points[to - 1];
                to--;
            }

            points[to] = moving;
        }

        var normalized = new StringBuilder();
        foreach (int point in points)
        {
            normalized.Append(CodePointText.Of(point));
        }

        return normalized.ToString();
    }

    private void Expand(int codePoint, bool full, List<int> into)
    {
        if (_decompositions.TryGetValue(codePoint, out var step) && (full || !step.IsCompatibility))
        {
            foreach (int part in step.Points)
            {
                Expand(part, full, into);
            }
        }
        else
        {
            into.Add(codePoint);
        }
    }

    private static int Hex(string digits) => int.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    private static void ReadFields(string path, int count, Action<string[], int> use)
    {
        if (!File.Exists(path))
        {
            throw new InputFault(path, 0, "the file is missing");
        }

        int number = 0;
        foreach (string line in File.ReadLines(path))
        {
            number++;
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            string[] fields = line.Split(';');
            try
            {
                if (fields.Length < count)
                {
                    throw new FormatException("too few fields");
                }

                use(fields, number);
            }
            catch (Exception fault) when (fault is FormatException or OverflowException or ArgumentException or IndexOutOfRangeException)
            {
                throw new InputFault(path, number, fault.Message);
            }
        }
    }
}
