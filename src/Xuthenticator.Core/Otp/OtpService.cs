using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Xuthenticator.Core.Models;

namespace Xuthenticator.Core.Otp;

/// <summary>
/// RFC 4226 (HOTP) and RFC 6238 (TOTP) code generation.
/// </summary>
public static class OtpService
{
    public const int DefaultPeriod = 30;
    public const int DefaultDigits = 6;

    public static readonly int[] AllowedPeriods = [15, 30, 60];
    public static readonly int[] AllowedDigits = [6, 8];

    public static string Generate(AuthEntry entry, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return entry.Kind switch
        {
            OtpKind.Totp => GenerateTotp(entry, utcNow),
            OtpKind.Hotp => GenerateHotp(entry),
            _ => throw new ArgumentOutOfRangeException(nameof(entry), "Unknown OTP kind."),
        };
    }

    public static string GenerateTotp(AuthEntry entry, DateTimeOffset utcNow)
    {
        var step = GetTotpStep(entry.Period, utcNow);
        return GenerateTotpForStep(entry, step);
    }

    public static string GenerateTotpForStep(AuthEntry entry, long step)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var key = Base32.Decode(entry.Secret);
        return GenerateHotp(key, step, entry.Algorithm, entry.Digits);
    }

    public static string GenerateHotp(AuthEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var key = Base32.Decode(entry.Secret);
        return GenerateHotp(key, entry.Counter, entry.Algorithm, entry.Digits);
    }

    public static string GenerateHotp(ReadOnlySpan<byte> key, long counter, OtpAlgorithm algorithm, int digits)
    {
        if (key.IsEmpty)
        {
            throw new ArgumentException("The key cannot be empty.", nameof(key));
        }

        if (counter < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(counter), "The counter cannot be negative.");
        }

        if (digits is not (6 or 8))
        {
            throw new ArgumentOutOfRangeException(nameof(digits), "Only 6 or 8 digit codes are supported.");
        }

        Span<byte> counterBytes = stackalloc byte[8];
        var value = (ulong)counter;
        for (var i = 7; i >= 0; i--)
        {
            counterBytes[i] = (byte)(value & 0xFF);
            value >>= 8;
        }

        Span<byte> hash = stackalloc byte[64];
        int hashLength;
        switch (algorithm)
        {
            case OtpAlgorithm.Sha1:
                hashLength = HMACSHA1.HashData(key, counterBytes, hash);
                break;
            case OtpAlgorithm.Sha256:
                hashLength = HMACSHA256.HashData(key, counterBytes, hash);
                break;
            case OtpAlgorithm.Sha512:
                hashLength = HMACSHA512.HashData(key, counterBytes, hash);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(algorithm), "Unsupported OTP algorithm.");
        }

        var offset = hash[hashLength - 1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24)
                     | ((hash[offset + 1] & 0xFF) << 16)
                     | ((hash[offset + 2] & 0xFF) << 8)
                     | (hash[offset + 3] & 0xFF);

        var modulus = 1_000_000;
        if (digits == 8)
        {
            modulus = 100_000_000;
        }

        var otp = binary % modulus;
        return otp.ToString(digits == 6 ? "D6" : "D8", CultureInfo.InvariantCulture);
    }

    public static long GetTotpStep(int period, DateTimeOffset utcNow)
    {
        if (period <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(period), "The period must be positive.");
        }

        var seconds = utcNow.ToUnixTimeSeconds();
        return seconds >= 0 ? seconds / period : (seconds - period + 1) / period;
    }

    /// <summary>
    /// Seconds displayed for the current code: starts at <paramref name="period"/> and counts down to 1.
    /// </summary>
    public static int GetRemainingSeconds(int period, DateTimeOffset utcNow)
    {
        var periodMs = period * 1000L;
        var elapsedMs = PositiveMod(utcNow.ToUnixTimeMilliseconds(), periodMs);
        return period - (int)(elapsedMs / 1000L);
    }

    /// <summary>
    /// Fraction of the current period still remaining (1.0 at the start, approaching 0.0 at the end).
    /// </summary>
    public static double GetRemainingFraction(int period, DateTimeOffset utcNow)
    {
        var periodMs = period * 1000L;
        var elapsedMs = PositiveMod(utcNow.ToUnixTimeMilliseconds(), periodMs);
        return 1.0 - (double)elapsedMs / periodMs;
    }

    /// <summary>
    /// Groups a code for display: 6 digits become "123 456", 8 digits become "1234 5678".
    /// </summary>
    public static string FormatForDisplay(string code)
    {
        if (string.IsNullOrEmpty(code) || code.Length < 2)
        {
            return code ?? string.Empty;
        }

        var half = code.Length / 2;
        return string.Concat(code.AsSpan(0, half), " ", code.AsSpan(half));
    }

    public static string AlgorithmLabel(OtpAlgorithm algorithm) => algorithm switch
    {
        OtpAlgorithm.Sha1 => "SHA1",
        OtpAlgorithm.Sha256 => "SHA256",
        OtpAlgorithm.Sha512 => "SHA512",
        _ => algorithm.ToString(),
    };

    public static string AlgorithmParameter(OtpAlgorithm algorithm) => AlgorithmLabel(algorithm);

    public static bool TryParseAlgorithm(string? value, out OtpAlgorithm algorithm)
    {
        algorithm = OtpAlgorithm.Sha1;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        switch (value.Trim().Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant())
        {
            case "SHA1":
                algorithm = OtpAlgorithm.Sha1;
                return true;
            case "SHA256":
                algorithm = OtpAlgorithm.Sha256;
                return true;
            case "SHA512":
                algorithm = OtpAlgorithm.Sha512;
                return true;
            default:
                return false;
        }
    }

    private static long PositiveMod(long value, long modulus)
    {
        var result = value % modulus;
        return result < 0 ? result + modulus : result;
    }
}
