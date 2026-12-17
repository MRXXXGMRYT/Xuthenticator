using System.Text;

namespace Xuthenticator.Core.Otp;

/// <summary>
/// RFC 4648 Base32 with tolerant input handling (spaces, dashes, lowercase and optional padding).
/// </summary>
public static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int MaxInputLength = 4096;

    /// <summary>
    /// Removes separators, padding and whitespace and uppercases the remaining characters.
    /// </summary>
    public static string Normalize(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (char.IsWhiteSpace(ch) || ch == '-' || ch == '=')
            {
                continue;
            }

            builder.Append(char.ToUpperInvariant(ch));
        }

        return builder.ToString();
    }

    public static string Encode(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return string.Empty;
        }

        var builder = new StringBuilder((data.Length * 8 + 4) / 5);
        var buffer = 0;
        var bitsLeft = 0;

        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;

            while (bitsLeft >= 5)
            {
                bitsLeft -= 5;
                builder.Append(Alphabet[(buffer >> bitsLeft) & 0x1F]);
            }
        }

        if (bitsLeft > 0)
        {
            builder.Append(Alphabet[(buffer << (5 - bitsLeft)) & 0x1F]);
        }

        return builder.ToString();
    }

    public static bool TryDecode(string? input, out byte[] bytes, out string error)
    {
        bytes = [];
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "The secret key is required.";
            return false;
        }

        var normalized = Normalize(input);
        if (normalized.Length == 0)
        {
            error = "The secret key is required.";
            return false;
        }

        if (normalized.Length > MaxInputLength)
        {
            error = "The secret key is too long.";
            return false;
        }

        var remainder = normalized.Length % 8;
        if (remainder is 1 or 3 or 6)
        {
            error = "The secret key is not valid Base32.";
            return false;
        }

        var output = new List<byte>(normalized.Length * 5 / 8);
        var buffer = 0;
        var bitsLeft = 0;

        foreach (var ch in normalized)
        {
            var value = ValueOf(ch);
            if (value < 0)
            {
                error = "The secret key contains characters that are not valid Base32.";
                return false;
            }

            buffer = (buffer << 5) | value;
            bitsLeft += 5;

            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                output.Add((byte)((buffer >> bitsLeft) & 0xFF));
            }
        }

        if (output.Count == 0)
        {
            error = "The secret key is too short.";
            return false;
        }

        bytes = [.. output];
        return true;
    }

    public static byte[] Decode(string? input)
    {
        if (!TryDecode(input, out var bytes, out var error))
        {
            throw new FormatException(error);
        }

        return bytes;
    }

    private static int ValueOf(char ch) => ch switch
    {
        >= 'A' and <= 'Z' => ch - 'A',
        >= '2' and <= '7' => ch - '2' + 26,
        _ => -1,
    };
}
