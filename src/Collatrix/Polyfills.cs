// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

#if !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices
{
    // The compiler looks these up by name; .NET Framework does not have them.

    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    internal sealed class SkipLocalsInitAttribute : Attribute
    {
    }

    internal static class IsExternalInit
    {
    }
}
#endif
