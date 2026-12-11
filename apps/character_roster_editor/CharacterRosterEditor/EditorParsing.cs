using System;
using System.Globalization;
using System.Text;

namespace CharacterRosterEditor;

/// <summary>Strict parsing for values typed into the editor's grids and text boxes.</summary>
internal static class EditorParsing
{
    public static bool TryParseUnsigned(object? value, uint max, out uint parsed)
    {
        parsed = 0;
        var text = value?.ToString()?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        return uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out parsed) && parsed <= max;
    }

    /// <summary>Parses hex text (whitespace and '-' ignored) into exactly <paramref name="byteCount"/> bytes.</summary>
    public static bool TryParseHexBytes(string? text, int byteCount, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        var builder = new StringBuilder();
        foreach (var c in text ?? string.Empty)
        {
            if (char.IsWhiteSpace(c) || c == '-')
            {
                continue;
            }

            if (!Uri.IsHexDigit(c))
            {
                return false;
            }

            builder.Append(c);
        }

        if (builder.Length != byteCount * 2)
        {
            return false;
        }

        var result = new byte[byteCount];
        for (var i = 0; i < byteCount; i++)
        {
            result[i] = byte.Parse(builder.ToString(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        bytes = result;
        return true;
    }

    public static string ToHex(byte[] bytes, bool spaced = false)
    {
        var hex = BitConverter.ToString(bytes);
        return spaced ? hex.Replace("-", " ") : hex.Replace("-", string.Empty);
    }
}
