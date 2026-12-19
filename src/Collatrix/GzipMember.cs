// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at
// https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.IO.Compression;

namespace Collatrix;

/// <summary>Gzip storage of table files: one member holding the whole text (SPEC.md section 2.4).</summary>
internal static class GzipMember
{
    private const int SmallestMember = 18;
    private static readonly uint[] CrcOfByte = MakeCrcTable();

    public static bool IsGzip(ReadOnlySpan<byte> data) => data.Length >= 2 && data[0] == 0x1F && data[1] == 0x8B;

    public static byte[] Decompress(ReadOnlySpan<byte> data)
    {
        if (data.Length < SmallestMember)
        {
            throw new TableFormatException("The gzip data is too short to hold a member.");
        }

        byte[] text;
        try
        {
            using var input = new MemoryStream(data.ToArray());
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            text = output.ToArray();
        }
        catch (Exception cause) when (cause is InvalidDataException or IOException)
        {
            throw new TableFormatException("The gzip data does not decompress.", 0, cause);
        }

        // What GZipStream verifies differs between runtimes, so the trailer is compared here.
        var trailer = data.Slice(data.Length - 8);
        if (LittleEndian(trailer) != Crc32(text) || LittleEndian(trailer.Slice(4)) != (uint)text.Length)
        {
            throw new TableFormatException("The gzip checksum or length does not match the text.");
        }

        return text;
    }

    public static byte[] Compress(byte[] text)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(text, 0, text.Length);
        }

        return output.ToArray();
    }

    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint remainder = uint.MaxValue;
        foreach (byte value in data)
        {
            remainder = (remainder >> 8) ^ CrcOfByte[(byte)(remainder ^ value)];
        }

        return ~remainder;
    }

    private static uint LittleEndian(ReadOnlySpan<byte> bytes) =>
        bytes[0] | ((uint)bytes[1] << 8) | ((uint)bytes[2] << 16) | ((uint)bytes[3] << 24);

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint value = 0; value < 256; value++)
        {
            uint remainder = value;
            for (int bit = 0; bit < 8; bit++)
            {
                remainder = (remainder & 1) != 0 ? (remainder >> 1) ^ 0xEDB88320u : remainder >> 1;
            }

            table[value] = remainder;
        }

        return table;
    }
}
