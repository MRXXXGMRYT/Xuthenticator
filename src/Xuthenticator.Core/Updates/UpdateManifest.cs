using System.Globalization;
using System.Text.Json;

namespace Xuthenticator.Core.Updates;

/// <summary>A downloadable file attached to a GitHub release.</summary>
public sealed record UpdateAsset(string Name, string DownloadUrl, long Size);

/// <summary>Latest non-prerelease GitHub release parsed into the pieces the updater needs.</summary>
public sealed record ReleaseInfo(Version Version, string TagName, string HtmlUrl, IReadOnlyList<UpdateAsset> Assets);

/// <summary>
/// Pure helpers for the GitHub release update feed: version parsing/comparison, release JSON parsing,
/// installer asset selection and SHA256SUMS.txt verification.
/// </summary>
public static class UpdateManifest
{
    public const string ChecksumsFileName = "SHA256SUMS.txt";
    public const string InstallerPrefix = "Xuthenticator-Setup-";
    public const string InstallerSuffix = ".exe";

    /// <summary>Parses the GitHub "/releases/latest" payload. Returns null for drafts, prereleases or malformed JSON.</summary>
    public static ReleaseInfo? ParseLatestRelease(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
            {
                return null;
            }

            if (root.TryGetProperty("prerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.True)
            {
                return null;
            }

            var tag = ReadString(root, "tag_name");
            var version = ParseVersion(tag);
            if (version is null)
            {
                return null;
            }

            var assets = new List<UpdateAsset>();
            if (root.TryGetProperty("assets", out var assetsElement) && assetsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in assetsElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var name = ReadString(item, "name");
                    var url = ReadString(item, "browser_download_url");
                    if (name.Length == 0 || url.Length == 0)
                    {
                        continue;
                    }

                    var size = item.TryGetProperty("size", out var sizeElement) &&
                               sizeElement.ValueKind == JsonValueKind.Number &&
                               sizeElement.TryGetInt64(out var parsedSize)
                        ? parsedSize
                        : 0;
                    assets.Add(new UpdateAsset(name, url, size));
                }
            }

            return new ReleaseInfo(version, tag, ReadString(root, "html_url"), assets);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Parses a GitHub tag such as "v1.4.0" into a three-part Version (missing parts become zero).</summary>
    public static Version? ParseVersion(string? tag)
    {
        var text = (tag ?? string.Empty).Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            text = text[1..];
        }

        var suffix = text.IndexOfAny(['-', '+']);
        if (suffix >= 0)
        {
            text = text[..suffix];
        }

        var parts = text.Split('.');
        if (parts.Length is < 2 or > 4)
        {
            return null;
        }

        var numbers = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]) || numbers[i] < 0)
            {
                return null;
            }
        }

        return new Version(
            numbers[0],
            numbers[1],
            parts.Length > 2 ? numbers[2] : 0);
    }

    public static string FormatVersion(Version version) =>
        $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";

    public static bool IsNewer(Version candidate, Version current) =>
        Normalize(candidate).CompareTo(Normalize(current)) > 0;

    private static Version Normalize(Version version) =>
        new(Math.Max(version.Major, 0), Math.Max(version.Minor, 0), Math.Max(version.Build, 0));

    /// <summary>Parses GNU sha256sum-style lines ("&lt;hash&gt;  &lt;filename&gt;") into a filename-to-hash map.</summary>
    public static IReadOnlyDictionary<string, string> ParseChecksums(string? text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in (text ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var separator = line.IndexOfAny([' ', '\t']);
            if (separator <= 0)
            {
                continue;
            }

            var hash = line[..separator].Trim();
            var name = line[separator..].Trim();
            if (name.StartsWith('*'))
            {
                name = name[1..].Trim();
            }

            if (hash.Length != 64 || !IsHex(hash) || name.Length == 0)
            {
                continue;
            }

            result[name] = hash.ToLowerInvariant();
        }

        return result;
    }

    /// <summary>Finds the Inno Setup installer asset for a release, preferring the asset matching the release version.</summary>
    public static UpdateAsset? FindInstallerAsset(ReleaseInfo release)
    {
        var expected = $"{InstallerPrefix}{FormatVersion(release.Version)}{InstallerSuffix}";
        var exact = release.Assets.FirstOrDefault(a => string.Equals(a.Name, expected, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        return release.Assets.FirstOrDefault(a =>
            a.Name.StartsWith(InstallerPrefix, StringComparison.OrdinalIgnoreCase) &&
            a.Name.EndsWith(InstallerSuffix, StringComparison.OrdinalIgnoreCase));
    }

    public static UpdateAsset? FindAsset(ReleaseInfo release, string name) =>
        release.Assets.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));

    public static string? ExpectedChecksum(IReadOnlyDictionary<string, string> checksums, string assetName) =>
        checksums.TryGetValue(assetName, out var hash) ? hash : null;

    private static string ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static bool IsHex(string text)
    {
        foreach (var ch in text)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }
}
