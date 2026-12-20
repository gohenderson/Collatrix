// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace Collatrix.TableGenerator;

/// <summary>What the report says about a configuration (generator SPEC.md section 9.4).</summary>
internal sealed class Findings
{
    public int PrimaryClasses;
    public int HiddenAtoms;
    public int Expansions;
    public int CompletelyIgnorable;
    public long ContractionsTested;
    public int ContractionsFound;
    public int ContractionsOnlyFromSeeds;
    public int PrefixContexts;

    /// <summary>The pairs of 5.8 that are written as contractions.</summary>
    public int PrevowelPairs;
    public int VariableCodePoints;

    /// <summary>Things worth telling that do not stop the table from being conforming.</summary>
    public List<string> Notes { get; } = new();

    /// <summary>What no table can reproduce, or the generator could not model.</summary>
    public List<string> Contradictions { get; } = new();

    public void Contradict(string text) => Contradictions.Add(text);
}
