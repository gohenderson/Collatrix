// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;

namespace Collatrix;

/// <summary>How many levels take part in a comparison (SPEC.md section 7).</summary>
public enum Strength
{
    /// <summary>Level 1 only.</summary>
    Primary = 1,

    /// <summary>Levels 1 and 2.</summary>
    Secondary = 2,

    /// <summary>Levels 1 to 3.</summary>
    Tertiary = 3,

    /// <summary>Levels 1 to 4: level 4 exists in a 4-level table, or with the shifted setting.</summary>
    Quaternary = 4,

    /// <summary>All of them, then the canonically decomposed code points.</summary>
    Identical = 5,
}

/// <summary>How a string is decomposed before lookup (SPEC.md section 3).</summary>
public enum Decomposition
{
    /// <summary>The code points are used as they are.</summary>
    None,

    /// <summary>Normalization form NFD.</summary>
    Canonical,

    /// <summary>Normalization form NFKD.</summary>
    Full,
}

/// <summary>The run-time settings (SPEC.md section 7). A new object holds the defaults.</summary>
public sealed class CollationSettings
{
    /// <summary>How many levels take part. The default is <see cref="Strength.Tertiary"/>.</summary>
    public Strength Strength { get; set; } = Strength.Tertiary;

    /// <summary>How strings are decomposed. The default is <see cref="Decomposition.Canonical"/>.</summary>
    public Decomposition Decomposition { get; set; } = Decomposition.Canonical;

    /// <summary>Whether variable elements move to the quaternary level; 3-level tables only.</summary>
    public bool Shifted { get; set; }

    /// <summary>Replaces the table's <c>@backwards 2</c> when it is not null.</summary>
    public bool? Backwards { get; set; }

    internal void Check(int tableLevels)
    {
        if (Strength < Strength.Primary || Strength > Strength.Identical)
        {
            throw new ArgumentException("The strength is not one of the values 1 to 5.");
        }

        if (Decomposition < Decomposition.None || Decomposition > Decomposition.Full)
        {
            throw new ArgumentException("The decomposition is not none, canonical or full.");
        }

        if (Shifted && tableLevels != 3)
        {
            throw new ArgumentException("The shifted setting needs a table with 3 levels.");
        }
    }
}
