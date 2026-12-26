using Xuthenticator.Core.Icons;

namespace Xuthenticator.App.Controls;

/// <summary>Human-readable labels for canonical icon values.</summary>
public static class IconText
{
    public const string DefaultLabel = "Default icon";
    public const string CustomLabel = "Custom icon";

    public static string Describe(string? value)
    {
        var normalized = IconValue.Normalize(value);
        if (normalized.StartsWith(IconValue.ServicePrefix, StringComparison.Ordinal))
        {
            var service = IconCatalog.Find(normalized[IconValue.ServicePrefix.Length..]);
            return service?.Name ?? DefaultLabel;
        }

        return normalized.StartsWith(IconValue.CustomPrefix, StringComparison.Ordinal) ? CustomLabel : DefaultLabel;
    }
}
