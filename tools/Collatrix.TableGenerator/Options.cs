// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace Collatrix.TableGenerator;

/// <summary>The options of a run (generator SPEC.md section 12).</summary>
internal sealed class Options
{
    /// <summary>The adapter's command line, or empty to work from the probe logs alone.</summary>
    public List<string> Adapter = new();
    public int Processes = 4;
    public string UnicodeFolder = "";
    public bool Gzip;

    /// <summary>The expansion depth limit D of section 5.4.</summary>
    public int Depth = 32;

    /// <summary>The block size limit P of section 5.7.</summary>
    public int PairBlock = 2000;

    /// <summary>The least number of code points left to the implicit weights together (section 6.4).</summary>
    public int ImplicitPart = 256;

    /// <summary>The number of code points outside the repertoire to check (section 5.11).</summary>
    public int OutsideSample = 1000;

    /// <summary>One in how many logged probes is sent again (section 9.2).</summary>
    public int RepeatEvery = 100;
}
