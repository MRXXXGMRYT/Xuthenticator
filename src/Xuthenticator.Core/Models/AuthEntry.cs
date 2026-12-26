using System.Text.Json.Serialization;

namespace Xuthenticator.Core.Models;

public enum OtpKind
{
    Totp,
    Hotp,
}

public enum OtpAlgorithm
{
    Sha1,
    Sha256,
    Sha512,
}

/// <summary>
/// A single authenticator account. Secrets are stored only inside the encrypted vault.
/// </summary>
public sealed class AuthEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Optional display name, e.g. "GitHub".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Required account identifier, e.g. "you@example.com".</summary>
    public string Account { get; set; } = string.Empty;

    /// <summary>Normalized Base32 secret (uppercase, no padding or separators).</summary>
    public string Secret { get; set; } = string.Empty;

    /// <summary>Canonical icon value: "" (default), "service:&lt;slug&gt;" or "custom:&lt;base64 PNG&gt;".</summary>
    public string Icon { get; set; } = string.Empty;

    public OtpKind Kind { get; set; } = OtpKind.Totp;

    public OtpAlgorithm Algorithm { get; set; } = OtpAlgorithm.Sha1;

    public int Digits { get; set; } = 6;

    /// <summary>Refresh period in seconds for time-based codes. One of 15, 30 or 60.</summary>
    public int Period { get; set; } = 30;

    /// <summary>Moving counter for counter-based (HOTP) codes.</summary>
    public long Counter { get; set; }

    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Account : Name;

    [JsonIgnore]
    public bool IsTotp => Kind == OtpKind.Totp;

    [JsonIgnore]
    public bool IsHotp => Kind == OtpKind.Hotp;

    public AuthEntry Clone(bool newId = false) => new()
    {
        Id = newId ? Guid.NewGuid() : Id,
        Name = Name,
        Account = Account,
        Secret = Secret,
        Icon = Icon,
        Kind = Kind,
        Algorithm = Algorithm,
        Digits = Digits,
        Period = Period,
        Counter = Counter,
        CreatedUtc = newId ? DateTimeOffset.UtcNow : CreatedUtc,
        UpdatedUtc = UpdatedUtc,
    };
}
