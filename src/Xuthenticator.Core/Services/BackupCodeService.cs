using System.Text;
using System.Text.RegularExpressions;
using Xuthenticator.Core.Icons;
using Xuthenticator.Core.Models;

namespace Xuthenticator.Core.Services;

/// <summary>
/// Parsing, validation and normalization for backup-code entries.
/// Manual input treats every non-empty line as one code; uploaded text is parsed with heuristics that strip
/// bullets and numbering, split list separators and skip instruction prose.
/// </summary>
public static partial class BackupCodeService
{
    public const int MaxCodes = 500;
    public const int MaxCodeLength = 128;
    public const int MaxNameLength = 128;
    public const int MaxAccountLength = 256;

    private static readonly char[] ListSeparators = [',', ';', '\t', '|'];

    [GeneratedRegex(@"^\s*(?:[-*•·‣▪◦–—]+)\s*", RegexOptions.CultureInvariant)]
    private static partial Regex BulletPrefix();

    [GeneratedRegex(@"^\s*(?:\(\d{1,3}\)|\d{1,3}[\.\):])\s*", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPrefix();

    [GeneratedRegex(@"^\s*(?:backup\s+)?codes?\s*#?\s*\d{0,3}\s*[:\-\.\)]\s*", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CodeWordPrefix();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRun();

    public static void Normalize(BackupCodeEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.Name = (entry.Name ?? string.Empty).Trim();
        entry.Account = (entry.Account ?? string.Empty).Trim();
        entry.Icon = IconValue.Normalize(entry.Icon);
        entry.SourceFileName = RecoveryContentService.SanitizeFileName(entry.SourceFileName);
        entry.Codes = NormalizeCodes(entry.Codes);
    }

    private static List<string> NormalizeCodes(IEnumerable<string>? codes)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (codes is not null)
        {
            foreach (var raw in codes)
            {
                var code = (raw ?? string.Empty).Trim();
                if (code.Length == 0 || code.Length > MaxCodeLength)
                {
                    continue;
                }

                if (seen.Add(code))
                {
                    result.Add(code);
                    if (result.Count >= MaxCodes)
                    {
                        break;
                    }
                }
            }
        }

        return result;
    }

    public static bool TryValidate(BackupCodeEntry entry, out string error)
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

        if (entry.Codes is null || entry.Codes.Count == 0)
        {
            error = "Enter at least one backup code.";
            return false;
        }

        if (entry.Codes.Count > MaxCodes)
        {
            error = $"You can store up to {MaxCodes} backup codes per entry.";
            return false;
        }

        foreach (var code in entry.Codes)
        {
            if (string.IsNullOrWhiteSpace(code) || code.Length > MaxCodeLength)
            {
                error = $"Each backup code must be {MaxCodeLength} characters or fewer.";
                return false;
            }
        }

        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Manual input: each non-empty trimmed line is one code and internal spaces are preserved.
    /// Exact duplicates are dropped and at most <see cref="MaxCodes"/> codes are kept.
    /// </summary>
    public static List<string> ParseManual(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in SplitLines(text))
        {
            var code = raw.Trim();
            if (code.Length == 0 || code.Length > MaxCodeLength)
            {
                continue;
            }

            if (seen.Add(code))
            {
                result.Add(code);
                if (result.Count >= MaxCodes)
                {
                    break;
                }
            }
        }

        return result;
    }

    /// <summary>Validates raw manual input before saving, returning an error message or null.</summary>
    public static string? ValidateManualInput(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "Enter at least one backup code.";
        }

        var count = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in SplitLines(text))
        {
            var code = raw.Trim();
            if (code.Length == 0)
            {
                continue;
            }

            if (code.Length > MaxCodeLength)
            {
                return $"Each backup code must be {MaxCodeLength} characters or fewer.";
            }

            if (seen.Add(code))
            {
                count++;
            }
        }

        if (count == 0)
        {
            return "Enter at least one backup code.";
        }

        if (count > MaxCodes)
        {
            return $"You can store up to {MaxCodes} backup codes per entry.";
        }

        return null;
    }

    /// <summary>
    /// Extracts backup codes from text read out of an uploaded file (PDF, TXT, MD, ...).
    /// Strips bullets, numbering and list separators, keeps code-like tokens and skips instruction prose.
    /// </summary>
    public static List<string> ParseExtractedText(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawLine in SplitLines(text))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            line = StripLinePrefix(line);
            if (line.Length == 0)
            {
                continue;
            }

            var tokens = line.Split(ListSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var rawToken in tokens)
            {
                var token = CleanToken(rawToken);
                if (!IsCodeLike(token))
                {
                    continue;
                }

                if (seen.Add(token))
                {
                    result.Add(token);
                    if (result.Count >= MaxCodes)
                    {
                        return result;
                    }
                }
            }
        }

        return result;
    }

    private static IEnumerable<string> SplitLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');

    private static string StripLinePrefix(string line)
    {
        var previous = string.Empty;
        while (line.Length > 0 && !string.Equals(line, previous, StringComparison.Ordinal))
        {
            previous = line;
            line = BulletPrefix().Replace(line, string.Empty).Trim();
            line = NumberPrefix().Replace(line, string.Empty).Trim();
            line = CodeWordPrefix().Replace(line, string.Empty).Trim();
        }

        return line;
    }

    private static string CleanToken(string raw)
    {
        var token = raw.Trim().Trim('"', '\'', '`', '“', '”', '‘', '’', '[', ']', '(', ')', '{', '}').Trim();
        token = WhitespaceRun().Replace(token, " ");
        token = token.TrimEnd('.', '。').Trim();
        return token.Trim('"', '\'', '`', '“', '”', '‘', '’', '[', ']', '(', ')', '{', '}').Trim();
    }

    private static bool IsCodeLike(string token)
    {
        if (token.Length < 4 || token.Length > MaxCodeLength)
        {
            return false;
        }

        var groups = token.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (groups.Length == 0 || groups.Length > 4)
        {
            return false;
        }

        var alnum = 0;
        var hasLetter = false;
        var hasDigit = false;
        var hasLower = false;
        var hasHyphen = false;
        foreach (var ch in token)
        {
            if (char.IsLetter(ch))
            {
                hasLetter = true;
                if (char.IsLower(ch))
                {
                    hasLower = true;
                }

                alnum++;
            }
            else if (char.IsDigit(ch))
            {
                hasDigit = true;
                alnum++;
            }
            else if (ch is '-' or '_')
            {
                hasHyphen = true;
            }
            else if (ch != ' ')
            {
                return false;
            }
        }

        if (alnum < 4)
        {
            return false;
        }

        if (groups.Length > 1)
        {
            foreach (var group in groups)
            {
                var chars = 0;
                foreach (var ch in group)
                {
                    if (char.IsLetterOrDigit(ch))
                    {
                        chars++;
                    }
                }

                if (chars < 2 || chars > 16)
                {
                    return false;
                }
            }
        }

        // Letter-only tokens must be uppercase or contain a hyphen (e.g. "ABCD-EFGH"); this filters out prose words.
        if (hasLetter && !hasDigit && (hasLower || !hasHyphen && groups.Length == 1 && token.Length < 6))
        {
            return false;
        }

        if (!hasLetter && !hasDigit && !hasHyphen)
        {
            return false;
        }

        return true;
    }
}
