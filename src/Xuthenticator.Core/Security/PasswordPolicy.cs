namespace Xuthenticator.Core.Security;

public sealed record PasswordStrength(int Score, string Label, double Fraction);

/// <summary>
/// Master password and backup password rules. Length is the primary requirement (NIST-style),
/// while the strength meter gives visual feedback for variety.
/// </summary>
public static class PasswordPolicy
{
    public const int MinMasterPasswordLength = 10;
    public const int MaxPasswordLength = 256;

    public static bool TryValidateMasterPassword(string? password, out string error)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(password))
        {
            error = "Enter a password.";
            return false;
        }

        if (password.Length < MinMasterPasswordLength)
        {
            error = $"Use at least {MinMasterPasswordLength} characters.";
            return false;
        }

        if (password.Length > MaxPasswordLength)
        {
            error = $"Use {MaxPasswordLength} characters or fewer.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public static bool TryValidateBackupPassword(string? password, out string error) =>
        TryValidateMasterPassword(password, out error);

    public static PasswordStrength EvaluateStrength(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return new PasswordStrength(0, "Too short", 0);
        }

        var pool = 0;
        var hasLower = false;
        var hasUpper = false;
        var hasDigit = false;
        var hasSymbol = false;
        var hasOther = false;

        foreach (var ch in password)
        {
            if (char.IsLower(ch))
            {
                hasLower = true;
            }
            else if (char.IsUpper(ch))
            {
                hasUpper = true;
            }
            else if (char.IsDigit(ch))
            {
                hasDigit = true;
            }
            else if (ch < 128)
            {
                hasSymbol = true;
            }
            else
            {
                hasOther = true;
            }
        }

        if (hasLower)
        {
            pool += 26;
        }

        if (hasUpper)
        {
            pool += 26;
        }

        if (hasDigit)
        {
            pool += 10;
        }

        if (hasSymbol)
        {
            pool += 33;
        }

        if (hasOther)
        {
            pool += 100;
        }

        var entropy = password.Length * Math.Log2(Math.Max(2, pool));

        // A long single repeated character should not look strong.
        var distinct = password.Distinct().Count();
        if (distinct <= 2 && password.Length >= 6)
        {
            entropy *= 0.4;
        }

        if (password.Length < MinMasterPasswordLength)
        {
            entropy = Math.Min(entropy, 34);
        }

        var score = entropy switch
        {
            < 36 => 0,
            < 56 => 1,
            < 76 => 2,
            < 100 => 3,
            _ => 4,
        };

        var label = score switch
        {
            0 => "Very weak",
            1 => "Weak",
            2 => "Fair",
            3 => "Strong",
            _ => "Very strong",
        };

        return new PasswordStrength(score, label, score / 4.0);
    }
}
