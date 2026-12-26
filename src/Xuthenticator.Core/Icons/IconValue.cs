namespace Xuthenticator.Core.Icons;

/// <summary>
/// Canonical storage format for an entry icon:
///   ""                    default icon (Lucide user-round)
///   "service:&lt;slug&gt;"   one of the built-in <see cref="IconCatalog"/> logos
///   "custom:&lt;base64&gt;"  a user-uploaded PNG image (at most <see cref="MaxPngBytes"/> raw bytes)
/// </summary>
public static class IconValue
{
    public const string Default = "";
    public const string ServicePrefix = "service:";
    public const string CustomPrefix = "custom:";
    public const int MaxPngBytes = 128 * 1024;
    public const string DefaultLucide = "user-round";

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// Returns the canonical representation of an icon value. Unknown services, malformed values,
    /// oversized images and non-PNG payloads all fall back to the default icon ("").
    /// </summary>
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Default;
        }

        var value = raw.Trim();
        if (value.StartsWith(ServicePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var service = IconCatalog.Find(value[ServicePrefix.Length..]);
            return service is null ? Default : ServicePrefix + service.Id;
        }

        if (value.StartsWith(CustomPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return TryDecodeCustom(value[CustomPrefix.Length..], out var png)
                ? CustomPrefix + Convert.ToBase64String(png)
                : Default;
        }

        return Default;
    }

    public static bool IsDefault(string? value) => Normalize(value).Length == 0;

    public static bool IsService(string? value) => Normalize(value).StartsWith(ServicePrefix, StringComparison.Ordinal);

    public static bool IsCustom(string? value) => Normalize(value).StartsWith(CustomPrefix, StringComparison.Ordinal);

    /// <summary>Resolves a canonical or raw icon value to a catalog service, or null.</summary>
    public static ServiceIcon? GetService(string? value)
    {
        var normalized = Normalize(value);
        return normalized.StartsWith(ServicePrefix, StringComparison.Ordinal)
            ? IconCatalog.Find(normalized[ServicePrefix.Length..])
            : null;
    }

    /// <summary>Decodes a canonical or raw custom icon value into its validated PNG bytes.</summary>
    public static bool TryGetCustomPng(string? value, out byte[] png)
    {
        png = [];
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (!trimmed.StartsWith(CustomPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return TryDecodeCustom(trimmed[CustomPrefix.Length..], out png);
    }

    /// <summary>Builds a canonical custom icon value from raw PNG bytes, or returns "" when invalid.</summary>
    public static string FromCustomPng(byte[]? png) =>
        IsValidPng(png) ? CustomPrefix + Convert.ToBase64String(png!) : Default;

    public static bool IsValidPng(byte[]? bytes)
    {
        if (bytes is null || bytes.Length < 8 || bytes.Length > MaxPngBytes)
        {
            return false;
        }

        return bytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature);
    }

    private static bool TryDecodeCustom(string base64, out byte[] png)
    {
        png = [];
        if (string.IsNullOrWhiteSpace(base64))
        {
            return false;
        }

        byte[] decoded;
        try
        {
            decoded = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return false;
        }

        if (!IsValidPng(decoded))
        {
            return false;
        }

        png = decoded;
        return true;
    }
}
