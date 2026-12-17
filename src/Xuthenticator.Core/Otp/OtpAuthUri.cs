using System.Globalization;
using System.Text;
using Xuthenticator.Core.Models;

namespace Xuthenticator.Core.Otp;

/// <summary>
/// Parses and builds Key URI Format links: otpauth://totp/... and otpauth://hotp/...
/// </summary>
public static class OtpAuthUri
{
    public const string Scheme = "otpauth";

    public static bool TryParse(string? text, out AuthEntry? entry, out string error)
    {
        entry = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "The authenticator link is empty.";
            return false;
        }

        var trimmed = text.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase))
        {
            error = "This is not an otpauth:// link.";
            return false;
        }

        OtpKind kind;
        switch (uri.Host.ToLowerInvariant())
        {
            case "totp":
                kind = OtpKind.Totp;
                break;
            case "hotp":
                kind = OtpKind.Hotp;
                break;
            default:
                error = "Only time-based (totp) and counter-based (hotp) links are supported.";
                return false;
        }

        var query = ParseQuery(uri.Query);
        if (!query.TryGetValue("secret", out var secret) || string.IsNullOrWhiteSpace(secret))
        {
            error = "The link does not include a secret key.";
            return false;
        }

        var algorithm = OtpAlgorithm.Sha1;
        if (query.TryGetValue("algorithm", out var algorithmText) && !OtpService.TryParseAlgorithm(algorithmText, out algorithm))
        {
            error = "The link uses an unsupported algorithm.";
            return false;
        }

        var digits = OtpService.DefaultDigits;
        if (query.TryGetValue("digits", out var digitsText) &&
            (!int.TryParse(digitsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out digits) || digits is not (6 or 8)))
        {
            error = "The link must use 6 or 8 digit codes.";
            return false;
        }

        var period = OtpService.DefaultPeriod;
        var counter = 0L;

        if (kind == OtpKind.Totp)
        {
            if (query.TryGetValue("period", out var periodText) &&
                (!int.TryParse(periodText, NumberStyles.Integer, CultureInfo.InvariantCulture, out period) || period is not (15 or 30 or 60)))
            {
                error = "The link must use a 15, 30 or 60 second refresh period.";
                return false;
            }
        }
        else
        {
            if (!query.TryGetValue("counter", out var counterText) ||
                !long.TryParse(counterText, NumberStyles.Integer, CultureInfo.InvariantCulture, out counter) ||
                counter < 0)
            {
                error = "The counter-based link is missing a valid counter.";
                return false;
            }
        }

        string label;
        try
        {
            label = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')).Trim();
        }
        catch (UriFormatException)
        {
            error = "The account label in the link is malformed.";
            return false;
        }

        var labelIssuer = string.Empty;
        var account = label;
        var colon = label.IndexOf(':');
        if (colon >= 0)
        {
            labelIssuer = label[..colon].Trim();
            account = label[(colon + 1)..].Trim();
        }

        query.TryGetValue("issuer", out var issuerParam);
        var name = !string.IsNullOrWhiteSpace(issuerParam) ? issuerParam!.Trim() : labelIssuer;

        if (string.IsNullOrWhiteSpace(account))
        {
            error = "The link does not include an account name.";
            return false;
        }

        var candidate = new AuthEntry
        {
            Name = name,
            Account = account,
            Secret = Base32.Normalize(secret),
            Kind = kind,
            Algorithm = algorithm,
            Digits = digits,
            Period = kind == OtpKind.Totp ? period : OtpService.DefaultPeriod,
            Counter = kind == OtpKind.Hotp ? counter : 0,
        };

        if (!AuthEntryValidator.TryValidate(candidate, out error))
        {
            return false;
        }

        entry = candidate;
        return true;
    }

    public static AuthEntry Parse(string text)
    {
        if (!TryParse(text, out var entry, out var error))
        {
            throw new FormatException(error);
        }

        return entry!;
    }

    public static string Build(AuthEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!AuthEntryValidator.TryValidate(entry, out var error))
        {
            throw new ArgumentException(error, nameof(entry));
        }

        var name = (entry.Name ?? string.Empty).Trim();
        var account = entry.Account.Trim();
        var label = string.IsNullOrEmpty(name)
            ? Uri.EscapeDataString(account)
            : $"{Uri.EscapeDataString(name)}:{Uri.EscapeDataString(account)}";

        var kind = entry.Kind == OtpKind.Totp ? "totp" : "hotp";
        var builder = new StringBuilder();
        builder.Append("otpauth://").Append(kind).Append('/').Append(label);
        builder.Append("?secret=").Append(Uri.EscapeDataString(Base32.Normalize(entry.Secret)));

        if (!string.IsNullOrEmpty(name))
        {
            builder.Append("&issuer=").Append(Uri.EscapeDataString(name));
        }

        if (entry.Algorithm != OtpAlgorithm.Sha1)
        {
            builder.Append("&algorithm=").Append(OtpService.AlgorithmParameter(entry.Algorithm));
        }

        if (entry.Digits != OtpService.DefaultDigits)
        {
            builder.Append("&digits=").Append(entry.Digits.ToString(CultureInfo.InvariantCulture));
        }

        if (entry.Kind == OtpKind.Totp)
        {
            if (entry.Period != OtpService.DefaultPeriod)
            {
                builder.Append("&period=").Append(entry.Period.ToString(CultureInfo.InvariantCulture));
            }
        }
        else
        {
            builder.Append("&counter=").Append(entry.Counter.ToString(CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }

    internal static Dictionary<string, string> ParseQuery(string? query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(query))
        {
            return result;
        }

        var span = query.AsSpan();
        if (span[0] == '?')
        {
            span = span[1..];
        }

        foreach (var pair in span.ToString().Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            var rawKey = equals >= 0 ? pair[..equals] : pair;
            var rawValue = equals >= 0 ? pair[(equals + 1)..] : string.Empty;
            var key = DecodeQueryComponent(rawKey);
            var value = DecodeQueryComponent(rawValue);
            if (key.Length > 0)
            {
                result[key] = value;
            }
        }

        return result;
    }

    private static string DecodeQueryComponent(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value.Replace("+", " ", StringComparison.Ordinal));
        }
        catch (UriFormatException)
        {
            return value;
        }
    }
}
