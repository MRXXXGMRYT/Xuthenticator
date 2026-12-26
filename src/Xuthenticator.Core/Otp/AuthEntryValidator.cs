using Xuthenticator.Core.Icons;
using Xuthenticator.Core.Models;

namespace Xuthenticator.Core.Otp;

/// <summary>
/// Shared validation rules for authenticator entries (UI editors and imports).
/// </summary>
public static class AuthEntryValidator
{
    public const int MinSecretBytes = 5;
    public const int MaxSecretBytes = 128;
    public const int MaxNameLength = 128;
    public const int MaxAccountLength = 256;

    public static bool TryValidate(AuthEntry entry, out string error)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (string.IsNullOrWhiteSpace(entry.Account))
        {
            error = "Account is required.";
            return false;
        }

        if (entry.Account.Length > MaxAccountLength)
        {
            error = $"Account must be {MaxAccountLength} characters or fewer.";
            return false;
        }

        if ((entry.Name?.Length ?? 0) > MaxNameLength)
        {
            error = $"Name must be {MaxNameLength} characters or fewer.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(entry.Secret))
        {
            error = "Key is required.";
            return false;
        }

        if (!Base32.TryDecode(entry.Secret, out var keyBytes, out var base32Error))
        {
            error = base32Error;
            return false;
        }

        if (keyBytes.Length < MinSecretBytes)
        {
            error = "The secret key is too short to be secure.";
            return false;
        }

        if (keyBytes.Length > MaxSecretBytes)
        {
            error = "The secret key is too long.";
            return false;
        }

        if (!Enum.IsDefined(entry.Kind))
        {
            error = "Unsupported code type.";
            return false;
        }

        if (!Enum.IsDefined(entry.Algorithm))
        {
            error = "Unsupported algorithm.";
            return false;
        }

        if (entry.Digits is not (6 or 8))
        {
            error = "Only 6 and 8 digit codes are supported.";
            return false;
        }

        if (entry.Kind == OtpKind.Totp && entry.Period is not (15 or 30 or 60))
        {
            error = "Refresh period must be 15, 30 or 60 seconds.";
            return false;
        }

        if (entry.Kind == OtpKind.Hotp && entry.Counter < 0)
        {
            error = "Counter cannot be negative.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Trims user-editable fields and normalizes the secret. Does not validate.
    /// </summary>
    public static void Normalize(AuthEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.Name = (entry.Name ?? string.Empty).Trim();
        entry.Account = (entry.Account ?? string.Empty).Trim();
        entry.Secret = Base32.Normalize(entry.Secret);
        entry.Icon = IconValue.Normalize(entry.Icon);
        if (entry.Kind == OtpKind.Totp)
        {
            entry.Counter = 0;
        }
    }
}
