// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Text;

namespace Collatrix;

/// <summary>
/// A table file as written: its mappings, its directives, and for a delta table the changes it
/// asks for. Checks that need nothing but the text are made here (SPEC.md sections 2.1 and 2.2).
/// </summary>
internal sealed class TableText
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly Dictionary<DirectiveId, int> _statedAt = new();
    private int _line;
    private int _wideElementLine;
    private bool _ended;

    private TableText()
    {
    }

    public TableRules Rules { get; } = new();

    public Dictionary<MappingKey, CollationElement[]> Mappings { get; } = new();

    /// <summary>The lines of the <c>@remove</c> directives, by the mapping each names.</summary>
    public Dictionary<MappingKey, int> Removed { get; } = new();

    /// <summary>The lines of the <c>@unset</c> directives, by the directive each names.</summary>
    public Dictionary<DirectiveId, int> Unset { get; } = new();

    /// <summary>The text of <c>@base</c>, or null when this is a full table.</summary>
    public string? BaseText { get; private set; }

    /// <summary>The number given by <c>@base-mappings</c>, if the directive is there.</summary>
    public ulong? BaseMappings { get; private set; }

    public bool IsDelta => BaseText is not null;

    public bool States(DirectiveId id) => _statedAt.ContainsKey(id);

    public static TableText Parse(ReadOnlySpan<byte> data)
    {
        byte[]? decompressed = GzipMember.IsGzip(data) ? GzipMember.Decompress(data) : null;
        var text = new TableText();
        text.ParseLines(decompressed is null ? data : decompressed);
        return text;
    }

    /// <summary>The checks that depend on the number of levels, which may be stated anywhere.</summary>
    public void CheckLevels(int levels)
    {
        if (levels < TableRules.MaxLevels && _wideElementLine != 0)
        {
            throw new TableFormatException("A collation element has more weights than the table has levels.", _wideElementLine);
        }

        foreach (var stated in _statedAt)
        {
            if (stated.Key.Level > levels)
            {
                throw new TableFormatException(stated.Key + " names a level the table does not have.", stated.Value);
            }
        }

        foreach (var unset in Unset)
        {
            if (unset.Key.Level > levels)
            {
                throw new TableFormatException("@unset names a level the table does not have.", unset.Value);
            }
        }

        if (Rules.PositionLevel > levels)
        {
            throw new TableFormatException("@position names a level the table does not have.", LineOf("position"));
        }
    }

    public int LineOf(string directive) =>
        _statedAt.TryGetValue(new DirectiveId(directive), out int line) ? line : 0;

    private TableFormatException Fault(string message) => new(message, _line);

    private void ParseLines(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
        {
            data = data.Slice(3);
        }

        while (!data.IsEmpty)
        {
            _line++;
            int feed = data.IndexOf((byte)'\n');
            var line = feed < 0 ? data : data.Slice(0, feed);
            data = feed < 0 ? default : data.Slice(feed + 1);

            if (!line.IsEmpty && line[line.Length - 1] == '\r')
            {
                line = line.Slice(0, line.Length - 1);
            }

            int comment = line.IndexOf((byte)'#');
            if (comment >= 0)
            {
                line = line.Slice(0, comment);
            }

            if (line.IndexOf((byte)'\r') >= 0)
            {
                throw Fault("A carriage return stands inside the line.");
            }

            line = Trim(line);
            if (line.IsEmpty)
            {
                continue;
            }

            if (_ended)
            {
                throw Fault("There is text after @end.");
            }

            if (line[0] == '@')
            {
                ParseDirective(line);
            }
            else
            {
                ParseMapping(line);
            }
        }

        CheckWhole();
    }

    private void CheckWhole()
    {
        if (!_ended)
        {
            throw new TableFormatException("The table has no @end line; the file may have been cut short.");
        }

        if (LineOf("format") == 0)
        {
            throw new TableFormatException("The table has no @format line.");
        }

        if (IsDelta)
        {
            foreach (var removed in Removed)
            {
                if (Mappings.ContainsKey(removed.Key))
                {
                    throw new TableFormatException("The same code points are both removed and mapped.", removed.Value);
                }
            }

            foreach (var unset in Unset)
            {
                if (States(unset.Key))
                {
                    throw new TableFormatException(unset.Key + " is both set and unset.", unset.Value);
                }
            }
        }
        else
        {
            if (Removed.Count != 0 || Unset.Count != 0 || BaseMappings is not null)
            {
                throw new TableFormatException("@remove, @unset and @base-mappings belong to a table with @base.");
            }

            CheckLevels(Rules.Levels);
        }
    }

    // Mapping lines.

    private void ParseMapping(ReadOnlySpan<byte> line)
    {
        int semicolon = line.IndexOf((byte)';');
        if (semicolon < 0)
        {
            throw Fault("A mapping needs a semicolon after its code points.");
        }

        var key = ParseKey(line.Slice(0, semicolon));
        var elements = ParseElements(Trim(line.Slice(semicolon + 1)));
        if (Mappings.ContainsKey(key))
        {
            throw Fault("The same code points are mapped a second time.");
        }

        Mappings.Add(key, elements);
    }

    private MappingKey ParseKey(ReadOnlySpan<byte> text)
    {
        int bar = text.IndexOf((byte)'|');
        if (bar < 0)
        {
            return new MappingKey(ParsePoints(text));
        }

        var before = ParsePoints(text.Slice(0, bar));
        var points = ParsePoints(text.Slice(bar + 1));
        if (points.Length != 1)
        {
            throw Fault("The right side of a prefix context is one code point.");
        }

        return new MappingKey(points, before);
    }

    private int[] ParsePoints(ReadOnlySpan<byte> text)
    {
        var points = new List<int>(4);
        while (NextToken(ref text, out var token))
        {
            points.Add(ParsePoint(token));
        }

        if (points.Count == 0)
        {
            throw Fault("Code points are missing.");
        }

        return points.ToArray();
    }

    private CollationElement[] ParseElements(ReadOnlySpan<byte> text)
    {
        if (text.IsEmpty)
        {
            throw Fault("The mapping has no collation elements.");
        }

        var elements = new List<CollationElement>(4);
        while (!text.IsEmpty)
        {
            int close = text.IndexOf((byte)']');
            if (text[0] != '[' || close < 0)
            {
                throw Fault("A collation element is written in square brackets.");
            }

            elements.Add(ParseElement(text.Slice(1, close - 1), elements.Count == 0));
            text = Trim(text.Slice(close + 1));
        }

        return elements.ToArray();
    }

    private CollationElement ParseElement(ReadOnlySpan<byte> text, bool isFirst)
    {
        bool isVariable = false;
        bool beginsGroup = false;
        if (text.Length >= 2 && text[0] == '*' && text[1] == '+')
        {
            isVariable = beginsGroup = true;
            text = text.Slice(2);
        }
        else if (text.Length >= 1 && text[0] is (byte)'.' or (byte)'*' or (byte)'+')
        {
            isVariable = text[0] == '*';
            beginsGroup = text[0] == '+';
            text = text.Slice(1);
        }
        else
        {
            throw Fault("A collation element begins with one of the flags . * + *+");
        }

        Span<uint> weights = stackalloc uint[TableRules.MaxLevels];
        weights.Clear();
        int count = 0;
        while (true)
        {
            if (count == TableRules.MaxLevels)
            {
                throw Fault("A collation element has more weights than a table can have levels.");
            }

            int dot = text.IndexOf((byte)'.');
            weights[count++] = ParseWeight(dot < 0 ? text : text.Slice(0, dot));
            if (dot < 0)
            {
                break;
            }

            text = text.Slice(dot + 1);
        }

        if (count == TableRules.MaxLevels && _wideElementLine == 0)
        {
            _wideElementLine = _line;
        }

        // A + on the first element changes nothing, so it is not kept.
        return new CollationElement(weights[0], weights[1], weights[2], weights[3], isVariable, beginsGroup && !isFirst);
    }

    // Directive lines.

    private void ParseDirective(ReadOnlySpan<byte> line)
    {
        int space = line.IndexOfAny((byte)' ', (byte)'\t');
        var nameBytes = space < 0 ? line.Slice(1) : line.Slice(1, space - 1);
        var argument = space < 0 ? default : Trim(line.Slice(space));
        string name = Ascii(nameBytes);

        switch (name)
        {
            case "remove":
                var removed = ParseKey(argument);
                if (Removed.ContainsKey(removed))
                {
                    throw Fault("The same code points are removed a second time.");
                }

                Removed.Add(removed, _line);
                return;

            case "unset":
                var unset = ParseUnset(argument);
                if (Unset.ContainsKey(unset))
                {
                    throw Fault(unset + " is unset a second time.");
                }

                Unset.Add(unset, _line);
                return;

            case "backwards-chars":
                if (!NextToken(ref argument, out var levelToken))
                {
                    throw Fault("@backwards-chars needs a level and code points.");
                }

                int level = ParseLevel(levelToken);
                State(new DirectiveId(name, level));
                Rules.BackwardsChars[level] = ParseSet(argument);
                return;

            case "implicitweights":
                _statedAt[new DirectiveId(name)] = _line;
                Rules.ImplicitRanges.Add(ParseImplicitRange(argument));
                return;
        }

        State(new DirectiveId(name));
        ParseValue(name, argument);
    }

    private void State(DirectiveId id)
    {
        if (_statedAt.ContainsKey(id))
        {
            throw Fault(id + " appears a second time.");
        }

        _statedAt.Add(id, _line);
    }

    private void ParseValue(string name, ReadOnlySpan<byte> argument)
    {
        switch (name)
        {
            case "format":
                if (!NextToken(ref argument, out var kind) || Ascii(kind) != "collatrix"
                    || !NextToken(ref argument, out var version) || Ascii(version) != "0" || !argument.IsEmpty)
                {
                    throw Fault("The format is not \"collatrix 0\".");
                }

                break;

            case "source":
                Rules.Source = FreeText(argument);
                break;

            case "base":
                BaseText = FreeText(argument);
                break;

            case "base-mappings":
                BaseMappings = ParseCount(argument);
                break;

            case "levels":
                Rules.Levels = Choose(argument, "3", "4") + 3;
                break;

            case "unmapped":
                if (!NextToken(ref argument, out var rule) || Ascii(rule) != "uca")
                {
                    throw Fault("@unmapped knows only the value uca.");
                }

                if (!argument.IsEmpty)
                {
                    Rules.UnmappedBase = ParseWeight(argument);
                    if (Rules.UnmappedBase > uint.MaxValue - (CodePoints.Last >> 15))
                    {
                        throw Fault("The base leaves no room for the implicit weights above it.");
                    }
                }

                break;

            case "compare":
            case "key":
                Choose(argument, "levels");
                break;

            case "backwards":
                Choose(argument, "2");
                Rules.Backwards = true;
                break;

            case "contractions":
                Rules.Discontiguous = Choose(argument, "contiguous", "discontiguous") == 1;
                break;

            case "case-first":
                Rules.CaseFirst = (CaseFirst)Choose(argument, "off", "lower", "upper");
                break;

            case "position":
                Rules.PositionLevel = ParseLevel(argument);
                break;

            case "reorder-prevowels":
                int semicolon = argument.IndexOf((byte)';');
                Rules.Prevowels = ParseSet(semicolon < 0 ? argument : argument.Slice(0, semicolon));
                Rules.PrevowelFollowers = semicolon < 0 ? null : ParseSet(argument.Slice(semicolon + 1));
                break;

            case "reorder-leads":
                Rules.LeadMap = ParseLeadMap(argument);
                break;

            case "variable-top":
                Rules.VariableTop = ParseWeight(argument);
                break;

            case "han-core":
                Rules.HanCore = ParseSet(argument);
                break;

            case "han-other":
                Rules.HanOther = ParseSet(argument);
                break;

            case "end":
                if (!argument.IsEmpty)
                {
                    throw Fault("@end takes no argument.");
                }

                _ended = true;
                break;

            default:
                throw Fault("The directive @" + name + " is unknown.");
        }
    }

    private DirectiveId ParseUnset(ReadOnlySpan<byte> argument)
    {
        if (!NextToken(ref argument, out var nameToken))
        {
            throw Fault("@unset needs the name of a directive.");
        }

        string name = Ascii(nameToken);
        int level = 0;
        if (name == "backwards-chars")
        {
            level = ParseLevel(argument);
        }
        else if (!argument.IsEmpty)
        {
            throw Fault("@unset takes a level only for backwards-chars.");
        }

        var id = new DirectiveId(name, level);
        if (Array.IndexOf(TableRules.Inheritable, id) < 0)
        {
            throw Fault("\"" + name + "\" is not a directive that can be unset.");
        }

        return id;
    }

    private byte[] ParseLeadMap(ReadOnlySpan<byte> argument)
    {
        var map = TableRules.IdentityLeadMap();
        var isSource = new bool[256];
        var isTarget = new bool[256];
        int pairs = 0;
        while (NextToken(ref argument, out var token))
        {
            int arrow = token.IndexOf((byte)'>');
            if (arrow < 0)
            {
                throw Fault("@reorder-leads is written in pairs XX>YY.");
            }

            uint from = ParseHex(token.Slice(0, arrow), 0xFF, "a lead byte");
            uint to = ParseHex(token.Slice(arrow + 1), 0xFF, "a lead byte");
            if (from == 0 || to == 0)
            {
                throw Fault("@reorder-leads cannot move lead byte 00 or move another to it.");
            }

            if (isSource[from] || isTarget[to])
            {
                throw Fault("@reorder-leads uses a lead byte twice on one side.");
            }

            isSource[from] = isTarget[to] = true;
            map[from] = (byte)to;
            pairs++;
        }

        if (pairs == 0 || !isSource.AsSpan().SequenceEqual(isTarget))
        {
            throw Fault("@reorder-leads is not a permutation of lead bytes.");
        }

        return map;
    }

    private ImplicitRange ParseImplicitRange(ReadOnlySpan<byte> argument)
    {
        int semicolon = argument.IndexOf((byte)';');
        if (semicolon < 0)
        {
            throw Fault("@implicitweights is written A..B; BASE.");
        }

        var range = ParseRange(Trim(argument.Slice(0, semicolon)));
        return new ImplicitRange(range.First, range.Last, ParseWeight(Trim(argument.Slice(semicolon + 1))));
    }

    private CodePointSet ParseSet(ReadOnlySpan<byte> text)
    {
        var ranges = new List<CodePointRange>();
        while (NextToken(ref text, out var token))
        {
            ranges.Add(ParseRange(token));
        }

        if (ranges.Count == 0)
        {
            throw Fault("A set of code points is empty.");
        }

        return new CodePointSet(ranges);
    }

    private CodePointRange ParseRange(ReadOnlySpan<byte> token)
    {
        int dots = token.IndexOf((byte)'.');
        if (dots < 0)
        {
            int only = ParsePoint(token);
            return new CodePointRange(only, only);
        }

        if (dots + 1 >= token.Length || token[dots + 1] != '.')
        {
            throw Fault("A range is written A..B.");
        }

        int first = ParsePoint(token.Slice(0, dots));
        int last = ParsePoint(token.Slice(dots + 2));
        if (first > last)
        {
            throw Fault("A range begins above its end.");
        }

        return new CodePointRange(first, last);
    }

    // Tokens and numbers.

    private int ParseLevel(ReadOnlySpan<byte> token)
    {
        if (token.Length != 1 || token[0] < '1' || token[0] > '0' + TableRules.MaxLevels)
        {
            throw Fault("A level is a number from 1 to the number of levels.");
        }

        return token[0] - '0';
    }

    private ulong ParseCount(ReadOnlySpan<byte> token)
    {
        ulong value = 0;
        foreach (byte digit in token)
        {
            if (digit < '0' || digit > '9' || value > uint.MaxValue)
            {
                throw Fault("The number of mappings is not a decimal number, or is too large.");
            }

            value = (value * 10) + (ulong)(digit - '0');
        }

        if (token.IsEmpty)
        {
            throw Fault("@base-mappings needs a number.");
        }

        return value;
    }

    private int ParsePoint(ReadOnlySpan<byte> token) => (int)ParseHex(token, CodePoints.Last, "a code point");

    private uint ParseWeight(ReadOnlySpan<byte> token) => ParseHex(token, uint.MaxValue, "a weight");

    private uint ParseHex(ReadOnlySpan<byte> token, uint largest, string what)
    {
        ulong value = 0;
        foreach (byte unit in token)
        {
            int digit =
                unit >= '0' && unit <= '9' ? unit - '0' :
                unit >= 'A' && unit <= 'F' ? unit - 'A' + 10 :
                unit >= 'a' && unit <= 'f' ? unit - 'a' + 10 : -1;
            value = (value << 4) | (uint)digit;
            if (digit < 0 || value > largest)
            {
                throw Fault("Expected " + what + " in hexadecimal, no larger than " + largest.ToString("X") + ".");
            }
        }

        if (token.IsEmpty)
        {
            throw Fault("Expected " + what + " in hexadecimal.");
        }

        return (uint)value;
    }

    private int Choose(ReadOnlySpan<byte> argument, params string[] values)
    {
        int index = Array.IndexOf(values, Ascii(argument));
        return index >= 0 ? index : throw Fault("The value is not one of: " + string.Join(", ", values) + ".");
    }

    private string FreeText(ReadOnlySpan<byte> text)
    {
        try
        {
            return StrictUtf8.GetString(text.ToArray());
        }
        catch (ArgumentException)
        {
            throw Fault("The text is not valid UTF-8.");
        }
    }

    // Bytes outside ASCII become '?', which no name or value contains.
    private static string Ascii(ReadOnlySpan<byte> text) => Encoding.ASCII.GetString(text.ToArray());

    private static bool IsSpace(byte unit) => unit is (byte)' ' or (byte)'\t';

    private static ReadOnlySpan<byte> Trim(ReadOnlySpan<byte> text)
    {
        int start = 0;
        int end = text.Length;
        while (start < end && IsSpace(text[start]))
        {
            start++;
        }

        while (end > start && IsSpace(text[end - 1]))
        {
            end--;
        }

        return text.Slice(start, end - start);
    }

    /// <summary>Takes the next token, and the whitespace around it, off the front of the text.</summary>
    private static bool NextToken(ref ReadOnlySpan<byte> text, out ReadOnlySpan<byte> token)
    {
        text = Trim(text);
        int length = text.IndexOfAny((byte)' ', (byte)'\t');
        token = length < 0 ? text : text.Slice(0, length);
        text = Trim(text.Slice(token.Length));
        return !token.IsEmpty;
    }
}
