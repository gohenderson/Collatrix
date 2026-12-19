// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;

namespace Collatrix;

/// <summary>
/// A collation element: one weight per level and the variable flag (SPEC.md section 1), with the
/// mark that begins a new element group (section 5.1.4). A weight of 0 is ignorable at its level.
/// </summary>
public readonly struct CollationElement : IEquatable<CollationElement>
{
    private const byte VariableBit = 1;
    private const byte GroupBit = 2;

    internal readonly uint W1;
    internal readonly uint W2;
    internal readonly uint W3;
    internal readonly uint W4;
    private readonly byte _marks;

    /// <summary>Makes an element from its weights and marks.</summary>
    public CollationElement(
        uint primary,
        uint secondary,
        uint tertiary,
        uint quaternary = 0,
        bool isVariable = false,
        bool beginsGroup = false)
    {
        W1 = primary;
        W2 = secondary;
        W3 = tertiary;
        W4 = quaternary;
        _marks = (byte)((isVariable ? VariableBit : 0) | (beginsGroup ? GroupBit : 0));
    }

    /// <summary>The level 1 weight.</summary>
    public uint Primary => W1;

    /// <summary>The level 2 weight.</summary>
    public uint Secondary => W2;

    /// <summary>The level 3 weight.</summary>
    public uint Tertiary => W3;

    /// <summary>The level 4 weight.</summary>
    public uint Quaternary => W4;

    /// <summary>Whether the table marks the element as variable.</summary>
    public bool IsVariable => (_marks & VariableBit) != 0;

    /// <summary>Whether the element is the first of an element group.</summary>
    public bool BeginsGroup => (_marks & GroupBit) != 0;

    internal CollationElement WithBeginsGroup(bool beginsGroup) =>
        new(W1, W2, W3, W4, IsVariable, beginsGroup);

    /// <inheritdoc/>
    public bool Equals(CollationElement other) =>
        W1 == other.W1 && W2 == other.W2 && W3 == other.W3 && W4 == other.W4 && _marks == other._marks;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is CollationElement other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() =>
        unchecked((int)((((W1 * 31) + W2) * 31 + W3) * 31 + W4) * 31 + _marks);

    /// <summary>Whether two elements have the same weights and marks.</summary>
    public static bool operator ==(CollationElement left, CollationElement right) => left.Equals(right);

    /// <summary>Whether two elements differ in a weight or a mark.</summary>
    public static bool operator !=(CollationElement left, CollationElement right) => !left.Equals(right);

    /// <summary>The element as a table file writes it, always with four weights.</summary>
    public override string ToString() =>
        "[" + (IsVariable ? "*" : "") + (BeginsGroup ? "+" : IsVariable ? "" : ".")
        + W1.ToString("X4") + "." + W2.ToString("X4") + "." + W3.ToString("X4") + "." + W4.ToString("X4") + "]";
}
