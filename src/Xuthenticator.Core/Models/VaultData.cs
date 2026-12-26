namespace Xuthenticator.Core.Models;

/// <summary>
/// The complete plaintext payload of the encrypted vault. Never written to disk unencrypted.
/// </summary>
public sealed class VaultData
{
    public int SchemaVersion { get; set; } = 1;

    public List<AuthEntry> Authenticators { get; set; } = [];

    public List<PasswordEntry> Passwords { get; set; } = [];

    public List<RecoveryEntry> RecoveryEntries { get; set; } = [];

    public List<BackupCodeEntry> BackupCodes { get; set; } = [];
}
