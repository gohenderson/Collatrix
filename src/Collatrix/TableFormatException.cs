// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;

namespace Collatrix;

/// <summary>A table that cannot be loaded, with the line at fault where there is one.</summary>
public sealed class TableFormatException : Exception
{
    internal TableFormatException(string message, int line = 0, Exception? cause = null)
        : base(line > 0 ? "Line " + line + ": " + message : message, cause)
    {
        Line = line;
    }

    /// <summary>The line number, counted from 1, or 0 when no single line is at fault.</summary>
    public int Line { get; }
}
