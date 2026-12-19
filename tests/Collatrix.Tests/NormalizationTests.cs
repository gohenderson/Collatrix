// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace Collatrix.Tests;

/// <summary>
/// Section 3, seen from outside: a string decomposed by the engine must give the elements of the
/// string that the model decomposed beforehand, read with decomposition none. The table maps
/// nothing, so that each code point shows in its elements.
/// </summary>
internal static class NormalizationTests
{
    public static void Run(Check check)
    {
        var table = CollationTable.Load(Table("0061 ; [.1.1.1]"));
        var none = table.Bind(new CollationSettings { Decomposition = Decomposition.None });

        foreach (var decomposition in new[] { Decomposition.Canonical, Decomposition.Full })
        {
            var bound = table.Bind(new CollationSettings { Decomposition = decomposition });
            check.Test("every code point, " + decomposition, () =>
            {
                for (int point = 0; point <= 0x10FFFF; point++)
                {
                    Same(bound, none, Check.Text(new[] { point }), decomposition);
                }
            });

            check.Test("random strings of decomposable code points and marks, " + decomposition, () =>
            {
                var points = new List<int>(Model.Decomposable);
                for (int point = 0; point < 0x20000; point++)
                {
                    if (Model.ClassOf(point) != 0)
                    {
                        points.Add(point);
                        points.Add(point);
                    }
                }

                points.AddRange(new[] { 0x61, 0xD800, 0xDC00, 0x10400 });
                var random = new Random(3);
                for (int i = 0; i < 20000; i++)
                {
                    var chosen = new int[random.Next(1, i % 100 == 0 ? 120 : 10)];
                    for (int at = 0; at < chosen.Length; at++)
                    {
                        chosen[at] = points[random.Next(points.Count)];
                    }

                    Same(bound, none, Check.Text(chosen), decomposition);
                }
            });
        }

        check.Test("unpaired surrogates are code points and break a run of marks", () =>
        {
            foreach (string text in new[] { "\uD800", "\uDC00", "\uDC00\uD800", "a\u0301\uD800\u0323", "\uD800\uD800\uDC00" })
            {
                Same(table.Bind(), none, text, Decomposition.Canonical);
            }

            var mapped = CollationTable.Load(Table("D800 ; [.5.0.0]\nDC00 ; [.6.0.0]\n10000 ; [.7.0.0]")).Bind();
            var elements = mapped.Elements("\uD800\uD800\uDC00\uDC00".AsSpan());
            Check.Equal("5 7 6", elements[0].Primary + " " + elements[1].Primary + " " + elements[2].Primary, "primaries");
        });
    }

    public static byte[] Table(string lines) => System.Text.Encoding.UTF8.GetBytes("@format collatrix 0\n" + lines + "\n@end\n");

    private static void Same(BoundTable bound, BoundTable none, string text, Decomposition decomposition)
    {
        string normalized = Check.Text(Model.Normalize(text, decomposition));
        Check.True(
            bound.Elements(text.AsSpan()).AsSpan().SequenceEqual(none.Elements(normalized.AsSpan())),
            Check.Hex(text) + " decomposes wrongly");
    }
}
