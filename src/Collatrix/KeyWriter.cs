// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;

namespace Collatrix;

/// <summary>Lays out a sort key (SPEC.md section 6), counting the bytes that do not fit.</summary>
internal ref struct KeyWriter
{
    private readonly Span<byte> _destination;

    public KeyWriter(Span<byte> destination)
    {
        _destination = destination;
        Needed = 0;
    }

    public int Needed { get; private set; }

    public void WriteWeights(scoped ReadOnlySpan<uint> weights, int width)
    {
        int at = Needed;
        Needed = checked(at + (weights.Length * width));
        if (Needed > _destination.Length)
        {
            return;
        }

        var bytes = _destination.Slice(at, Needed - at);
        switch (width)
        {
            case 1:
                for (int i = 0; i < weights.Length && i < bytes.Length; i++)
                {
                    bytes[i] = (byte)weights[i];
                }

                break;

            case 2:
                foreach (uint weight in weights)
                {
                    bytes[1] = (byte)weight;
                    bytes[0] = (byte)(weight >> 8);
                    bytes = bytes.Slice(2);
                }

                break;

            default:
                foreach (uint weight in weights)
                {
                    bytes[3] = (byte)weight;
                    bytes[2] = (byte)(weight >> 8);
                    bytes[1] = (byte)(weight >> 16);
                    bytes[0] = (byte)(weight >> 24);
                    bytes = bytes.Slice(4);
                }

                break;
        }
    }

    /// <summary>Ends a level with a weight of 0, which is smaller than any weight in a list.</summary>
    public void WriteSeparator(int width)
    {
        for (int i = 0; i < width; i++)
        {
            WriteByte(0);
        }
    }

    public void WriteCodePoint(int codePoint)
    {
        WriteByte((byte)(codePoint >> 16));
        WriteByte((byte)(codePoint >> 8));
        WriteByte((byte)codePoint);
    }

    private void WriteByte(byte value)
    {
        if (Needed < _destination.Length)
        {
            _destination[Needed] = value;
        }

        Needed++;
    }
}
