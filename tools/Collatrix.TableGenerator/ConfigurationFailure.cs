// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;

namespace Collatrix.TableGenerator;

/// <summary>Ends one configuration and not the run (generator SPEC.md sections 2.4 and 13).</summary>
internal sealed class ConfigurationFailure : Exception
{
    public ConfigurationFailure(string message)
        : base(message)
    {
    }
}

/// <summary>A run file, data file or option at fault, found before any probe.</summary>
internal sealed class InputFault : Exception
{
    public InputFault(string file, int line, string message)
        : base(file + (line > 0 ? ", line " + line : "") + ": " + message)
    {
    }
}
