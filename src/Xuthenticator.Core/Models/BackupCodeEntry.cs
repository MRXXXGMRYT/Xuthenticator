using System.Text.Json.Serialization;

namespace Xuthenticator.Core.Models;

/// <summary>
/// A set of one-time backup codes for an account, stored inside the encrypted vault.
/// Each code can be removed individually once it has been used.
/// </summary>
public sealed class BackupCodeEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Optional display name, e.g. "GitHub".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Required account identifier, e.g. "you@example.com".</summary>
    public string Account { get; set; } = string.Empty;

    /// <summary>Canonical icon value: "" (default), "service:&lt;slug&gt;" or "custom:&lt;base64 PNG&gt;".</summary>
    public string Icon { get; set; } = string.Empty;

    /// <summary>Remaining unused backup codes, one per item.</summary>
    public List<string> Codes { get; set; } = [];

    /// <summary>Original uploaded file name when the codes came from a file. Empty when typed manually.</summary>
    public string SourceFileName { get; set; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Account : Name;

    public BackupCodeEntry Clone(bool newId = false) => new()
    {
        Id = newId ? Guid.NewGuid() : Id,
        Name = Name,
        Account = Account,
        Icon = Icon,
        Codes = [.. Codes],
        SourceFileName = SourceFileName,
        CreatedUtc = newId ? DateTimeOffset.UtcNow : CreatedUtc,
        UpdatedUtc = UpdatedUtc,
    };
}
