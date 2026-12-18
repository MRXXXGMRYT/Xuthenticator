using System.Text;

namespace Xuthenticator.Core.Services;

/// <summary>A saved login reduced to the non-secret metadata used for prompt matching.</summary>
public sealed record PasswordPromptCandidate(Guid Id, string Name, string Account);

/// <summary>Non-secret context of the focused password field for ranking saved logins.</summary>
public sealed record PasswordPromptContext(string WindowTitle, string ProcessName, string FieldName, string FieldAutomationId);

/// <summary>
/// Orders saved logins for the optional password-field prompt. Matching uses only entry names and accounts
/// against the focused window title, process name and field labels; passwords are never part of scoring.
/// </summary>
public static class PasswordPromptMatcher
{
    public const int DefaultMaxResults = 8;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "with", "your", "you", "our", "www", "http", "https", "com", "net", "org",
        "io", "co", "app", "or", "to", "of", "on", "in", "at", "by", "is", "my", "me", "we", "it",
        "login", "signin", "sign", "log", "password", "passwd", "pwd", "passcode", "account", "user",
        "username", "email", "page", "home", "browser", "profile", "window", "field", "input", "text",
        "box", "edit", "new", "tab", "untitled",
    };

    /// <summary>
    /// Returns the best matching saved logins (up to <paramref name="maxResults"/>), best match first.
    /// When nothing matches, entries are returned in stable alphabetical order so the user can still pick one.
    /// </summary>
    public static IReadOnlyList<PasswordPromptCandidate> Rank(
        IEnumerable<PasswordPromptCandidate> candidates,
        PasswordPromptContext context,
        int maxResults = DefaultMaxResults)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(context);
        if (maxResults <= 0)
        {
            return [];
        }

        var titleRaw = (context.WindowTitle ?? string.Empty).Trim().ToLowerInvariant();
        var processRaw = NormalizeProcessName(context.ProcessName);
        var titleTokens = Tokenize(context.WindowTitle);
        var fieldTokens = Tokenize($"{context.FieldName} {context.FieldAutomationId}");

        var scored = new List<(PasswordPromptCandidate Candidate, int Score, string SortKey)>();
        foreach (var candidate in candidates)
        {
            if (candidate is null)
            {
                continue;
            }

            var score = Score(candidate, titleRaw, processRaw, titleTokens, fieldTokens);
            scored.Add((candidate, score, SortKey(candidate)));
        }

        return scored
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.SortKey, StringComparer.Ordinal)
            .ThenBy(item => item.Candidate.Id)
            .Take(maxResults)
            .Select(item => item.Candidate)
            .ToList();
    }

    private static int Score(
        PasswordPromptCandidate candidate,
        string titleRaw,
        string processRaw,
        HashSet<string> titleTokens,
        HashSet<string> fieldTokens)
    {
        var score = 0;
        var nameLower = (candidate.Name ?? string.Empty).Trim().ToLowerInvariant();
        var accountLower = (candidate.Account ?? string.Empty).Trim().ToLowerInvariant();

        if (nameLower.Length > 0)
        {
            if (nameLower.Length >= 3 && titleRaw.Contains(nameLower, StringComparison.Ordinal))
            {
                score += 120;
            }

            var nameCompact = Compact(nameLower);
            var processCompact = Compact(processRaw);
            if (nameCompact.Length >= 2 &&
                (processRaw == nameLower || processCompact == nameCompact || processRaw == nameCompact))
            {
                score += 100;
            }

            foreach (var token in Tokenize(nameLower))
            {
                if (token.Length >= 3 && processRaw.Contains(token, StringComparison.Ordinal))
                {
                    score += 25;
                }

                if (titleTokens.Contains(token))
                {
                    score += 30;
                }

                if (fieldTokens.Contains(token))
                {
                    score += 15;
                }
            }
        }

        if (accountLower.Length > 0)
        {
            if (accountLower.Length >= 3 && titleRaw.Contains(accountLower, StringComparison.Ordinal))
            {
                score += 140;
            }

            var at = accountLower.IndexOf('@');
            if (at > 0)
            {
                var local = accountLower[..at];
                if (local.Length >= 3)
                {
                    if (titleTokens.Contains(local))
                    {
                        score += 45;
                    }
                    else if (titleRaw.Contains(local, StringComparison.Ordinal))
                    {
                        score += 15;
                    }
                }

                var domain = accountLower[(at + 1)..];
                foreach (var token in Tokenize(domain))
                {
                    if (titleTokens.Contains(token))
                    {
                        score += 20;
                    }
                }
            }
            else
            {
                foreach (var token in Tokenize(accountLower))
                {
                    if (token.Length >= 3 && titleTokens.Contains(token))
                    {
                        score += 15;
                    }
                }
            }
        }

        return score;
    }

    private static string SortKey(PasswordPromptCandidate candidate)
    {
        var name = (candidate.Name ?? string.Empty).Trim().ToLowerInvariant();
        var account = (candidate.Account ?? string.Empty).Trim().ToLowerInvariant();
        var display = name.Length > 0 ? name : account;
        return display + "\u001f" + account;
    }

    private static string NormalizeProcessName(string? processName)
    {
        var value = (processName ?? string.Empty).Trim().ToLowerInvariant();
        if (value.EndsWith(".exe", StringComparison.Ordinal))
        {
            value = value[..^4];
        }

        return value;
    }

    private static string Compact(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    private static HashSet<string> Tokenize(string? text)
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(text))
        {
            return tokens;
        }

        var current = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                current.Append(char.ToLowerInvariant(ch));
            }
            else
            {
                Flush(current, tokens);
            }
        }

        Flush(current, tokens);
        return tokens;
    }

    private static void Flush(StringBuilder current, HashSet<string> tokens)
    {
        if (current.Length == 0)
        {
            return;
        }

        var token = current.ToString();
        current.Clear();
        if (token.Length >= 2 && !StopWords.Contains(token))
        {
            tokens.Add(token);
        }
    }
}
