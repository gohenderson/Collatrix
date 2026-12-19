// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;

namespace Collatrix.TableTool;

internal static class Program
{
    private static int Main(string[] args) => TableCommands.Run(args, Console.Out, Console.Error);
}
