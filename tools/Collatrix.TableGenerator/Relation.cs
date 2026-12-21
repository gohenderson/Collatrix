// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;

namespace Collatrix.TableGenerator;

/// <summary>
/// How one string compares with another (generator SPEC.md section 1): equal at every level
/// examined, or less or greater, with the first level at which they differ.
/// </summary>
internal readonly record struct Relation
{
    /// <summary>The number that stands for the identical level, written I.</summary>
    public const int Identical = 5;

    public static readonly Relation Equal = new(0, 0);

    private readonly sbyte _value;

    public Relation(int sign, int level)
    {
        _value = (sbyte)(sign * level);
    }

    /// <summary>The first level that differs, or 0 when the strings are equal.</summary>
    public int Level => Math.Abs(_value);

    public int Sign => Math.Sign(_value);

    public Relation Reversed => new(-Sign, Level);

    /// <summary>Whether the strings are equal up to and including a level.</summary>
    public bool EqualThrough(int level) => _value == 0 || Level > level;

    /// <summary>Whether the first string is less at a level or before it.</summary>
    public bool LessBy(int level) => _value < 0 && Level <= level;

    /// <summary>Whether the first string is greater at a level or before it.</summary>
    public bool GreaterBy(int level) => _value > 0 && Level <= level;

    public override string ToString() =>
        _value == 0 ? "=" : (_value < 0 ? "<" : ">") + (Level == Identical ? "I" : ((char)('0' + Level)).ToString());

    public static bool TryParse(ReadOnlySpan<byte> text, out Relation relation)
    {
        relation = Equal;
        if (text.Length == 1 && text[0] == '=')
        {
            return true;
        }

        if (text.Length != 2 || text[0] is not ((byte)'<' or (byte)'>') || text[1] is not ((>= (byte)'1' and <= (byte)'4') or (byte)'I'))
        {
            return false;
        }

        relation = new Relation(text[0] == '<' ? -1 : 1, text[1] == 'I' ? Identical : text[1] - '0');
        return true;
    }
}
