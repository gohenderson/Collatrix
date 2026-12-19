// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;

namespace Collatrix;

/// <summary>
/// Steps through a string's collation elements and tells which units of the original string each
/// came from (SPEC.md section 9). Dispose it when done; it may hold a pooled buffer.
/// </summary>
public ref struct ElementIterator
{
    private ElementReader _reader;
    private CollationElement _current;

    internal ElementIterator(BoundTable table, ReadOnlySpan<char> text)
    {
        _reader = new ElementReader(table, text, 0, default);
        _current = default;
    }

    /// <summary>The element the iterator is at, after the per-element steps of section 5.</summary>
    public readonly CollationElement Current => _current;

    /// <summary>The index of the first unit that the element's mapping consumed.</summary>
    public readonly int Start => _reader.Start;

    /// <summary>The index just past the last unit that the element's mapping consumed.</summary>
    public readonly int End => _reader.End;

    /// <summary>Moves to the next element; false at the end of the string.</summary>
    public bool MoveNext() => _reader.NextElement(out _current);

    /// <summary>Gives back any pooled buffer.</summary>
    public void Dispose() => _reader.Dispose();
}
