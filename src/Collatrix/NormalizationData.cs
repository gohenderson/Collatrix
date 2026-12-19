// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Collatrix;

/// <summary>
/// Combining classes and full decompositions, read once from the data file built into the library
/// (SPEC.md section 3), so that results do not depend on the platform's Unicode version.
/// </summary>
internal static class NormalizationData
{
    /// <summary>No code point below this has a combining class or a canonical decomposition.</summary>
    public const int FirstCanonical = 0xC0;

    /// <summary>No code point below this has a combining class or any decomposition.</summary>
    public const int FirstFull = 0xA0;

    public const int HangulFirst = 0xAC00;
    public const int HangulCount = 11172;
    private const int LeadingFirst = 0x1100;
    private const int VowelFirst = 0x1161;
    private const int TrailingBase = 0x11A7;
    private const int VowelCount = 21;
    private const int TrailingCount = 28;

    private const int BlockBits = 7;
    private const int BlockMask = (1 << BlockBits) - 1;

    private static readonly ushort[] Blocks;
    private static readonly byte[] Classes;
    private static readonly int[] CanonicalAt;
    private static readonly int[] FullAt;

    /// <summary>Decompositions one after another, each with its length in front; index 0 is unused.</summary>
    private static readonly int[] Pool;

    static NormalizationData()
    {
        var classes = new Dictionary<int, byte>();
        var oneStep = new Dictionary<int, OneStep>();
        using (var stream = typeof(NormalizationData).Assembly.GetManifestResourceStream("ucd-norm.txt")!)
        using (var reader = new StreamReader(stream))
        {
            while (reader.ReadLine() is { } line)
            {
                ReadDataLine(line, classes, oneStep);
            }
        }

        Blocks = new ushort[(CodePoints.Last >> BlockBits) + 1];
        int blockCount = 1;
        foreach (int point in classes.Keys)
        {
            Claim(point, ref blockCount);
        }

        foreach (int point in oneStep.Keys)
        {
            Claim(point, ref blockCount);
        }

        Classes = new byte[blockCount << BlockBits];
        CanonicalAt = new int[blockCount << BlockBits];
        FullAt = new int[blockCount << BlockBits];
        foreach (var entry in classes)
        {
            Classes[Slot(entry.Key)] = entry.Value;
        }

        var pool = new List<int> { 0 };
        var expansion = new List<int>();
        foreach (var entry in oneStep)
        {
            int slot = Slot(entry.Key);
            if (!entry.Value.IsCompatibility)
            {
                expansion.Clear();
                Expand(entry.Key, false, oneStep, expansion);
                CanonicalAt[slot] = AddToPool(pool, expansion);
            }

            expansion.Clear();
            Expand(entry.Key, true, oneStep, expansion);
            FullAt[slot] = AddToPool(pool, expansion);
        }

        Pool = pool.ToArray();
    }

    /// <summary>The canonical combining class.</summary>
    public static byte ClassOf(int codePoint) =>
        Classes[(Blocks[codePoint >> BlockBits] << BlockBits) | (codePoint & BlockMask)];

    /// <summary>
    /// The complete decomposition, not yet in canonical order, or nothing when the code point stays
    /// as it is. Hangul syllables are not covered: see <see cref="DecomposeHangul"/>.
    /// </summary>
    public static ReadOnlySpan<int> Decompose(int codePoint, bool full)
    {
        int at = (full ? FullAt : CanonicalAt)[(Blocks[codePoint >> BlockBits] << BlockBits) | (codePoint & BlockMask)];
        return at == 0 ? default : Pool.AsSpan(at + 1, Pool[at]);
    }

    public static bool IsHangulSyllable(int codePoint) => (uint)(codePoint - HangulFirst) < HangulCount;

    /// <summary>Splits a syllable into its jamo; <paramref name="trailing"/> is 0 when there is none.</summary>
    public static void DecomposeHangul(int syllable, out int leading, out int vowel, out int trailing)
    {
        int index = syllable - HangulFirst;
        int last = index % TrailingCount;
        leading = LeadingFirst + (index / (VowelCount * TrailingCount));
        vowel = VowelFirst + (index / TrailingCount % VowelCount);
        trailing = last == 0 ? 0 : TrailingBase + last;
    }

    /// <summary>Whether the text after a code point can never reorder with or attach to what precedes it.</summary>
    public static bool BeginsWithStarter(int codePoint)
    {
        if (codePoint < FirstCanonical)
        {
            return true;
        }

        if (ClassOf(codePoint) != 0)
        {
            return false;
        }

        var canonical = Decompose(codePoint, false);
        var full = Decompose(codePoint, true);
        return (canonical.IsEmpty || ClassOf(canonical[0]) == 0) && (full.IsEmpty || ClassOf(full[0]) == 0);
    }

    private static int Slot(int codePoint) => (Blocks[codePoint >> BlockBits] << BlockBits) | (codePoint & BlockMask);

    private static void Claim(int codePoint, ref int blockCount)
    {
        ref ushort block = ref Blocks[codePoint >> BlockBits];
        if (block == 0)
        {
            block = (ushort)blockCount++;
        }
    }

    private static void ReadDataLine(
        string line,
        Dictionary<int, byte> classes,
        Dictionary<int, OneStep> oneStep)
    {
        if (line.Length == 0 || line[0] == '#')
        {
            return;
        }

        string[] fields = line.Split(';');
        int codePoint = Hex(fields[0]);
        if (IsHangulSyllable(codePoint))
        {
            return;
        }

        byte combiningClass = byte.Parse(fields[1], CultureInfo.InvariantCulture);
        if (combiningClass != 0)
        {
            classes.Add(codePoint, combiningClass);
        }

        if (fields[2].Length != 0)
        {
            string[] parts = fields[2].Split(' ');
            int skip = parts[0][0] == '<' ? 1 : 0;
            var points = new int[parts.Length - skip];
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = Hex(parts[i + skip]);
            }

            oneStep.Add(codePoint, new OneStep(skip == 1, points));
        }
    }

    private static int Hex(string digits) => int.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    private static void Expand(
        int codePoint,
        bool full,
        Dictionary<int, OneStep> oneStep,
        List<int> into)
    {
        if (oneStep.TryGetValue(codePoint, out var step) && (full || !step.IsCompatibility))
        {
            foreach (int point in step.Points)
            {
                Expand(point, full, oneStep, into);
            }
        }
        else if (IsHangulSyllable(codePoint))
        {
            DecomposeHangul(codePoint, out int leading, out int vowel, out int trailing);
            into.Add(leading);
            into.Add(vowel);
            if (trailing != 0)
            {
                into.Add(trailing);
            }
        }
        else
        {
            into.Add(codePoint);
        }
    }

    private static int AddToPool(List<int> pool, List<int> points)
    {
        int at = pool.Count;
        pool.Add(points.Count);
        pool.AddRange(points);
        return at;
    }

    /// <summary>A decomposition as the data file gives it, which may decompose further.</summary>
    private readonly struct OneStep
    {
        public readonly bool IsCompatibility;
        public readonly int[] Points;

        public OneStep(bool isCompatibility, int[] points)
        {
            IsCompatibility = isCompatibility;
            Points = points;
        }
    }
}
