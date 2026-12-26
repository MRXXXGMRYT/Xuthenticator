using System.Text.Json.Serialization;

namespace Xuthenticator.Core.Models;

/// <summary>
/// A saved password. Stored only inside the encrypted vault and masked in the UI by default.
/// </summary>
public sealed class PasswordEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Optional display name, e.g. "Steam".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Required account identifier, e.g. "player@example.com".</summary>
    public string Account { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    /// <summary>Canonical icon value: "" (default), "service:&lt;slug&gt;" or "custom:&lt;base64 PNG&gt;".</summary>
    public string Icon { get; set; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Account : Name;

    public PasswordEntry Clone(bool newId = false) => new()
    {
        Id = newId ? Guid.NewGuid() : Id,
        Name = Name,
        Account = Account,
        Password = Password,
        Icon = Icon,
        CreatedUtc = newId ? DateTimeOffset.UtcNow : CreatedUtc,
        UpdatedUtc = UpdatedUtc,
    };
}
