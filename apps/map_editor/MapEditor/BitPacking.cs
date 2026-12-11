using System;

namespace MapEditor;

/// <summary>
/// LSB-first packed bit arrays, as read by WROOT getbits(base, idx, width):
/// element <c>idx</c> starts at bit <c>idx * width</c> and is read upward.
/// For 2-bit fields element 0 is bits 0-1 of byte 0.
/// </summary>
internal static class BitPacking
{
    public static int Get(byte[] buffer, int offset, int index, int width)
    {
        ValidateWidth(width);
        var bitPosition = index * width;
        var value = 0;
        for (var i = 0; i < width; i++)
        {
            var bit = bitPosition + i;
            if (((buffer[offset + (bit >> 3)] >> (bit & 7)) & 1) != 0)
            {
                value |= 1 << i;
            }
        }

        return value;
    }

    public static void Set(byte[] buffer, int offset, int index, int width, int value)
    {
        ValidateWidth(width);
        var max = (1 << width) - 1;
        if (value < 0 || value > max)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, $"Value must be between 0 and {max}.");
        }

        var bitPosition = index * width;
        for (var i = 0; i < width; i++)
        {
            var bit = bitPosition + i;
            var byteIndex = offset + (bit >> 3);
            var mask = (byte)(1 << (bit & 7));
            if (((value >> i) & 1) != 0)
            {
                buffer[byteIndex] |= mask;
            }
            else
            {
                buffer[byteIndex] &= (byte)~mask;
            }
        }
    }

    /// <summary>Reads <paramref name="width"/> bits starting at bit <paramref name="shift"/> of a value.</summary>
    public static int Extract(int value, int shift, int width)
    {
        return (value >> shift) & ((1 << width) - 1);
    }

    /// <summary>Returns <paramref name="value"/> with the given bit range replaced.</summary>
    public static int Insert(int value, int shift, int width, int field)
    {
        var mask = ((1 << width) - 1) << shift;
        return (value & ~mask) | ((field << shift) & mask);
    }

    private static void ValidateWidth(int width)
    {
        if (width < 1 || width > 16)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }
    }
}
