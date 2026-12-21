// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;

namespace Collatrix.TableGenerator;

/// <summary>The engine's answer to what a probe asks: the relation of two strings.</summary>
internal sealed class EngineOrder
{
    private readonly BoundTable[] _byStrength;
    private readonly int _highest;

    /// <param name="table">The table to compare with.</param>
    /// <param name="decomposition">The engine's decomposition setting.</param>
    /// <param name="isShifted">The engine's shifted setting.</param>
    /// <param name="levels">The highest level to examine: "3", "4" or "I".</param>
    public EngineOrder(CollationTable table, Decomposition decomposition, bool isShifted, string levels)
    {
        _highest = levels == "I" ? Relation.Identical : levels[0] - '0';
        _byStrength = new BoundTable[_highest + 1];
        for (int strength = 1; strength <= _highest; strength++)
        {
            _byStrength[strength] = table.Bind(new CollationSettings
            {
                Strength = (Strength)strength,
                Decomposition = decomposition,
                Shifted = isShifted,
            });
        }
    }

    public int Compare(string first, string second) => _byStrength[_highest].Compare(first, second);

    public Relation Relate(string first, string second)
    {
        int order = Compare(first, second);
        if (order == 0)
        {
            return Relation.Equal;
        }

        int level = 1;
        while (level < _highest && _byStrength[level].Compare(first, second) == 0)
        {
            level++;
        }

        return new Relation(order, level);
    }
}
