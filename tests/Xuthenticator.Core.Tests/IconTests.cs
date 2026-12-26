using Xuthenticator.Core.Icons;
using Xuthenticator.Core.ImportExport;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;

namespace Xuthenticator.Core.Tests;

public class IconCatalogTests
{
    [Fact]
    public void Catalog_HasExpectedNumberOfUniqueValidEntries()
    {
        Assert.Equal(67, IconCatalog.Services.Count);
        Assert.Equal(IconCatalog.Services.Count, IconCatalog.Services.Select(s => s.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(IconCatalog.Services.Count, IconCatalog.Services.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        foreach (var icon in IconCatalog.Services)
        {
            Assert.False(string.IsNullOrWhiteSpace(icon.Id));
            Assert.Matches("^[a-z0-9]+$", icon.Id);
            Assert.False(string.IsNullOrWhiteSpace(icon.Name));
            Assert.Matches("^#[0-9A-F]{6}$", icon.HexColor);
            Assert.False(string.IsNullOrWhiteSpace(icon.PathData));
            Assert.DoesNotContain('<', icon.PathData);
            Assert.DoesNotContain('>', icon.PathData);
        }
    }

    [Fact]
    public void Catalog_ContainsCommonServicesAndHandAuthoredMicrosoft()
    {
        Assert.Contains(IconCatalog.Services, s => s.Id == "github" && s.Name == "GitHub");
        Assert.Contains(IconCatalog.Services, s => s.Id == "google" && s.Name == "Google");
        Assert.Contains(IconCatalog.Services, s => s.Id == "microsoft" && s.Name == "Microsoft");

        var microsoft = IconCatalog.Find("Microsoft")!;
        Assert.Equal("#5E5E5E", microsoft.HexColor);
        Assert.False(string.IsNullOrWhiteSpace(microsoft.PathData));
    }

    [Fact]
    public void Find_IsCaseInsensitive_AndReturnsNullForUnknown()
    {
        var github = IconCatalog.Find("github");
        Assert.NotNull(github);
        Assert.Same(github, IconCatalog.Find("GITHUB"));
        Assert.Same(github, IconCatalog.Find("  GitHub  "));
        Assert.Null(IconCatalog.Find("not-a-real-service"));
        Assert.Null(IconCatalog.Find(string.Empty));
        Assert.Null(IconCatalog.Find(null));
    }
}

public class IconValueTests
{
    private static byte[] FakePng(int length = 32)
    {
        byte[] bytes = new byte[length];
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(bytes, 0);
        for (var i = signature.Length; i < bytes.Length; i++)
        {
            bytes[i] = (byte)(i * 7);
        }

        return bytes;
    }

    [Fact]
    public void Normalize_EmptyAndInvalidValuesFallBackToDefault()
    {
        Assert.Equal("", IconValue.Normalize(null));
        Assert.Equal("", IconValue.Normalize(""));
        Assert.Equal("", IconValue.Normalize("   "));
        Assert.Equal("", IconValue.Normalize("github"));
        Assert.Equal("", IconValue.Normalize("service:"));
        Assert.Equal("", IconValue.Normalize("service:does-not-exist"));
        Assert.Equal("", IconValue.Normalize("custom:"));
        Assert.Equal("", IconValue.Normalize("custom:***not-base64***"));
        Assert.Equal("", IconValue.Normalize("custom:" + Convert.ToBase64String("not a png"u8.ToArray())));
        Assert.Equal("", IconValue.Normalize("custom:" + Convert.ToBase64String(FakePng(IconValue.MaxPngBytes + 1))));
        Assert.Equal("", IconValue.Normalize("unknown:github"));
    }

    [Fact]
    public void Normalize_ServiceCanonicalizesCaseAndTrims()
    {
        Assert.Equal("service:github", IconValue.Normalize("service:github"));
        Assert.Equal("service:github", IconValue.Normalize("  SERVICE:GitHub  "));
        Assert.Equal("service:1password", IconValue.Normalize("Service:1PASSWORD"));
        Assert.Equal("service:microsoft", IconValue.Normalize("service:microsoft"));

        Assert.True(IconValue.IsService("service:github"));
        Assert.False(IconValue.IsDefault("service:github"));
        Assert.False(IconValue.IsCustom("service:github"));
        Assert.Equal("github", IconValue.GetService("SERVICE:GitHub")?.Id);
        Assert.Null(IconValue.GetService("service:nope"));
    }

    [Fact]
    public void CustomPng_RoundTripsThroughCanonicalValue()
    {
        var png = FakePng();
        var value = IconValue.FromCustomPng(png);
        Assert.StartsWith("custom:", value);
        Assert.Equal(value, IconValue.Normalize(value));
        Assert.Equal(value, IconValue.Normalize("  CUSTOM:" + value["custom:".Length..] + "  "));

        Assert.True(IconValue.IsCustom(value));
        Assert.False(IconValue.IsDefault(value));
        Assert.False(IconValue.IsService(value));
        Assert.True(IconValue.TryGetCustomPng(value, out var decoded));
        Assert.Equal(png, decoded);
        Assert.Null(IconValue.GetService(value));

        // Canonicalization strips non-canonical base64 whitespace/padding formatting.
        var raw = value["custom:".Length..];
        Assert.Equal(value, IconValue.Normalize("custom:" + raw));
    }

    [Fact]
    public void IsValidPng_EnforcesSignatureAndSizeLimit()
    {
        Assert.False(IconValue.IsValidPng(null));
        Assert.False(IconValue.IsValidPng([]));
        Assert.False(IconValue.IsValidPng([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A]));
        Assert.False(IconValue.IsValidPng([0x00, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]));
        Assert.True(IconValue.IsValidPng(FakePng()));
        Assert.True(IconValue.IsValidPng(FakePng(IconValue.MaxPngBytes)));
        Assert.False(IconValue.IsValidPng(FakePng(IconValue.MaxPngBytes + 1)));
        Assert.Equal("", IconValue.FromCustomPng(null));
        Assert.Equal("", IconValue.FromCustomPng("not png"u8.ToArray()));
    }

    [Fact]
    public void EntryValidator_NormalizesIcon()
    {
        var entry = new AuthEntry
        {
            Name = "GitHub",
            Account = "octocat",
            Secret = "JBSWY3DPEHPK3PXP",
            Icon = "  SERVICE:GitHub ",
        };

        AuthEntryValidator.Normalize(entry);
        Assert.True(AuthEntryValidator.TryValidate(entry, out var error), error);
        Assert.True(string.IsNullOrEmpty(error));
        Assert.Equal("service:github", entry.Icon);

        entry.Icon = "custom:bogus";
        AuthEntryValidator.Normalize(entry);
        Assert.True(AuthEntryValidator.TryValidate(entry, out _));
        Assert.Equal("", entry.Icon);
    }

    [Fact]
    public void Clone_PreservesIcon()
    {
        var custom = IconValue.FromCustomPng(FakePng());
        var auth = new AuthEntry { Name = "A", Account = "a", Secret = "JBSWY3DPEHPK3PXP", Icon = "service:github" };
        var password = new PasswordEntry { Name = "P", Account = "p", Password = "x", Icon = custom };

        Assert.Equal("service:github", auth.Clone().Icon);
        Assert.Equal("service:github", auth.Clone(newId: true).Icon);
        Assert.Equal(custom, password.Clone().Icon);
        Assert.Equal(custom, password.Clone(newId: true).Icon);
    }
}

public class IconImportExportTests
{
    private static byte[] FakePng()
    {
        byte[] bytes = new byte[24];
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(bytes, 0);
        return bytes;
    }

    [Fact]
    public void ExportImport_Json_RoundTripsServiceAndCustomIcons()
    {
        using var temp = new TempDirectory();
        var custom = IconValue.FromCustomPng(FakePng());
        var accounts = new List<AuthEntry>
        {
            new() { Name = "GitHub", Account = "octocat", Secret = "JBSWY3DPEHPK3PXP", Icon = "service:github" },
            new() { Name = "Custom", Account = "me@example.com", Secret = "JBSWY3DPEHPK3PXP", Icon = custom },
            new() { Name = "Default", Account = "plain@example.com", Secret = "JBSWY3DPEHPK3PXP" },
        };

        var files = ExportService.ExportAccounts(temp.Path, accounts, AuthExportFormats.Json);
        var json = File.ReadAllText(files.Single(f => f.EndsWith("Xuthenticator-Accounts.json", StringComparison.Ordinal)));
        var parsed = ImportService.ParseJson(json);

        Assert.Empty(parsed.Errors);
        Assert.Equal(3, parsed.Accounts.Count);
        Assert.Equal("service:github", parsed.Accounts[0].Icon);
        Assert.Equal(custom, parsed.Accounts[1].Icon);
        Assert.Equal("", parsed.Accounts[2].Icon);
    }

    [Fact]
    public void ExportImport_PasswordJson_RoundTripsIcons()
    {
        using var temp = new TempDirectory();
        var passwords = new List<PasswordEntry>
        {
            new() { Name = "Steam", Account = "player", Password = "secret", Icon = "service:steam" },
            new() { Name = "Plain", Account = "plain", Password = "secret", Icon = "unknown:value" },
        };

        ExportService.ExportPasswords(temp.Path, passwords, PasswordExportFormats.Json);
        var json = File.ReadAllText(Path.Combine(temp.Path, "Xuthenticator-Passwords.json"));
        var parsed = ImportService.ParseJson(json);

        Assert.Empty(parsed.Errors);
        Assert.Equal(2, parsed.Passwords.Count);
        Assert.Equal("service:steam", parsed.Passwords[0].Icon);
        Assert.Equal("", parsed.Passwords[1].Icon);
    }

    [Fact]
    public void ParseJson_InvalidOrMissingIconsNeverFailEntries()
    {
        var oversized = new string('A', IconValue.MaxPngBytes * 2);
        var raw = $$"""
        {
          "format": "xuthenticator-auth",
          "version": 1,
          "accounts": [
            { "name": "Missing", "account": "a@example.com", "secret": "JBSWY3DPEHPK3PXP", "type": "totp" },
            { "name": "Number", "account": "b@example.com", "secret": "JBSWY3DPEHPK3PXP", "type": "totp", "icon": 42 },
            { "name": "Unknown", "account": "c@example.com", "secret": "JBSWY3DPEHPK3PXP", "type": "totp", "icon": "service:nope" },
            { "name": "Huge", "account": "d@example.com", "secret": "JBSWY3DPEHPK3PXP", "type": "totp", "icon": "custom:{{oversized}}" },
            { "name": "Case", "account": "e@example.com", "secret": "JBSWY3DPEHPK3PXP", "type": "totp", "icon": "SERVICE:GITHUB" }
          ]
        }
        """;

        var result = ImportService.ParseJson(raw);

        Assert.Empty(result.Errors);
        Assert.Equal(5, result.Accounts.Count);
        Assert.Equal(["", "", "", "", "service:github"], result.Accounts.Select(a => a.Icon));

        var passwordResult = ImportService.ParseJson("""
        {
          "format": "xuthenticator-passwords",
          "version": 1,
          "passwords": [
            { "name": "A", "account": "a", "password": "p" },
            { "name": "B", "account": "b", "password": "p", "icon": { "nested": true } },
            { "name": "C", "account": "c", "password": "p", "icon": "service:GitHub" }
          ]
        }
        """);
        Assert.Empty(passwordResult.Errors);
        Assert.Equal(["", "", "service:github"], passwordResult.Passwords.Select(p => p.Icon));
    }
}
