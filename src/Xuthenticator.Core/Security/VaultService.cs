using System.Security.Cryptography;
using System.Text;
using Xuthenticator.Core.Models;

namespace Xuthenticator.Core.Security;

/// <summary>
/// Owns the encrypted vault file, its cached in-memory session key and atomic persistence.
/// The plaintext vault exists in memory only while unlocked and is never written to disk.
/// </summary>
public sealed class VaultService : IDisposable
{
    public const string VaultFileName = "vault.xvault";
    public const string BackupSuffix = ".bak";

    private readonly KdfConfig _kdfConfig;
    private byte[]? _key;
    private KdfInfo? _kdfInfo;
    private bool _disposed;

    public VaultService(string dataDirectory, KdfConfig? kdfConfig = null)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            throw new ArgumentException("A data directory is required.", nameof(dataDirectory));
        }

        DataDirectory = Path.GetFullPath(dataDirectory);
        _kdfConfig = kdfConfig ?? KdfConfig.Default;
    }

    public string DataDirectory { get; }

    public string VaultPath => Path.Combine(DataDirectory, VaultFileName);

    public string BackupPath => VaultPath + BackupSuffix;

    public bool VaultExists => File.Exists(VaultPath) || File.Exists(BackupPath);

    public bool IsUnlocked => _key is not null && Data is not null;

    public VaultData? Data { get; private set; }

    public async Task CreateAsync(string password, VaultData? initial = null, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!PasswordPolicy.TryValidateMasterPassword(password, out var error))
        {
            throw new ArgumentException(error, nameof(password));
        }

        if (VaultExists)
        {
            throw new InvalidOperationException("A vault already exists in this data directory.");
        }

        Directory.CreateDirectory(DataDirectory);
        var data = initial ?? new VaultData();
        var salt = RandomNumberGenerator.GetBytes(VaultCrypto.SaltSize);
        var kdfInfo = new KdfInfo
        {
            Algorithm = "Argon2id",
            MemoryKiB = _kdfConfig.MemoryKiB,
            Iterations = _kdfConfig.Iterations,
            Parallelism = _kdfConfig.Parallelism,
            Salt = Convert.ToBase64String(salt),
        };

        var (key, envelopeJson) = await Task.Run(() =>
        {
            var derivedKey = VaultCrypto.DeriveKey(password, salt, _kdfConfig);
            try
            {
                var json = VaultCrypto.EncryptWithKey(data, derivedKey, kdfInfo, VaultFormats.Vault);
                return (derivedKey, json);
            }
            catch
            {
                CryptographicOperations.ZeroMemory(derivedKey);
                throw;
            }
        }, cancellationToken).ConfigureAwait(false);

        try
        {
            await WriteFileAtomicAsync(VaultPath, envelopeJson, keepBackup: false, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(key);
            throw;
        }

        _key = key;
        _kdfInfo = kdfInfo;
        Data = data;
    }

    /// <summary>
    /// Unlocks the vault. Recovers from the previous encrypted snapshot if the main file is damaged.
    /// Throws <see cref="VaultAuthenticationException"/> for a wrong password and
    /// <see cref="VaultFormatException"/> when no readable vault can be found.
    /// </summary>
    public async Task UnlockAsync(string password, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (string.IsNullOrEmpty(password))
        {
            throw new VaultAuthenticationException("Enter your master password.");
        }

        if (!VaultExists)
        {
            throw new VaultFormatException("No vault exists yet.");
        }

        VaultFormatException? formatFailure = null;

        if (File.Exists(VaultPath))
        {
            var mainAttempt = await TryUnlockFileAsync(VaultPath, password, cancellationToken).ConfigureAwait(false);
            if (mainAttempt.Succeeded)
            {
                AdoptUnlocked(mainAttempt);
                return;
            }

            if (mainAttempt.AuthError is not null)
            {
                // A structurally valid vault with the wrong key/password must never fall back to
                // the previous snapshot: that snapshot could still be encrypted with an old password.
                throw mainAttempt.AuthError;
            }

            formatFailure = mainAttempt.FormatError;
        }

        // Only structural corruption or a missing main file triggers recovery from the encrypted snapshot.
        if (File.Exists(BackupPath))
        {
            var backupAttempt = await TryUnlockFileAsync(BackupPath, password, cancellationToken).ConfigureAwait(false);
            if (backupAttempt.Succeeded)
            {
                await WriteFileAtomicAsync(VaultPath, backupAttempt.Json!, keepBackup: false, cancellationToken).ConfigureAwait(false);
                AdoptUnlocked(backupAttempt);
                return;
            }

            if (backupAttempt.AuthError is not null)
            {
                throw backupAttempt.AuthError;
            }

            formatFailure ??= backupAttempt.FormatError;
        }

        throw formatFailure ?? new VaultFormatException("The vault could not be opened.");
    }

    /// <summary>
    /// Checks a password against the stored vault without touching the current session or writing any file.
    /// Uses the same rules as <see cref="UnlockAsync"/>: a structurally valid vault with a wrong password
    /// never falls back to the previous encrypted snapshot.
    /// </summary>
    public async Task<bool> VerifyPasswordAsync(string password, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (string.IsNullOrEmpty(password))
        {
            throw new VaultAuthenticationException("Enter your master password.");
        }

        if (!VaultExists)
        {
            throw new VaultFormatException("No vault exists yet.");
        }

        VaultFormatException? formatFailure = null;

        if (File.Exists(VaultPath))
        {
            var mainAttempt = await TryUnlockFileAsync(VaultPath, password, cancellationToken).ConfigureAwait(false);
            if (mainAttempt.Succeeded)
            {
                ZeroAttemptKey(mainAttempt);
                return true;
            }

            if (mainAttempt.AuthError is not null)
            {
                throw mainAttempt.AuthError;
            }

            formatFailure = mainAttempt.FormatError;
        }

        if (File.Exists(BackupPath))
        {
            var backupAttempt = await TryUnlockFileAsync(BackupPath, password, cancellationToken).ConfigureAwait(false);
            if (backupAttempt.Succeeded)
            {
                ZeroAttemptKey(backupAttempt);
                return true;
            }

            if (backupAttempt.AuthError is not null)
            {
                throw backupAttempt.AuthError;
            }

            formatFailure ??= backupAttempt.FormatError;
        }

        throw formatFailure ?? new VaultFormatException("The vault could not be opened.");
    }

    private static void ZeroAttemptKey(UnlockAttempt attempt)
    {
        if (attempt.Key is not null)
        {
            CryptographicOperations.ZeroMemory(attempt.Key);
        }
    }

    private sealed class UnlockAttempt
    {
        public bool Succeeded { get; init; }

        public byte[]? Key { get; init; }

        public VaultData? Data { get; init; }

        public KdfInfo? KdfInfo { get; init; }

        public string? Json { get; init; }

        public VaultAuthenticationException? AuthError { get; init; }

        public VaultFormatException? FormatError { get; init; }
    }

    private static async Task<UnlockAttempt> TryUnlockFileAsync(string path, string password, CancellationToken cancellationToken)
    {
        string json;
        try
        {
            json = await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new UnlockAttempt { FormatError = new VaultFormatException($"The vault file could not be read: {ex.Message}") };
        }

        try
        {
            var envelope = VaultCrypto.ParseEnvelope(json, VaultFormats.Vault);
            var salt = Convert.FromBase64String(envelope.Kdf.Salt);
            var nonce = Convert.FromBase64String(envelope.Cipher.Nonce);
            var tag = Convert.FromBase64String(envelope.Cipher.Tag);
            _ = Convert.FromBase64String(envelope.Cipher.Ciphertext);
            if (salt.Length < VaultCrypto.SaltSize || nonce.Length != VaultCrypto.NonceSize || tag.Length != VaultCrypto.TagSize)
            {
                return new UnlockAttempt { FormatError = new VaultFormatException("The encrypted file is incomplete.") };
            }

            var config = new KdfConfig(envelope.Kdf.MemoryKiB, envelope.Kdf.Iterations, envelope.Kdf.Parallelism);
            var key = await Task.Run(() => VaultCrypto.DeriveKey(password, salt, config), cancellationToken).ConfigureAwait(false);
            try
            {
                var data = VaultCrypto.DecryptWithKey(envelope, key, VaultFormats.Vault);
                return new UnlockAttempt
                {
                    Succeeded = true,
                    Key = key,
                    Data = data,
                    Json = json,
                    KdfInfo = new KdfInfo
                    {
                        Algorithm = envelope.Kdf.Algorithm,
                        MemoryKiB = envelope.Kdf.MemoryKiB,
                        Iterations = envelope.Kdf.Iterations,
                        Parallelism = envelope.Kdf.Parallelism,
                        Salt = envelope.Kdf.Salt,
                    },
                };
            }
            catch (VaultAuthenticationException ex)
            {
                CryptographicOperations.ZeroMemory(key);
                return new UnlockAttempt { AuthError = ex };
            }
            catch (VaultFormatException ex)
            {
                CryptographicOperations.ZeroMemory(key);
                return new UnlockAttempt { FormatError = ex };
            }
            catch
            {
                CryptographicOperations.ZeroMemory(key);
                throw;
            }
        }
        catch (FormatException)
        {
            return new UnlockAttempt { FormatError = new VaultFormatException("The encrypted file contains invalid Base64 data.") };
        }
        catch (VaultFormatException ex)
        {
            return new UnlockAttempt { FormatError = ex };
        }
    }

    private void AdoptUnlocked(UnlockAttempt attempt)
    {
        _key = attempt.Key;
        _kdfInfo = attempt.KdfInfo;
        Data = attempt.Data;
    }

    public async Task SaveAsync(VaultData data, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(data);

        var key = _key;
        var kdfInfo = _kdfInfo;
        if (key is null || kdfInfo is null)
        {
            throw new InvalidOperationException("The vault is locked.");
        }

        var envelopeJson = await Task.Run(
            () => VaultCrypto.EncryptWithKey(data, key, kdfInfo, VaultFormats.Vault),
            cancellationToken).ConfigureAwait(false);

        await WriteFileAtomicAsync(VaultPath, envelopeJson, keepBackup: true, cancellationToken).ConfigureAwait(false);
        Data = data;
    }

    public async Task ChangePasswordAsync(string newPassword, VaultData data, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(data);

        if (!PasswordPolicy.TryValidateMasterPassword(newPassword, out var error))
        {
            throw new ArgumentException(error, nameof(newPassword));
        }

        if (_key is null || _kdfInfo is null)
        {
            throw new InvalidOperationException("The vault is locked.");
        }

        var salt = RandomNumberGenerator.GetBytes(VaultCrypto.SaltSize);
        var kdfInfo = new KdfInfo
        {
            Algorithm = "Argon2id",
            MemoryKiB = _kdfConfig.MemoryKiB,
            Iterations = _kdfConfig.Iterations,
            Parallelism = _kdfConfig.Parallelism,
            Salt = Convert.ToBase64String(salt),
        };

        var (newKey, envelopeJson) = await Task.Run(() =>
        {
            var derivedKey = VaultCrypto.DeriveKey(newPassword, salt, _kdfConfig);
            try
            {
                var json = VaultCrypto.EncryptWithKey(data, derivedKey, kdfInfo, VaultFormats.Vault);
                return (derivedKey, json);
            }
            catch
            {
                CryptographicOperations.ZeroMemory(derivedKey);
                throw;
            }
        }, cancellationToken).ConfigureAwait(false);

        try
        {
            await WriteFileAtomicAsync(VaultPath, envelopeJson, keepBackup: true, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(newKey);
            throw;
        }

        // Do not leave a previous snapshot encrypted with the old password behind.
        try
        {
            await WriteFileAtomicAsync(BackupPath, envelopeJson, keepBackup: false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(BackupPath);
            }
            catch (Exception cleanupEx) when (cleanupEx is IOException or UnauthorizedAccessException)
            {
                // Best effort: the main vault is already protected by the new password.
            }
        }

        var oldKey = _key;
        _key = newKey;
        _kdfInfo = kdfInfo;
        Data = data;
        if (oldKey is not null)
        {
            CryptographicOperations.ZeroMemory(oldKey);
        }
    }

    public void Lock()
    {
        if (_key is not null)
        {
            CryptographicOperations.ZeroMemory(_key);
            _key = null;
        }

        _kdfInfo = null;
        Data = null;
    }

    public static async Task ExportBackupAsync(string path, string backupPassword, VaultData data,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(data);
        if (!PasswordPolicy.TryValidateBackupPassword(backupPassword, out var error))
        {
            throw new ArgumentException(error, nameof(backupPassword));
        }

        var envelopeJson = await Task.Run(
            () => VaultCrypto.Encrypt(data, backupPassword, VaultFormats.Backup),
            cancellationToken).ConfigureAwait(false);
        await WriteFileAtomicAsync(path, envelopeJson, keepBackup: false, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<VaultData> ImportBackupAsync(string path, string backupPassword,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string json;
        try
        {
            json = await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new VaultFormatException($"The backup file could not be read: {ex.Message}");
        }

        return await Task.Run(
            () => VaultCrypto.Decrypt(json, backupPassword, VaultFormats.Backup),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes text to a temporary file in the same directory, flushes it to disk and atomically swaps it in.
    /// When <paramref name="keepBackup"/> is true the previous file becomes "&lt;path&gt;.bak".
    /// </summary>
    public static async Task WriteFileAtomicAsync(string path, string content, bool keepBackup,
        CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(directory))
        {
            throw new InvalidOperationException("The target path is invalid.");
        }

        Directory.CreateDirectory(directory);
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        var backupPath = fullPath + BackupSuffix;
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content);

        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             bufferSize: 8192, useAsync: true))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            if (keepBackup && File.Exists(fullPath))
            {
                try
                {
                    File.Replace(tempPath, fullPath, backupPath, ignoreMetadataErrors: true);
                }
                catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException)
                {
                    File.Copy(fullPath, backupPath, overwrite: true);
                    File.Move(tempPath, fullPath, overwrite: true);
                }
            }
            else
            {
                File.Move(tempPath, fullPath, overwrite: true);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of an encrypted temporary file.
                }
            }
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Lock();
        _disposed = true;
    }
}
