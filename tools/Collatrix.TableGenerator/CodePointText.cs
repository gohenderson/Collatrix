// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Text;

namespace Collatrix.TableGenerator;

/// <summary>Strings as the protocol and the output files write them: code points in hex.</summary>
internal static class CodePointText
{
    /// <summary>Orders strings code point by code point, a shorter one before its extensions.</summary>
    public static readonly Comparer<string> Order = Comparer<string>.Create(Compare);

    public static int Compare(string? first, string? second)
    {
        int shared = first.AsSpan().CommonPrefixLength(second);
        if (shared == first!.Length || shared == second!.Length)
        {
            return first.Length.CompareTo(second!.Length);
        }

        // UTF-16 puts surrogates below E000; by code point they belong above everything else.
        char left = first[shared];
        char right = second[shared];
        bool leftIsHigh = char.IsSurrogate(left);
        return leftIsHigh != char.IsSurrogate(right) ? (leftIsHigh ? 1 : -1) : left.CompareTo(right);
    }

    public static string Of(int codePoint) => char.ConvertFromUtf32(codePoint);

    public static IEnumerable<int> CodePoints(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            bool isPair = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
            yield return isPair ? char.ConvertToUtf32(text[i], text[++i]) : text[i];
        }
    }

    public static int Length(string text)
    {
        int length = text.Length;
        foreach (char unit in text)
        {
            length -= char.IsLowSurrogate(unit) ? 1 : 0;
        }

        return length;
    }

    /// <summary>The last code point of a string, as a string.</summary>
    public static string Last(string text) =>
        text.Substring(text.Length - (text.Length > 1 && char.IsLowSurrogate(text[text.Length - 1]) ? 2 : 1));

    public static string Hex(string text)
    {
        var line = new LineBuffer();
        line.AppendHex(text);
        return line.ToString();
    }

    /// <summary>Reads code points in hex separated by single spaces, or "-" for the empty string.</summary>
    public static bool TryParse(ReadOnlySpan<byte> hex, out string text)
    {
        text = "";
        if (hex.Length == 1 && hex[0] == '-')
        {
            return true;
        }

        Span<char> units = hex.Length <= 512 ? stackalloc char[hex.Length + 2] : new char[hex.Length + 2];
        int count = 0;
        int value = 0;
        int digits = 0;
        for (int i = 0; i <= hex.Length; i++)
        {
            if (i < hex.Length && hex[i] != ' ')
            {
                int digit = HexDigit(hex[i]);
                value = (value << 4) | digit;
                if (digit < 0 || value > 0x10FFFF)
                {
                    return false;
                }

                digits++;
                continue;
            }

            if (digits == 0)
            {
                return false;
            }

            if (value >= 0x10000)
            {
                units[count++] = (char)(0xD800 + ((value - 0x10000) >> 10));
                units[count++] = (char)(0xDC00 + (value & 0x3FF));
            }
            else
            {
                units[count++] = (char)value;
            }

            value = digits = 0;
        }

        text = new string(units.Slice(0, count));
        return true;
    }

    private static int HexDigit(byte unit) =>
        unit >= '0' && unit <= '9' ? unit - '0' :
        unit >= 'A' && unit <= 'F' ? unit - 'A' + 10 :
        unit >= 'a' && unit <= 'f' ? unit - 'a' + 10 : -1;
}

/// <summary>A growing buffer that lines of ASCII or UTF-8 text are put together in.</summary>
internal sealed class LineBuffer
{
    private byte[] _bytes = new byte[256];

    public int Length { get; private set; }

    public ReadOnlySpan<byte> Written => _bytes.AsSpan(0, Length);

    public ReadOnlyMemory<byte> Memory => _bytes.AsMemory(0, Length);

    public void Clear() => Length = 0;

    /// <summary>Drops what was appended after a length.</summary>
    public void Truncate(int length) => Length = length;

    public void Append(char ascii)
    {
        Reserve(1);
        _bytes[Length++] = (byte)ascii;
    }

    public void Append(ReadOnlySpan<char> text)
    {
        Reserve(text.Length * 3);
        Length += Encoding.UTF8.GetBytes(text, _bytes.AsSpan(Length));
    }

    public void Append(int number)
    {
        Reserve(11);
        number.TryFormat(_bytes.AsSpan(Length), out int written);
        Length += written;
    }

    public void AppendHex(string text)
    {
        if (text.Length == 0)
        {
            Append('-');
            return;
        }

        Reserve(text.Length * 7);
        for (int i = 0; i < text.Length; i++)
        {
            if (i != 0)
            {
                _bytes[Length++] = (byte)' ';
            }

            int point = text[i];
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                point = char.ConvertToUtf32(text[i], text[++i]);
            }

            for (int shift = point > 0xFFFFF ? 20 : point > 0xFFFF ? 16 : 12; shift >= 0; shift -= 4)
            {
                _bytes[Length++] = (byte)"0123456789ABCDEF"[(point >> shift) & 15];
            }
        }
    }

    /// <summary>Two strings of one request or log line.</summary>
    public void AppendPair(string first, string second)
    {
        AppendHex(first);
        Append(" ; ");
        AppendHex(second);
    }

    public override string ToString() => Encoding.UTF8.GetString(Written);

    private void Reserve(int more)
    {
        if (_bytes.Length - Length < more)
        {
            Array.Resize(ref _bytes, Math.Max(_bytes.Length * 2, Length + more));
        }
    }
}
