using System.Text.Json.Serialization;

namespace Xuthenticator.Core.Models;

/// <summary>
/// A recovery file or recovery text stored inside the encrypted vault.
/// Uploaded files keep their original name and bytes so they can be returned in the same format;
/// manual entries store text only and are returned as a .txt file.
/// </summary>
public sealed class RecoveryEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Optional display name, e.g. "Microsoft account recovery".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Required account identifier, e.g. "you@example.com".</summary>
    public string Account { get; set; } = string.Empty;

    /// <summary>Canonical icon value: "" (default), "service:&lt;slug&gt;" or "custom:&lt;base64 PNG&gt;".</summary>
    public string Icon { get; set; } = string.Empty;

    /// <summary>Original uploaded file name including its extension, e.g. "recovery-codes.pdf". Empty for manual entries.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Original uploaded file bytes, stored encrypted inside the vault. Null for manual entries.</summary>
    public byte[]? FileData { get; set; }

    /// <summary>Text extracted from the uploaded file, or the manually entered recovery text.</summary>
    public string TextContent { get; set; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Account : Name;

    [JsonIgnore]
    public bool HasFile => FileData is { Length: > 0 };

    [JsonIgnore]
    public bool HasText => !string.IsNullOrWhiteSpace(TextContent);

    public RecoveryEntry Clone(bool newId = false) => new()
    {
        Id = newId ? Guid.NewGuid() : Id,
        Name = Name,
        Account = Account,
        Icon = Icon,
        FileName = FileName,
        FileData = FileData is null ? null : (byte[])FileData.Clone(),
        TextContent = TextContent,
        CreatedUtc = newId ? DateTimeOffset.UtcNow : CreatedUtc,
        UpdatedUtc = UpdatedUtc,
    };
}
