using System.Globalization;
using System.Text.Json;
using Xuthenticator.Core.Icons;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;
using Xuthenticator.Core.Qr;
using Xuthenticator.Core.Services;

namespace Xuthenticator.Core.ImportExport;

public sealed class ImportParseResult
{
    public List<AuthEntry> Accounts { get; } = [];

    public List<PasswordEntry> Passwords { get; } = [];

    public List<RecoveryEntry> Recovery { get; } = [];

    public List<BackupCodeEntry> BackupCodes { get; } = [];

    public List<string> Errors { get; } = [];

    public List<string> Warnings { get; } = [];

    public bool HasContent => Accounts.Count > 0 || Passwords.Count > 0 || Recovery.Count > 0 || BackupCodes.Count > 0;

    public void Merge(ImportParseResult other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Accounts.AddRange(other.Accounts);
        Passwords.AddRange(other.Passwords);
        Recovery.AddRange(other.Recovery);
        BackupCodes.AddRange(other.BackupCodes);
        Errors.AddRange(other.Errors);
        Warnings.AddRange(other.Warnings);
    }
}

/// <summary>
/// Local parsers for otpauth URIs, Google Authenticator migration links, QR images, image URLs and JSON exports.
/// </summary>
public static class ImportService
{
    public static ImportParseResult ParsePayload(string payload)
    {
        var result = new ImportParseResult();
        ParsePayloadInto(payload, result, "Data");
        return result;
    }

    public static ImportParseResult ParseText(string text)
    {
        var result = new ImportParseResult();
        if (string.IsNullOrWhiteSpace(text))
        {
            result.Errors.Add("Paste a link or choose a file to import.");
            return result;
        }

        var trimmed = text.Trim();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            return ParseJson(trimmed);
        }

        var lines = SplitNumberedLines(text);
        foreach (var (number, line) in lines)
        {
            ParsePayloadInto(line, result, $"Line {number}");
        }

        if (lines.Count == 0)
        {
            result.Errors.Add("Paste a link or choose a file to import.");
        }

        return result;
    }

    public static ImportParseResult ParseQrImage(byte[] imageBytes, string sourceLabel = "QR image")
    {
        var result = new ImportParseResult();
        if (!QrCodec.TryDecode(imageBytes, out var payload, out var error))
        {
            result.Errors.Add($"{sourceLabel}: {error}");
            return result;
        }

        ParsePayloadInto(payload!, result, sourceLabel);
        return result;
    }

    public static async Task<ImportParseResult> ParseTextOrUrlsAsync(string text, QrImageFetcher fetcher,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fetcher);
        var result = new ImportParseResult();
        if (string.IsNullOrWhiteSpace(text))
        {
            result.Errors.Add("Paste a link or choose a file to import.");
            return result;
        }

        var trimmed = text.Trim();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            return ParseJson(trimmed);
        }

        var lines = SplitNumberedLines(text);
        foreach (var (number, line) in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var label = $"Line {number}";
            if (QrImageFetcher.IsHttpImageUrl(line))
            {
                byte[] imageBytes;
                try
                {
                    imageBytes = await fetcher.DownloadAsync(line, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"{label}: could not download the image URL ({ex.Message})");
                    continue;
                }

                if (!QrCodec.TryDecode(imageBytes, out var payload, out var qrError))
                {
                    result.Errors.Add($"{label}: the image at this URL could not be read ({qrError})");
                    continue;
                }

                ParsePayloadInto(payload!, result, label);
            }
            else
            {
                ParsePayloadInto(line, result, label);
            }
        }

        if (lines.Count == 0)
        {
            result.Errors.Add("Paste a link or choose a file to import.");
        }

        return result;
    }

    public static ImportParseResult ParseJson(string json)
    {
        var result = new ImportParseResult();
        if (string.IsNullOrWhiteSpace(json))
        {
            result.Errors.Add("The JSON file is empty.");
            return result;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 32,
            });
        }
        catch (JsonException)
        {
            result.Errors.Add("The JSON file could not be parsed.");
            return result;
        }

        using (document)
        {
            ParseJsonRoot(document.RootElement, result);
        }

        if (result.Errors.Count == 0 && !result.HasContent)
        {
            result.Errors.Add("No accounts, passwords, recovery entries or backup codes were found in the JSON file.");
        }

        return result;
    }

    private static void ParseJsonRoot(JsonElement root, ImportParseResult result)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            ParseAccountsArray(root, result);
            return;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            result.Errors.Add("The JSON file does not contain an export object.");
            return;
        }

        var format = GetString(root, "format");
        if (string.Equals(format, ExportFormats.PasswordJson, StringComparison.OrdinalIgnoreCase))
        {
            if (TryGetProperty(root, "passwords", out var passwords) && passwords.ValueKind == JsonValueKind.Array)
            {
                ParsePasswordsArray(passwords, result);
            }
            else
            {
                result.Errors.Add("The password export does not include a passwords list.");
            }

            return;
        }

        if (string.Equals(format, ExportFormats.RecoveryJson, StringComparison.OrdinalIgnoreCase))
        {
            if (TryGetProperty(root, "recovery", out var recovery) && recovery.ValueKind == JsonValueKind.Array)
            {
                ParseRecoveryArray(recovery, result);
            }
            else
            {
                result.Errors.Add("The recovery export does not include a recovery list.");
            }

            return;
        }

        if (string.Equals(format, ExportFormats.BackupCodesJson, StringComparison.OrdinalIgnoreCase))
        {
            if (TryGetProperty(root, "backupCodes", out var backupCodes) && backupCodes.ValueKind == JsonValueKind.Array)
            {
                ParseBackupCodesArray(backupCodes, result);
            }
            else
            {
                result.Errors.Add("The backup codes export does not include a backup codes list.");
            }

            return;
        }

        if (string.IsNullOrEmpty(format) || string.Equals(format, ExportFormats.AuthJson, StringComparison.OrdinalIgnoreCase))
        {
            if (TryGetProperty(root, "accounts", out var accounts) && accounts.ValueKind == JsonValueKind.Array)
            {
                ParseAccountsArray(accounts, result);
            }
            else
            {
                result.Errors.Add("The JSON export does not include an accounts list.");
            }

            return;
        }

        result.Errors.Add("This JSON file is not a recognized Xuthenticator export.");
    }

    private static void ParseAccountsArray(JsonElement array, ImportParseResult result)
    {
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            index++;
            if (item.ValueKind != JsonValueKind.Object)
            {
                result.Errors.Add($"Account {index}: expected an object.");
                continue;
            }

            try
            {
                var entry = ParseAccountObject(item);
                AuthEntryValidator.Normalize(entry);
                if (!AuthEntryValidator.TryValidate(entry, out var validationError))
                {
                    result.Errors.Add($"Account {index}: {validationError}");
                    continue;
                }

                result.Accounts.Add(entry);
            }
            catch (FormatException ex)
            {
                result.Errors.Add($"Account {index}: {ex.Message}");
            }
        }
    }

    private static AuthEntry ParseAccountObject(JsonElement item)
    {
        var name = GetString(item, "name") ?? string.Empty;
        var account = GetString(item, "account") ?? string.Empty;
        var secret = GetString(item, "secret") ?? string.Empty;
        var icon = GetIcon(item, "icon");
        var type = (GetString(item, "type") ?? "totp").Trim();
        var algorithmText = GetString(item, "algorithm") ?? "SHA1";

        var kind = type.ToLowerInvariant() switch
        {
            "totp" => OtpKind.Totp,
            "hotp" => OtpKind.Hotp,
            _ => throw new FormatException("type must be 'totp' or 'hotp'."),
        };

        if (!OtpService.TryParseAlgorithm(algorithmText, out var algorithm))
        {
            throw new FormatException("unsupported algorithm.");
        }

        var digits = GetInt(item, "digits", 6);
        var period = GetInt(item, "period", 30);
        var counter = GetLong(item, "counter", 0);

        if (digits is not (6 or 8))
        {
            throw new FormatException("digits must be 6 or 8.");
        }

        if (kind == OtpKind.Totp && period is not (15 or 30 or 60))
        {
            throw new FormatException("period must be 15, 30 or 60.");
        }

        if (kind == OtpKind.Hotp && counter < 0)
        {
            throw new FormatException("counter cannot be negative.");
        }

        return new AuthEntry
        {
            Name = name,
            Account = account,
            Secret = Base32.Normalize(secret),
            Icon = icon,
            Kind = kind,
            Algorithm = algorithm,
            Digits = digits,
            Period = kind == OtpKind.Totp ? period : OtpService.DefaultPeriod,
            Counter = kind == OtpKind.Hotp ? counter : 0,
        };
    }

    private static void ParsePasswordsArray(JsonElement array, ImportParseResult result)
    {
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            index++;
            if (item.ValueKind != JsonValueKind.Object)
            {
                result.Errors.Add($"Password {index}: expected an object.");
                continue;
            }

            var name = (GetString(item, "name") ?? string.Empty).Trim();
            var account = (GetString(item, "account") ?? string.Empty).Trim();
            var password = GetString(item, "password") ?? string.Empty;
            var icon = GetIcon(item, "icon");
            if (string.IsNullOrEmpty(account))
            {
                result.Errors.Add($"Password {index}: account is required.");
                continue;
            }

            if (string.IsNullOrEmpty(password))
            {
                result.Errors.Add($"Password {index}: password is required.");
                continue;
            }

            result.Passwords.Add(new PasswordEntry
            {
                Name = name,
                Account = account,
                Password = password,
                Icon = icon,
            });
        }
    }

    private static void ParseRecoveryArray(JsonElement array, ImportParseResult result)
    {
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            index++;
            if (item.ValueKind != JsonValueKind.Object)
            {
                result.Errors.Add($"Recovery {index}: expected an object.");
                continue;
            }

            try
            {
                var name = GetString(item, "name") ?? string.Empty;
                var account = GetString(item, "account") ?? string.Empty;
                var icon = GetIcon(item, "icon");
                var fileName = GetString(item, "fileName") ?? string.Empty;
                var textContent = GetString(item, "textContent") ?? string.Empty;
                var fileDataBase64 = GetString(item, "fileDataBase64");

                byte[]? fileData = null;
                if (!string.IsNullOrWhiteSpace(fileDataBase64))
                {
                    try
                    {
                        fileData = Convert.FromBase64String(fileDataBase64.Trim());
                    }
                    catch (FormatException)
                    {
                        result.Errors.Add($"Recovery {index}: fileDataBase64 is not valid base64.");
                        continue;
                    }

                    if (fileData.Length == 0)
                    {
                        fileData = null;
                    }
                    else if (fileData.Length > RecoveryContentService.MaxFileBytes)
                    {
                        result.Errors.Add($"Recovery {index}: the file must be {RecoveryContentService.MaxFileSizeLabel} or smaller.");
                        continue;
                    }
                }

                var entry = new RecoveryEntry
                {
                    Name = name,
                    Account = account,
                    Icon = icon,
                    FileName = fileName,
                    FileData = fileData,
                    TextContent = textContent,
                };

                RecoveryContentService.Normalize(entry);
                if (!RecoveryContentService.TryValidate(entry, out var validationError))
                {
                    result.Errors.Add($"Recovery {index}: {validationError}");
                    continue;
                }

                result.Recovery.Add(entry);
            }
            catch (FormatException ex)
            {
                result.Errors.Add($"Recovery {index}: {ex.Message}");
            }
        }
    }

    private static void ParseBackupCodesArray(JsonElement array, ImportParseResult result)
    {
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            index++;
            if (item.ValueKind != JsonValueKind.Object)
            {
                result.Errors.Add($"Backup codes {index}: expected an object.");
                continue;
            }

            try
            {
                var name = GetString(item, "name") ?? string.Empty;
                var account = GetString(item, "account") ?? string.Empty;
                var icon = GetIcon(item, "icon");
                var sourceFileName = GetString(item, "sourceFileName") ?? string.Empty;

                if (!TryGetProperty(item, "codes", out var codesElement) || codesElement.ValueKind != JsonValueKind.Array)
                {
                    result.Errors.Add($"Backup codes {index}: the entry does not include a codes list.");
                    continue;
                }

                var codes = new List<string>();
                var badCode = false;
                foreach (var codeElement in codesElement.EnumerateArray())
                {
                    if (codeElement.ValueKind != JsonValueKind.String)
                    {
                        result.Errors.Add($"Backup codes {index}: every code must be a string.");
                        badCode = true;
                        break;
                    }

                    codes.Add(codeElement.GetString() ?? string.Empty);
                }

                if (badCode)
                {
                    continue;
                }

                var entry = new BackupCodeEntry
                {
                    Name = name,
                    Account = account,
                    Icon = icon,
                    Codes = codes,
                    SourceFileName = sourceFileName,
                };

                BackupCodeService.Normalize(entry);
                if (!BackupCodeService.TryValidate(entry, out var validationError))
                {
                    result.Errors.Add($"Backup codes {index}: {validationError}");
                    continue;
                }

                result.BackupCodes.Add(entry);
            }
            catch (FormatException ex)
            {
                result.Errors.Add($"Backup codes {index}: {ex.Message}");
            }
        }
    }

    private static void ParsePayloadInto(string? payload, ImportParseResult result, string label)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            result.Errors.Add($"{label}: the data is empty.");
            return;
        }

        var trimmed = payload.Trim();
        if (MigrationCodec.IsMigrationUri(trimmed))
        {
            if (MigrationCodec.TryDecode(trimmed, out var migration, out var error))
            {
                result.Accounts.AddRange(migration!.Entries);
                foreach (var warning in migration.Warnings)
                {
                    result.Warnings.Add($"{label}: {warning}");
                }
            }
            else
            {
                result.Errors.Add($"{label}: {error}");
            }

            return;
        }

        if (trimmed.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
        {
            if (OtpAuthUri.TryParse(trimmed, out var entry, out var error))
            {
                result.Accounts.Add(entry!);
            }
            else
            {
                result.Errors.Add($"{label}: {error}");
            }

            return;
        }

        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            var jsonResult = ParseJson(trimmed);
            foreach (var error in jsonResult.Errors)
            {
                result.Errors.Add($"{label}: {error}");
            }

            foreach (var warning in jsonResult.Warnings)
            {
                result.Warnings.Add($"{label}: {warning}");
            }

            result.Accounts.AddRange(jsonResult.Accounts);
            result.Passwords.AddRange(jsonResult.Passwords);
            result.Recovery.AddRange(jsonResult.Recovery);
            result.BackupCodes.AddRange(jsonResult.BackupCodes);
            return;
        }

        if (QrImageFetcher.IsHttpImageUrl(trimmed))
        {
            result.Errors.Add($"{label}: this is an image URL. Use the text / URL import button so it can be downloaded.");
            return;
        }

        result.Errors.Add($"{label}: unsupported data. Use an otpauth:// link, a Google Authenticator migration link, or a Xuthenticator JSON export.");
    }

    private static List<(int Number, string Line)> SplitNumberedLines(string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var result = new List<(int Number, string Line)>();
        var lines = normalized.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length > 0)
            {
                result.Add((i + 1, line));
            }
        }

        return result;
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? GetString(JsonElement element, string name)
    {
        if (!TryGetProperty(element, name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null => null,
            _ => throw new FormatException($"'{name}' must be a string."),
        };
    }

    /// <summary>
    /// Icons are optional and forgiving during import: any missing, non-string or unrecognized value
    /// becomes the default icon instead of failing the entry.
    /// </summary>
    private static string GetIcon(JsonElement element, string name)
    {
        if (!TryGetProperty(element, name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return IconValue.Default;
        }

        return IconValue.Normalize(value.GetString());
    }

    private static int GetInt(JsonElement element, string name, int defaultValue)
    {
        if (!TryGetProperty(element, name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return defaultValue;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var result))
        {
            throw new FormatException($"'{name}' must be an integer.");
        }

        return result;
    }

    private static long GetLong(JsonElement element, string name, long defaultValue)
    {
        if (!TryGetProperty(element, name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return defaultValue;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var result))
        {
            throw new FormatException($"'{name}' must be an integer.");
        }

        return result;
    }
}

/// <summary>
/// Duplicate detection used when reviewing imports.
/// </summary>
public static class DuplicateDetector
{
    public static bool AreSameAccount(AuthEntry left, AuthEntry right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return left.Kind == right.Kind &&
               string.Equals(Base32.Normalize(left.Secret), Base32.Normalize(right.Secret), StringComparison.Ordinal) &&
               string.Equals(left.Account.Trim(), right.Account.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static bool AreSamePassword(PasswordEntry left, PasswordEntry right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return string.Equals(left.Account.Trim(), right.Account.Trim(), StringComparison.OrdinalIgnoreCase) &&
               string.Equals(left.Password, right.Password, StringComparison.Ordinal);
    }

    public static bool HasAccount(IEnumerable<AuthEntry> existing, AuthEntry candidate) =>
        existing.Any(entry => AreSameAccount(entry, candidate));

    public static bool HasPassword(IEnumerable<PasswordEntry> existing, PasswordEntry candidate) =>
        existing.Any(entry => AreSamePassword(entry, candidate));

    /// <summary>Two recovery entries are duplicates when account, file name, text content and file bytes all match.</summary>
    public static bool AreSameRecovery(RecoveryEntry left, RecoveryEntry right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (!string.Equals(left.Account.Trim(), right.Account.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var leftName = left.FileData is { Length: > 0 } ? RecoveryContentService.SanitizeFileName(left.FileName) : string.Empty;
        var rightName = right.FileData is { Length: > 0 } ? RecoveryContentService.SanitizeFileName(right.FileName) : string.Empty;
        if (!string.Equals(leftName, rightName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.Equals(
                RecoveryContentService.NormalizeText(left.TextContent),
                RecoveryContentService.NormalizeText(right.TextContent),
                StringComparison.Ordinal))
        {
            return false;
        }

        var leftBytes = left.FileData is { Length: > 0 } ? left.FileData : null;
        var rightBytes = right.FileData is { Length: > 0 } ? right.FileData : null;
        if (leftBytes is null || rightBytes is null)
        {
            return leftBytes is null && rightBytes is null;
        }

        return leftBytes.AsSpan().SequenceEqual(rightBytes);
    }

    /// <summary>Two backup-code entries are duplicates when the account and the set of remaining codes match.</summary>
    public static bool AreSameBackupCodes(BackupCodeEntry left, BackupCodeEntry right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (!string.Equals(left.Account.Trim(), right.Account.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var leftCodes = new HashSet<string>(
            (left.Codes ?? []).Select(code => (code ?? string.Empty).Trim()).Where(code => code.Length > 0),
            StringComparer.Ordinal);
        var rightCodes = new HashSet<string>(
            (right.Codes ?? []).Select(code => (code ?? string.Empty).Trim()).Where(code => code.Length > 0),
            StringComparer.Ordinal);
        return leftCodes.SetEquals(rightCodes);
    }

    public static bool HasRecovery(IEnumerable<RecoveryEntry> existing, RecoveryEntry candidate) =>
        existing.Any(entry => AreSameRecovery(entry, candidate));

    public static bool HasBackupCodes(IEnumerable<BackupCodeEntry> existing, BackupCodeEntry candidate) =>
        existing.Any(entry => AreSameBackupCodes(entry, candidate));
}
