using System.Security.Cryptography;

namespace Xuthenticator.Core.Security;

public sealed record PasswordOptions
{
    public int Length { get; init; } = 20;

    public bool IncludeUppercase { get; init; } = true;

    public bool IncludeLowercase { get; init; } = true;

    public bool IncludeDigits { get; init; } = true;

    public bool IncludeSymbols { get; init; } = true;

    public bool ExcludeAmbiguous { get; init; } = true;
}

/// <summary>
/// Cryptographically secure password generator. Guarantees at least one character from every selected class.
/// </summary>
public static class PasswordGenerator
{
    public const int MinLength = 8;
    public const int MaxLength = 64;

    private const string Lowercase = "abcdefghijklmnopqrstuvwxyz";
    private const string Uppercase = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Digits = "0123456789";
    private const string Symbols = "!@#$%^&*()-_=+[]{};:,.?";
    private const string Ambiguous = "Il1O0o";

    public static string Generate(PasswordOptions? options = null)
    {
        options ??= new PasswordOptions();

        if (options.Length is < MinLength or > MaxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(options), $"Length must be between {MinLength} and {MaxLength}.");
        }

        var sets = new List<string>(4);
        if (options.IncludeLowercase)
        {
            sets.Add(Filter(Lowercase, options.ExcludeAmbiguous));
        }

        if (options.IncludeUppercase)
        {
            sets.Add(Filter(Uppercase, options.ExcludeAmbiguous));
        }

        if (options.IncludeDigits)
        {
            sets.Add(Filter(Digits, options.ExcludeAmbiguous));
        }

        if (options.IncludeSymbols)
        {
            sets.Add(Symbols);
        }

        if (sets.Count == 0)
        {
            throw new InvalidOperationException("Select at least one character type.");
        }

        var pool = string.Concat(sets);
        var chars = new char[options.Length];
        var index = 0;

        // One character from each selected class first, so every class is represented.
        foreach (var set in sets)
        {
            chars[index++] = set[RandomNumberGenerator.GetInt32(set.Length)];
        }

        while (index < chars.Length)
        {
            chars[index++] = pool[RandomNumberGenerator.GetInt32(pool.Length)];
        }

        // Fisher-Yates shuffle with a cryptographic RNG.
        for (var i = chars.Length - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        return new string(chars);
    }

    private static string Filter(string set, bool excludeAmbiguous)
    {
        if (!excludeAmbiguous)
        {
            return set;
        }

        return new string(set.Where(ch => !Ambiguous.Contains(ch, StringComparison.Ordinal)).ToArray());
    }
}
