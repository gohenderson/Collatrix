// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Collatrix.TableGenerator;

/// <summary>One configuration of a run file (generator SPEC.md section 3).</summary>
internal sealed class Configuration
{
    public string Id = "";
    public string HostTag = "";
    public string HostSettings = "";
    public string? HostSettingsShifted;
    public Decomposition EngineDecomposition;
    public string Verify = "3";
    public string? Base;

    /// <summary>The width of the primaries, or 0 for what section 6.2 chooses.</summary>
    public int PrimaryWidth;

    /// <summary>The completely ignorable code point that the contraction test puts between parts, or -1 for the default of 5.7.</summary>
    public int Ignorable = -1;
    public List<int>? Repertoire;
    public List<string> Seeds = new();
    public List<string> Corpus = new();
    public string FirstAnchor = "a";
    public string SecondAnchor = "b";

    public string DecompositionName => EngineDecomposition.ToString().ToLowerInvariant();
}

/// <summary>A run file, read and checked before any probe is made.</summary>
internal sealed class RunFile
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly string _path;

    private RunFile(string path)
    {
        _path = path;
    }

    public List<Configuration> Configurations { get; } = new();

    public string Sha256 { get; private set; } = "";

    public static RunFile Read(string path)
    {
        var run = new RunFile(path);
        run.Parse();
        return run;
    }

    private void Parse()
    {
        string[] lines = ReadLines(_path);
        Sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(_path)));
        var ids = new HashSet<string>();
        Configuration? current = null;
        var keys = new HashSet<string>();
        int number = 0;
        foreach (string raw in lines)
        {
            number++;
            int comment = raw.IndexOf('#');
            string line = (comment < 0 ? raw : raw.Substring(0, comment)).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            int space = line.IndexOfAny(new[] { ' ', '\t' });
            string key = space < 0 ? line : line.Substring(0, space);
            string value = space < 0 ? "" : line.Substring(space).Trim();
            if (current is null)
            {
                if (key != "config" || !IsId(value) || !ids.Add(value))
                {
                    throw Fault(number, "expected \"config\" and an ID that is not used yet");
                }

                current = new Configuration { Id = value };
                keys.Clear();
            }
            else if (key == "end")
            {
                foreach (string required in new[] { "host-tag", "host-settings", "engine-decomposition" })
                {
                    if (!keys.Contains(required))
                    {
                        throw Fault(number, "configuration " + current.Id + " has no " + required);
                    }
                }

                if (current.Base is not null && current.PrimaryWidth != 0)
                {
                    throw Fault(number, "configuration " + current.Id + " has the primary width of its base and may not set one");
                }

                Configurations.Add(current);
                current = null;
            }
            else if (!keys.Add(key))
            {
                throw Fault(number, "the key " + key + " appears a second time");
            }
            else
            {
                SetValue(current, key, value, number);
            }
        }

        if (current is not null)
        {
            throw Fault(number, "configuration " + current.Id + " has no end");
        }

        if (Configurations.Count == 0)
        {
            throw Fault(0, "there is no configuration");
        }
    }

    private void SetValue(Configuration configuration, string key, string value, int line)
    {
        switch (key)
        {
            case "host-tag": configuration.HostTag = value; break;
            case "host-settings": configuration.HostSettings = value; break;
            case "host-settings-shifted": configuration.HostSettingsShifted = value; break;
            case "engine-decomposition":
                configuration.EngineDecomposition = value switch
                {
                    "none" => Decomposition.None,
                    "canonical" => Decomposition.Canonical,
                    "full" => Decomposition.Full,
                    _ => throw Fault(line, "engine-decomposition is none, canonical or full"),
                };
                break;
            case "verify":
                configuration.Verify = value is "3" or "I" ? value : throw Fault(line, "verify is 3 or I");
                break;
            case "base":
                configuration.Base = Configurations.Exists(other => other.Id == value)
                    ? value
                    : throw Fault(line, "base " + value + " is not an earlier configuration");
                break;
            case "repertoire": configuration.Repertoire = ReadRepertoire(Locate(value, line)); break;
            case "seeds": configuration.Seeds = ReadSeeds(Locate(value, line)); break;
            case "corpus":
                foreach (string text in ReadLines(Locate(value, line)))
                {
                    if (text.Length != 0)
                    {
                        configuration.Corpus.Add(text);
                    }
                }

                break;
            case "anchors":
                string[] anchors = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (anchors.Length != 2 || anchors[0] == anchors[1])
                {
                    throw Fault(line, "anchors are two different code points");
                }

                configuration.FirstAnchor = CodePointText.Of(ParsePoint(anchors[0], _path, line));
                configuration.SecondAnchor = CodePointText.Of(ParsePoint(anchors[1], _path, line));
                break;
            case "ignorable":
                configuration.Ignorable = ParsePoint(value, _path, line);
                break;
            case "primary-width":
                configuration.PrimaryWidth = value switch
                {
                    "16" => 16,
                    "32" => 32,
                    _ => throw Fault(line, "primary-width is 16 or 32"),
                };
                break;
            default: throw Fault(line, "the key " + key + " is unknown");
        }
    }

    /// <summary>Paths in a run file are relative to the folder it is in.</summary>
    private string Locate(string value, int line)
    {
        string path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_path))!, value);
        return File.Exists(path) ? path : throw Fault(line, "the file " + value + " cannot be read");
    }

    private static List<int> ReadRepertoire(string path)
    {
        var points = new SortedSet<int>();
        ForEachToken(path, (tokens, line) =>
        {
            foreach (string token in tokens)
            {
                int dots = token.IndexOf("..", StringComparison.Ordinal);
                int first = ParsePoint(dots < 0 ? token : token.Substring(0, dots), path, line);
                int last = dots < 0 ? first : ParsePoint(token.Substring(dots + 2), path, line);
                if (last < first)
                {
                    throw new InputFault(path, line, "a range begins above its end");
                }

                for (int point = first; point <= last; point++)
                {
                    points.Add(point);
                }
            }
        });

        // Unpaired surrogates cannot be sent as text, so no repertoire has them.
        points.RemoveWhere(point => point is >= 0xD800 and <= 0xDFFF);
        return new List<int>(points);
    }

    private static List<string> ReadSeeds(string path)
    {
        var seeds = new List<string>();
        ForEachToken(path, (tokens, line) =>
        {
            var seed = new StringBuilder();
            foreach (string token in tokens)
            {
                seed.Append(CodePointText.Of(ParsePoint(token, path, line)));
            }

            seeds.Add(seed.ToString());
        });
        return seeds;
    }

    private static void ForEachToken(string path, Action<string[], int> use)
    {
        int number = 0;
        foreach (string raw in ReadLines(path))
        {
            number++;
            int comment = raw.IndexOf('#');
            string line = comment < 0 ? raw : raw.Substring(0, comment);
            string[] tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length != 0)
            {
                use(tokens, number);
            }
        }
    }

    private static int ParsePoint(string hex, string path, int line) =>
        int.TryParse(hex, System.Globalization.NumberStyles.AllowHexSpecifier, null, out int point)
            && point is >= 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF)
            ? point
            : throw new InputFault(path, line, "\"" + hex + "\" is not a code point that can be sent");

    private static string[] ReadLines(string path)
    {
        try
        {
            string text = StrictUtf8.GetString(File.ReadAllBytes(path)).TrimStart('\uFEFF');
            return text.Replace("\r\n", "\n").Split('\n');
        }
        catch (Exception fault) when (fault is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new InputFault(path, 0, fault.Message);
        }
    }

    private static bool IsId(string text)
    {
        foreach (char unit in text)
        {
            if (!char.IsAsciiLetterOrDigit(unit) && unit is not ('-' or '_'))
            {
                return false;
            }
        }

        return text.Length != 0;
    }

    private InputFault Fault(int line, string message) => new(_path, line, message);
}
