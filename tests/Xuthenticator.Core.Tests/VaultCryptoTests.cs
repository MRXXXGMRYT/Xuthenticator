using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Security;

namespace Xuthenticator.Core.Tests;

public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "XuthenticatorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best effort cleanup.
        }
    }
}

public class VaultCryptoTests
{
    private const string MasterPassword = "correct horse battery staple";
    private static readonly KdfConfig FastKdf = KdfConfig.Minimal;

    private static VaultData SampleData() => new()
    {
        Authenticators =
        [
            new AuthEntry
            {
                Name = "GitHub",
                Account = "octocat@example.com",
                Secret = "JBSWY3DPEHPK3PXP",
                Kind = OtpKind.Totp,
                Algorithm = OtpAlgorithm.Sha256,
                Digits = 8,
                Period = 60,
            },
            new AuthEntry
            {
                Name = "Steam",
                Account = "player@example.com",
                Secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ",
                Kind = OtpKind.Hotp,
                Algorithm = OtpAlgorithm.Sha1,
                Digits = 6,
                Counter = 7,
            },
        ],
        Passwords =
        [
            new PasswordEntry
            {
                Name = "Email",
                Account = "octocat@example.com",
                Password = "tr0ub4dor&3-super-secret!",
            },
        ],
    };

    [Fact]
    public void EncryptAndDecrypt_RoundTrips_AllData()
    {
        var data = SampleData();
        var envelope = VaultCrypto.Encrypt(data, MasterPassword, VaultFormats.Vault, FastKdf);
        var decrypted = VaultCrypto.Decrypt(envelope, MasterPassword, VaultFormats.Vault);

        Assert.Equal(2, decrypted.Authenticators.Count);
        Assert.Single(decrypted.Passwords);
        Assert.Equal("octocat@example.com", decrypted.Authenticators[0].Account);
        Assert.Equal("JBSWY3DPEHPK3PXP", decrypted.Authenticators[0].Secret);
        Assert.Equal(OtpAlgorithm.Sha256, decrypted.Authenticators[0].Algorithm);
        Assert.Equal(60, decrypted.Authenticators[0].Period);
        Assert.Equal(8, decrypted.Authenticators[0].Digits);
        Assert.Equal(7, decrypted.Authenticators[1].Counter);
        Assert.Equal("tr0ub4dor&3-super-secret!", decrypted.Passwords[0].Password);
    }

    [Fact]
    public void Envelope_DoesNotContainPlaintextSecretsOrPassword()
    {
        var data = SampleData();
        data.Passwords[0].Password = "UNIQUE-PASSWORD-MARKER-123";
        var envelope = VaultCrypto.Encrypt(data, "UNIQUE-MASTER-MARKER-456", VaultFormats.Vault, FastKdf);

        Assert.DoesNotContain("UNIQUE-PASSWORD-MARKER-123", envelope);
        Assert.DoesNotContain("JBSWY3DPEHPK3PXP", envelope);
        Assert.DoesNotContain("octocat@example.com", envelope);
        Assert.DoesNotContain("UNIQUE-MASTER-MARKER-456", envelope);
        Assert.DoesNotContain("GitHub", envelope);

        using var document = JsonDocument.Parse(envelope);
        var root = document.RootElement;
        Assert.Equal("xuthenticator-vault", root.GetProperty("format").GetString());
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal("Argon2id", root.GetProperty("kdf").GetProperty("algorithm").GetString());
        Assert.Equal("AES-256-GCM", root.GetProperty("cipher").GetProperty("algorithm").GetString());
    }

    [Fact]
    public void Decrypt_WithWrongPassword_ThrowsAuthenticationException()
    {
        var envelope = VaultCrypto.Encrypt(SampleData(), MasterPassword, VaultFormats.Vault, FastKdf);

        Assert.Throws<VaultAuthenticationException>(() =>
            VaultCrypto.Decrypt(envelope, "wrong password entirely", VaultFormats.Vault));
    }

    [Fact]
    public void Decrypt_WithWrongFormat_ThrowsFormatException()
    {
        var envelope = VaultCrypto.Encrypt(SampleData(), MasterPassword, VaultFormats.Vault, FastKdf);

        var ex = Assert.Throws<VaultFormatException>(() =>
            VaultCrypto.Decrypt(envelope, MasterPassword, VaultFormats.Backup));
        Assert.Contains("backup", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("ciphertext")]
    [InlineData("tag")]
    [InlineData("nonce")]
    public void Decrypt_DetectsTamperedCipherFields(string field)
    {
        var envelope = VaultCrypto.Encrypt(SampleData(), MasterPassword, VaultFormats.Vault, FastKdf);
        var node = JsonNode.Parse(envelope)!.AsObject();
        var cipher = node["cipher"]!.AsObject();
        var bytes = Convert.FromBase64String(cipher[field]!.GetValue<string>());
        bytes[0] ^= 0xFF;
        cipher[field] = Convert.ToBase64String(bytes);
        var tampered = node.ToJsonString();

        Assert.Throws<VaultAuthenticationException>(() =>
            VaultCrypto.Decrypt(tampered, MasterPassword, VaultFormats.Vault));
    }

    [Fact]
    public void Decrypt_DetectsTamperedHeaderParameters()
    {
        var envelope = VaultCrypto.Encrypt(SampleData(), MasterPassword, VaultFormats.Vault, FastKdf);

        var saltNode = JsonNode.Parse(envelope)!.AsObject();
        var salt = Convert.FromBase64String(saltNode["kdf"]!["salt"]!.GetValue<string>());
        salt[0] ^= 0xFF;
        saltNode["kdf"]!["salt"] = Convert.ToBase64String(salt);
        Assert.Throws<VaultAuthenticationException>(() =>
            VaultCrypto.Decrypt(saltNode.ToJsonString(), MasterPassword, VaultFormats.Vault));

        var iterationsNode = JsonNode.Parse(envelope)!.AsObject();
        iterationsNode["kdf"]!["iterations"] = iterationsNode["kdf"]!["iterations"]!.GetValue<int>() + 1;
        Assert.Throws<VaultAuthenticationException>(() =>
            VaultCrypto.Decrypt(iterationsNode.ToJsonString(), MasterPassword, VaultFormats.Vault));

        var versionNode = JsonNode.Parse(envelope)!.AsObject();
        versionNode["version"] = 99;
        Assert.Throws<VaultFormatException>(() =>
            VaultCrypto.Decrypt(versionNode.ToJsonString(), MasterPassword, VaultFormats.Vault));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("null")]
    public void ParseEnvelope_RejectsMalformedJson(string json)
    {
        Assert.Throws<VaultFormatException>(() => VaultCrypto.ParseEnvelope(json, VaultFormats.Vault));
    }

    [Fact]
    public void EncryptWithKey_UsesFreshNonceEveryTime()
    {
        var salt = RandomNumberGenerator.GetBytes(VaultCrypto.SaltSize);
        var key = VaultCrypto.DeriveKey(MasterPassword, salt, FastKdf);
        var kdfInfo = new KdfInfo
        {
            MemoryKiB = FastKdf.MemoryKiB,
            Iterations = FastKdf.Iterations,
            Parallelism = FastKdf.Parallelism,
            Salt = Convert.ToBase64String(salt),
        };

        var first = VaultCrypto.EncryptWithKey(SampleData(), key, kdfInfo, VaultFormats.Vault);
        var second = VaultCrypto.EncryptWithKey(SampleData(), key, kdfInfo, VaultFormats.Vault);

        var firstNonce = VaultCrypto.ParseEnvelope(first, VaultFormats.Vault).Cipher.Nonce;
        var secondNonce = VaultCrypto.ParseEnvelope(second, VaultFormats.Vault).Cipher.Nonce;
        Assert.NotEqual(firstNonce, secondNonce);
        Assert.NotEqual(
            VaultCrypto.ParseEnvelope(first, VaultFormats.Vault).Cipher.Ciphertext,
            VaultCrypto.ParseEnvelope(second, VaultFormats.Vault).Cipher.Ciphertext);

        Assert.Equal(2, VaultCrypto.DecryptWithKey(second, key, VaultFormats.Vault).Authenticators.Count);
        CryptographicOperations.ZeroMemory(key);
    }

    [Fact]
    public void DefaultKdf_IsArgon2idWithReasonableWorkFactor()
    {
        Assert.Equal(65536, KdfConfig.Default.MemoryKiB);
        Assert.Equal(3, KdfConfig.Default.Iterations);
        Assert.Equal(2, KdfConfig.Default.Parallelism);

        var envelope = VaultCrypto.Encrypt(SampleData(), MasterPassword, VaultFormats.Vault);
        var parsed = VaultCrypto.ParseEnvelope(envelope, VaultFormats.Vault);
        Assert.Equal(65536, parsed.Kdf.MemoryKiB);
        Assert.Equal(3, parsed.Kdf.Iterations);
        Assert.Equal(2, parsed.Kdf.Parallelism);
        Assert.True(Convert.FromBase64String(parsed.Kdf.Salt).Length >= 16);
    }

    [Fact]
    public async Task VaultService_CreateSaveLockUnlock_RoundTrips()
    {
        using var temp = new TempDirectory();
        using var service = new VaultService(temp.Path, FastKdf);

        Assert.False(service.VaultExists);
        Assert.False(service.IsUnlocked);

        await service.CreateAsync(MasterPassword);
        Assert.True(service.VaultExists);
        Assert.True(service.IsUnlocked);
        Assert.NotNull(service.Data);

        var data = SampleData();
        await service.SaveAsync(data);
        Assert.True(File.Exists(service.VaultPath));
        Assert.True(File.Exists(service.BackupPath));

        var vaultText = await File.ReadAllTextAsync(service.VaultPath);
        Assert.DoesNotContain("tr0ub4dor", vaultText);
        Assert.DoesNotContain("JBSWY3DPEHPK3PXP", vaultText);
        Assert.DoesNotContain(MasterPassword, vaultText);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));

        service.Lock();
        Assert.False(service.IsUnlocked);
        Assert.Null(service.Data);

        await Assert.ThrowsAsync<VaultAuthenticationException>(() => service.UnlockAsync("definitely wrong"));
        Assert.False(service.IsUnlocked);

        await service.UnlockAsync(MasterPassword);
        Assert.True(service.IsUnlocked);
        Assert.Equal(2, service.Data!.Authenticators.Count);
        Assert.Equal("tr0ub4dor&3-super-secret!", service.Data.Passwords[0].Password);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));
    }

    [Fact]
    public async Task VaultService_CreateTwice_Throws()
    {
        using var temp = new TempDirectory();
        using var service = new VaultService(temp.Path, FastKdf);
        await service.CreateAsync(MasterPassword);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(MasterPassword));
    }

    [Fact]
    public async Task VaultService_RecoversFromBackup_WhenMainFileIsCorrupted()
    {
        using var temp = new TempDirectory();
        using var service = new VaultService(temp.Path, FastKdf);
        await service.CreateAsync(MasterPassword);

        var oneEntry = new VaultData
        {
            Authenticators = [new AuthEntry { Name = "First", Account = "one@example.com", Secret = "JBSWY3DPEHPK3PXP" }],
        };
        await service.SaveAsync(oneEntry);

        var twoEntries = new VaultData
        {
            Authenticators =
            [
                new AuthEntry { Name = "First", Account = "one@example.com", Secret = "JBSWY3DPEHPK3PXP" },
                new AuthEntry { Name = "Second", Account = "two@example.com", Secret = "MFRGGZDFMZTWQ2LK" },
            ],
        };
        await service.SaveAsync(twoEntries);
        service.Lock();

        // Main file gets damaged; the .bak holds the previous save (one entry).
        await File.WriteAllTextAsync(service.VaultPath, "{ this is not a vault");
        await service.UnlockAsync(MasterPassword);

        Assert.True(service.IsUnlocked);
        Assert.Single(service.Data!.Authenticators);
        Assert.Equal("First", service.Data.Authenticators[0].Name);

        // The main file has been restored from the readable snapshot.
        Assert.True(VaultCrypto.ParseEnvelope(await File.ReadAllTextAsync(service.VaultPath), VaultFormats.Vault).Cipher.Ciphertext.Length > 0);
    }

    [Fact]
    public async Task VaultService_RecoversFromBackup_WhenMainFileIsMissing()
    {
        using var temp = new TempDirectory();
        using var service = new VaultService(temp.Path, FastKdf);
        await service.CreateAsync(MasterPassword);
        await service.SaveAsync(new VaultData
        {
            Authenticators = [new AuthEntry { Name = "First", Account = "one@example.com", Secret = "JBSWY3DPEHPK3PXP" }],
        });
        service.Lock();

        File.Delete(service.VaultPath);
        Assert.True(service.VaultExists);

        await service.UnlockAsync(MasterPassword);
        Assert.True(service.IsUnlocked);
        Assert.True(File.Exists(service.VaultPath));
    }

    [Fact]
    public async Task VaultService_ChangePassword_InvalidatesOldPassword()
    {
        using var temp = new TempDirectory();
        using var service = new VaultService(temp.Path, FastKdf);
        await service.CreateAsync(MasterPassword);
        var data = SampleData();
        await service.SaveAsync(data);

        const string newPassword = "a brand new master phrase 2026";
        await service.ChangePasswordAsync(newPassword, data);
        service.Lock();

        // The previous snapshot must also be re-encrypted with the new password, not left under the old one.
        var backupJson = await File.ReadAllTextAsync(service.BackupPath);
        Assert.Throws<VaultAuthenticationException>(() =>
            VaultCrypto.Decrypt(backupJson, MasterPassword, VaultFormats.Vault));

        await Assert.ThrowsAsync<VaultAuthenticationException>(() => service.UnlockAsync(MasterPassword));
        await service.UnlockAsync(newPassword);
        Assert.Equal(2, service.Data!.Authenticators.Count);
    }

    [Fact]
    public async Task VaultService_WrongPassword_DoesNotFallBackToBackupSnapshot()
    {
        using var temp = new TempDirectory();
        using var service = new VaultService(temp.Path, FastKdf);
        await service.CreateAsync(MasterPassword);
        await service.SaveAsync(SampleData());
        service.Lock();

        // The .bak holds an earlier snapshot with the same password, but a wrong password must still fail.
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => service.UnlockAsync("wrong password 123"));
        Assert.False(service.IsUnlocked);
    }

    [Fact]
    public async Task VaultService_VerifyPassword_ChecksWithoutChangingSessionOrFiles()
    {
        using var temp = new TempDirectory();
        using var service = new VaultService(temp.Path, FastKdf);
        await service.CreateAsync(MasterPassword);
        await service.SaveAsync(SampleData());
        service.Lock();

        var vaultBefore = await File.ReadAllTextAsync(service.VaultPath);
        var backupBefore = await File.ReadAllTextAsync(service.BackupPath);

        Assert.True(await service.VerifyPasswordAsync(MasterPassword));
        Assert.False(service.IsUnlocked);
        Assert.Null(service.Data);
        Assert.Equal(vaultBefore, await File.ReadAllTextAsync(service.VaultPath));
        Assert.Equal(backupBefore, await File.ReadAllTextAsync(service.BackupPath));

        await Assert.ThrowsAsync<VaultAuthenticationException>(() => service.VerifyPasswordAsync("wrong password 123"));
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => service.VerifyPasswordAsync(string.Empty));
        Assert.False(service.IsUnlocked);

        // Verification works while the service is already unlocked and keeps the session intact.
        await service.UnlockAsync(MasterPassword);
        Assert.True(await service.VerifyPasswordAsync(MasterPassword));
        Assert.True(service.IsUnlocked);
        Assert.Equal(2, service.Data!.Authenticators.Count);
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => service.VerifyPasswordAsync("wrong password 123"));
        Assert.True(service.IsUnlocked);

        // And it still works after locking again.
        service.Lock();
        Assert.True(await service.VerifyPasswordAsync(MasterPassword));
        Assert.False(service.IsUnlocked);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));
    }

    [Fact]
    public async Task VaultService_VerifyPassword_DoesNotFallBackToOldPasswordSnapshot()
    {
        using var temp = new TempDirectory();
        using var service = new VaultService(temp.Path, FastKdf);
        await service.CreateAsync(MasterPassword);
        await service.SaveAsync(SampleData());
        service.Lock();

        // Keep a copy of the snapshot encrypted with the old password, then change the password.
        var oldSnapshot = await File.ReadAllTextAsync(service.BackupPath);
        await service.UnlockAsync(MasterPassword);
        const string newPassword = "a brand new master phrase 2026";
        await service.ChangePasswordAsync(newPassword, SampleData());
        service.Lock();

        // Simulate a stale snapshot left behind under the old password.
        await File.WriteAllTextAsync(service.BackupPath, oldSnapshot);

        // The main vault is valid and the old password must be rejected, never accepted through the stale snapshot.
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => service.VerifyPasswordAsync(MasterPassword));
        Assert.True(await service.VerifyPasswordAsync(newPassword));
    }

    [Fact]
    public async Task VaultService_VerifyPassword_UsesBackupWhenMainFileIsCorrupted()
    {
        using var temp = new TempDirectory();
        using var service = new VaultService(temp.Path, FastKdf);
        await service.CreateAsync(MasterPassword);
        await service.SaveAsync(SampleData());
        service.Lock();

        await File.WriteAllTextAsync(service.VaultPath, "{ broken");
        Assert.True(await service.VerifyPasswordAsync(MasterPassword));
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => service.VerifyPasswordAsync("wrong password 123"));

        // Verification never rewrites files; the next real unlock performs the recovery.
        Assert.Equal("{ broken", await File.ReadAllTextAsync(service.VaultPath));
        await service.UnlockAsync(MasterPassword);
        Assert.True(service.IsUnlocked);
    }

    [Fact]
    public async Task VaultService_VerifyPassword_ThrowsFormatErrorWhenNoVaultExists()
    {
        using var temp = new TempDirectory();
        using var service = new VaultService(temp.Path, FastKdf);
        await Assert.ThrowsAsync<VaultFormatException>(() => service.VerifyPasswordAsync(MasterPassword));
    }

    [Fact]
    public async Task VaultService_AfterLock_CannotSaveOrChangePassword()
    {
        using var temp = new TempDirectory();
        using var service = new VaultService(temp.Path, FastKdf);
        await service.CreateAsync(MasterPassword);
        service.Lock();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAsync(new VaultData()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ChangePasswordAsync("another long password", new VaultData()));
    }

    [Fact]
    public async Task VaultService_RejectsWeakMasterPassword()
    {
        using var temp = new TempDirectory();
        using var service = new VaultService(temp.Path, FastKdf);

        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync("short"));
        Assert.False(service.VaultExists);
    }

    [Fact]
    public async Task EncryptedBackup_RoundTrips_AndRejectsWrongPasswordsAndFiles()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "backup.xbackup");
        var data = SampleData();

        await VaultService.ExportBackupAsync(path, "backup password 2026", data);
        var text = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("tr0ub4dor", text);
        Assert.DoesNotContain("JBSWY3DPEHPK3PXP", text);
        Assert.Equal("xuthenticator-backup", VaultCrypto.ParseEnvelope(text, VaultFormats.Backup).Format);

        var restored = await VaultService.ImportBackupAsync(path, "backup password 2026");
        Assert.Equal(2, restored.Authenticators.Count);
        Assert.Single(restored.Passwords);
        Assert.Equal("tr0ub4dor&3-super-secret!", restored.Passwords[0].Password);

        await Assert.ThrowsAsync<VaultAuthenticationException>(() => VaultService.ImportBackupAsync(path, "wrong password 2026"));

        var vaultPath = Path.Combine(temp.Path, "vault.xvault");
        using (var service = new VaultService(temp.Path, FastKdf))
        {
            await service.CreateAsync(MasterPassword);
            File.Copy(service.VaultPath, Path.Combine(temp.Path, "fake.xbackup"), overwrite: true);
        }

        await Assert.ThrowsAsync<VaultFormatException>(() => VaultService.ImportBackupAsync(Path.Combine(temp.Path, "fake.xbackup"), MasterPassword));
        await Assert.ThrowsAsync<VaultFormatException>(() => VaultService.ImportBackupAsync(Path.Combine(temp.Path, "missing.xbackup"), "backup password 2026"));
    }

    [Fact]
    public async Task EncryptedBackup_RejectsWeakPassword()
    {
        using var temp = new TempDirectory();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            VaultService.ExportBackupAsync(Path.Combine(temp.Path, "backup.xbackup"), "short", SampleData()));
    }
}

public class PasswordPolicyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("short")]
    [InlineData("123456789")]
    public void MasterPassword_RejectsTooShortOrEmpty(string? password)
    {
        Assert.False(PasswordPolicy.TryValidateMasterPassword(password, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData("1234567890")]
    [InlineData("correct horse battery staple")]
    [InlineData("p@ss w0rd with spaces")]
    public void MasterPassword_AcceptsTenOrMoreCharacters(string password)
    {
        Assert.True(PasswordPolicy.TryValidateMasterPassword(password, out var error));
        Assert.Equal(string.Empty, error);
    }

    [Fact]
    public void Strength_IncreasesWithLengthAndVariety()
    {
        var weak = PasswordPolicy.EvaluateStrength("aaaaaaaaaa");
        var shortMix = PasswordPolicy.EvaluateStrength("Ab3!x");
        var decent = PasswordPolicy.EvaluateStrength("Correct-Horse-42!");
        var strong = PasswordPolicy.EvaluateStrength("vK9$mQ2#xL7@pT4!wZ8&nR3^");

        Assert.True(weak.Score <= 1);
        Assert.True(shortMix.Score <= 1);
        Assert.True(decent.Score >= 3);
        Assert.Equal(4, strong.Score);
        Assert.Equal("Very strong", strong.Label);
        Assert.InRange(strong.Fraction, 0, 1);
    }
}
