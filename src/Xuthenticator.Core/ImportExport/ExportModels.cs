using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xuthenticator.Core.Icons;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;
using Xuthenticator.Core.Qr;
using Xuthenticator.Core.Security;
using Xuthenticator.Core.Services;

namespace Xuthenticator.Core.ImportExport;

[Flags]
public enum AuthExportFormats
{
    None = 0,
    GoogleMigration = 1,
    Json = 2,
    UriList = 4,
}

[Flags]
public enum PasswordExportFormats
{
    None = 0,
    Csv = 1,
    Json = 2,
}

public sealed class AuthExportFile
{
    public string Format { get; set; } = ExportFormats.AuthJson;

    public int Version { get; set; } = 1;

    public DateTimeOffset ExportedAtUtc { get; set; }

    public List<AuthExportAccount> Accounts { get; set; } = [];
}

public sealed class AuthExportAccount
{
    public string Name { get; set; } = string.Empty;

    public string Account { get; set; } = string.Empty;

    public string Secret { get; set; } = string.Empty;

    public string Icon { get; set; } = string.Empty;

    public string Type { get; set; } = "totp";

    public string Algorithm { get; set; } = "SHA1";

    public int Digits { get; set; } = 6;

    public int Period { get; set; } = 30;

    public long Counter { get; set; }
}

public sealed class PasswordExportFile
{
    public string Format { get; set; } = ExportFormats.PasswordJson;

    public int Version { get; set; } = 1;

    public DateTimeOffset ExportedAtUtc { get; set; }

    public List<PasswordExportItem> Passwords { get; set; } = [];
}

public sealed class PasswordExportItem
{
    public string Name { get; set; } = string.Empty;

    public string Account { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string Icon { get; set; } = string.Empty;
}

[Flags]
public enum RecoveryExportFormats
{
    None = 0,
    Json = 1,
}

[Flags]
public enum BackupCodeExportFormats
{
    None = 0,
    Json = 1,
}

public sealed class RecoveryExportFile
{
    public string Format { get; set; } = ExportFormats.RecoveryJson;

    public int Version { get; set; } = 1;

    public DateTimeOffset ExportedAtUtc { get; set; }

    public List<RecoveryExportItem> Recovery { get; set; } = [];
}

public sealed class RecoveryExportItem
{
    public string Name { get; set; } = string.Empty;

    public string Account { get; set; } = string.Empty;

    public string Icon { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    /// <summary>Base64 of the original uploaded file bytes. Null/omitted for manual entries.</summary>
    public string? FileDataBase64 { get; set; }

    public string TextContent { get; set; } = string.Empty;
}

public sealed class BackupCodesExportFile
{
    public string Format { get; set; } = ExportFormats.BackupCodesJson;

    public int Version { get; set; } = 1;

    public DateTimeOffset ExportedAtUtc { get; set; }

    public List<BackupCodesExportItem> BackupCodes { get; set; } = [];
}

public sealed class BackupCodesExportItem
{
    public string Name { get; set; } = string.Empty;

    public string Account { get; set; } = string.Empty;

    public string Icon { get; set; } = string.Empty;

    public List<string> Codes { get; set; } = [];

    public string SourceFileName { get; set; } = string.Empty;
}

public static class ExportFormats
{
    public const string AuthJson = "xuthenticator-auth";
    public const string PasswordJson = "xuthenticator-passwords";
    public const string RecoveryJson = "xuthenticator-recovery";
    public const string BackupCodesJson = "xuthenticator-backup-codes";
}

/// <summary>
/// Writes plain or QR-pack exports. Plain exports contain secrets; the UI warns about this before exporting.
/// </summary>
public static class ExportService
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string CreateExportFolder(string parentFolder, string label, DateTimeOffset? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentFolder);
        var timestamp = (now ?? DateTimeOffset.Now).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var safeLabel = string.Concat(label.Where(ch => !char.IsWhiteSpace(ch) && ch != '-' && ch != '_' ? char.IsLetterOrDigit(ch) : true));
        var basePath = Path.Combine(parentFolder, $"Xuthenticator-{safeLabel}-{timestamp}");
        var candidate = basePath;
        var suffix = 2;
        while (Directory.Exists(candidate) || File.Exists(candidate))
        {
            candidate = $"{basePath}-{suffix++}";
        }

        Directory.CreateDirectory(candidate);
        return candidate;
    }

    public static IReadOnlyList<string> ExportAccounts(string destinationFolder, IReadOnlyList<AuthEntry> accounts,
        AuthExportFormats formats, DateTimeOffset? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFolder);
        ArgumentNullException.ThrowIfNull(accounts);
        if (accounts.Count == 0)
        {
            throw new ArgumentException("Select at least one account to export.", nameof(accounts));
        }

        if (formats == AuthExportFormats.None)
        {
            throw new ArgumentException("Select at least one export format.", nameof(formats));
        }

        foreach (var account in accounts)
        {
            if (!AuthEntryValidator.TryValidate(account, out var error))
            {
                throw new ArgumentException($"'{account.DisplayName}' is invalid: {error}", nameof(accounts));
            }
        }

        Directory.CreateDirectory(destinationFolder);
        var timestamp = now ?? DateTimeOffset.UtcNow;
        var written = new List<string>();

        if (formats.HasFlag(AuthExportFormats.GoogleMigration))
        {
            var batches = MigrationCodec.EncodeBatches(accounts);
            for (var i = 0; i < batches.Count; i++)
            {
                var fileName = batches.Count == 1
                    ? "Xuthenticator-GoogleAuth-QR.png"
                    : $"Xuthenticator-GoogleAuth-QR-{i + 1}of{batches.Count}.png";
                var path = Path.Combine(destinationFolder, fileName);
                File.WriteAllBytes(path, QrCodec.GeneratePng(batches[i], 16));
                written.Add(path);
            }

            var uriPath = Path.Combine(destinationFolder, "Xuthenticator-GoogleAuth-URIs.txt");
            File.WriteAllText(uriPath, string.Join(Environment.NewLine, batches) + Environment.NewLine, Utf8NoBom);
            written.Add(uriPath);
        }

        if (formats.HasFlag(AuthExportFormats.Json))
        {
            var file = new AuthExportFile
            {
                ExportedAtUtc = timestamp,
                Accounts = accounts.Select(ToDto).ToList(),
            };
            var path = Path.Combine(destinationFolder, "Xuthenticator-Accounts.json");
            File.WriteAllText(path, JsonSerializer.Serialize(file, JsonOptions) + Environment.NewLine, Utf8NoBom);
            written.Add(path);
        }

        if (formats.HasFlag(AuthExportFormats.UriList))
        {
            var path = Path.Combine(destinationFolder, "Xuthenticator-Accounts-URIs.txt");
            File.WriteAllText(path, string.Join(Environment.NewLine, accounts.Select(OtpAuthUri.Build)) + Environment.NewLine, Utf8NoBom);
            written.Add(path);
        }

        return written;
    }

    public static IReadOnlyList<string> ExportPasswords(string destinationFolder, IReadOnlyList<PasswordEntry> passwords,
        PasswordExportFormats formats, DateTimeOffset? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFolder);
        ArgumentNullException.ThrowIfNull(passwords);
        if (passwords.Count == 0)
        {
            throw new ArgumentException("Select at least one password to export.", nameof(passwords));
        }

        if (formats == PasswordExportFormats.None)
        {
            throw new ArgumentException("Select at least one export format.", nameof(formats));
        }

        Directory.CreateDirectory(destinationFolder);
        var timestamp = now ?? DateTimeOffset.UtcNow;
        var written = new List<string>();

        if (formats.HasFlag(PasswordExportFormats.Csv))
        {
            var path = Path.Combine(destinationFolder, "Xuthenticator-Passwords.csv");
            var builder = new StringBuilder();
            builder.Append("name,account,password\r\n");
            foreach (var entry in passwords)
            {
                builder.Append(EscapeCsv(entry.Name)).Append(',')
                    .Append(EscapeCsv(entry.Account)).Append(',')
                    .Append(EscapeCsv(entry.Password)).Append("\r\n");
            }

            File.WriteAllText(path, builder.ToString(), Utf8NoBom);
            written.Add(path);
        }

        if (formats.HasFlag(PasswordExportFormats.Json))
        {
            var file = new PasswordExportFile
            {
                ExportedAtUtc = timestamp,
                Passwords = passwords.Select(p => new PasswordExportItem
                {
                    Name = p.Name,
                    Account = p.Account,
                    Password = p.Password,
                    Icon = IconValue.Normalize(p.Icon),
                }).ToList(),
            };
            var path = Path.Combine(destinationFolder, "Xuthenticator-Passwords.json");
            File.WriteAllText(path, JsonSerializer.Serialize(file, JsonOptions) + Environment.NewLine, Utf8NoBom);
            written.Add(path);
        }

        return written;
    }

    public static IReadOnlyList<string> ExportRecovery(string destinationFolder, IReadOnlyList<RecoveryEntry> entries,
        RecoveryExportFormats formats, DateTimeOffset? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFolder);
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            throw new ArgumentException("Select at least one recovery entry to export.", nameof(entries));
        }

        if (formats == RecoveryExportFormats.None)
        {
            throw new ArgumentException("Select at least one export format.", nameof(formats));
        }

        foreach (var entry in entries)
        {
            if (!RecoveryContentService.TryValidate(entry, out var error))
            {
                throw new ArgumentException($"'{entry.DisplayName}' is invalid: {error}", nameof(entries));
            }
        }

        Directory.CreateDirectory(destinationFolder);
        var timestamp = now ?? DateTimeOffset.UtcNow;
        var written = new List<string>();

        if (formats.HasFlag(RecoveryExportFormats.Json))
        {
            var file = new RecoveryExportFile
            {
                ExportedAtUtc = timestamp,
                Recovery = entries.Select(ToDto).ToList(),
            };
            var path = Path.Combine(destinationFolder, "Xuthenticator-Recovery.json");
            File.WriteAllText(path, JsonSerializer.Serialize(file, JsonOptions) + Environment.NewLine, Utf8NoBom);
            written.Add(path);
        }

        return written;
    }

    public static IReadOnlyList<string> ExportBackupCodes(string destinationFolder, IReadOnlyList<BackupCodeEntry> entries,
        BackupCodeExportFormats formats, DateTimeOffset? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFolder);
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            throw new ArgumentException("Select at least one backup codes entry to export.", nameof(entries));
        }

        if (formats == BackupCodeExportFormats.None)
        {
            throw new ArgumentException("Select at least one export format.", nameof(formats));
        }

        foreach (var entry in entries)
        {
            if (!BackupCodeService.TryValidate(entry, out var error))
            {
                throw new ArgumentException($"'{entry.DisplayName}' is invalid: {error}", nameof(entries));
            }
        }

        Directory.CreateDirectory(destinationFolder);
        var timestamp = now ?? DateTimeOffset.UtcNow;
        var written = new List<string>();

        if (formats.HasFlag(BackupCodeExportFormats.Json))
        {
            var file = new BackupCodesExportFile
            {
                ExportedAtUtc = timestamp,
                BackupCodes = entries.Select(ToDto).ToList(),
            };
            var path = Path.Combine(destinationFolder, "Xuthenticator-BackupCodes.json");
            File.WriteAllText(path, JsonSerializer.Serialize(file, JsonOptions) + Environment.NewLine, Utf8NoBom);
            written.Add(path);
        }

        return written;
    }

    public static string EscapeCsv(string? value)
    {
        value ??= string.Empty;
        if (value.IndexOfAny([',', '"', '\r', '\n']) < 0)
        {
            return value;
        }

        return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    public static AuthExportAccount ToDto(AuthEntry entry) => new()
    {
        Name = entry.Name,
        Account = entry.Account,
        Secret = Base32.Normalize(entry.Secret),
        Icon = IconValue.Normalize(entry.Icon),
        Type = entry.Kind == OtpKind.Hotp ? "hotp" : "totp",
        Algorithm = OtpService.AlgorithmLabel(entry.Algorithm),
        Digits = entry.Digits,
        Period = entry.Period,
        Counter = entry.Counter,
    };

    public static RecoveryExportItem ToDto(RecoveryEntry entry) => new()
    {
        Name = entry.Name,
        Account = entry.Account,
        Icon = IconValue.Normalize(entry.Icon),
        FileName = entry.FileData is { Length: > 0 } ? RecoveryContentService.SanitizeFileName(entry.FileName) : string.Empty,
        FileDataBase64 = entry.FileData is { Length: > 0 } ? Convert.ToBase64String(entry.FileData) : null,
        TextContent = entry.TextContent,
    };

    public static BackupCodesExportItem ToDto(BackupCodeEntry entry) => new()
    {
        Name = entry.Name,
        Account = entry.Account,
        Icon = IconValue.Normalize(entry.Icon),
        Codes = [.. entry.Codes],
        SourceFileName = entry.SourceFileName,
    };
}
