// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Text;

namespace Collatrix.Tests;

/// <summary>Runs named tests and counts them; a test fails by throwing.</summary>
internal sealed class Check
{
    private readonly string? _only;

    public Check(string? only)
    {
        _only = only;
    }

    public int Passed { get; private set; }

    public List<string> Failures { get; } = new();

    public void Test(string name, Action body)
    {
        if (_only is not null && name.IndexOf(_only, StringComparison.OrdinalIgnoreCase) < 0)
        {
            return;
        }

        try
        {
            body();
            Passed++;
        }
        catch (Exception fault)
        {
            Failures.Add(name);
            Console.WriteLine("FAILED  " + name);
            Console.WriteLine("        " + (fault is CheckFailure ? fault.Message : fault.ToString()));
        }
    }

    public static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new CheckFailure(message);
        }
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new CheckFailure(what + ": expected " + expected + ", got " + actual);
        }
    }

    /// <summary>The string for code points written in hex, as the test files write them.</summary>
    public static string Text(string hex)
    {
        var text = new StringBuilder();
        foreach (string point in hex.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            Append(text, Convert.ToInt32(point, 16));
        }

        return text.ToString();
    }

    public static string Text(IEnumerable<int> points)
    {
        var text = new StringBuilder();
        foreach (int point in points)
        {
            Append(text, point);
        }

        return text.ToString();
    }

    public static string Hex(string text)
    {
        var hex = new StringBuilder();
        foreach (char unit in text)
        {
            hex.Append(hex.Length == 0 ? "" : " ").Append(((int)unit).ToString("X4"));
        }

        return hex.ToString();
    }

    private static void Append(StringBuilder text, int point)
    {
        if (point >= 0x10000)
        {
            text.Append((char)(0xD800 + ((point - 0x10000) >> 10)));
            text.Append((char)(0xDC00 + (point & 0x3FF)));
        }
        else
        {
            text.Append((char)point);
        }
    }
}

internal sealed class CheckFailure : Exception
{
    public CheckFailure(string message)
        : base(message)
    {
    }
}
