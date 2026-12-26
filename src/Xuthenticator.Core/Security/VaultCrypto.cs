using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Konscious.Security.Cryptography;
using Xuthenticator.Core.Models;

namespace Xuthenticator.Core.Security;

public static class VaultFormats
{
    public const string Vault = "xuthenticator-vault";
    public const string Backup = "xuthenticator-backup";
    public const int CurrentVersion = 1;
}

public sealed class VaultAuthenticationException : Exception
{
    public VaultAuthenticationException(string message = "Incorrect password, or the encrypted data was modified.")
        : base(message)
    {
    }
}

public sealed class VaultFormatException : Exception
{
    public VaultFormatException(string message) : base(message)
    {
    }
}

/// <summary>
/// Argon2id parameters. MemorySize is expressed in KiB.
/// </summary>
public sealed record KdfConfig(int MemoryKiB, int Iterations, int Parallelism)
{
    public static KdfConfig Default { get; } = new(65536, 3, 2);

    public static KdfConfig Minimal { get; } = new(8192, 1, 1);
}

public sealed class VaultEnvelope
{
    public string Format { get; set; } = VaultFormats.Vault;

    public int Version { get; set; } = VaultFormats.CurrentVersion;

    public KdfInfo Kdf { get; set; } = new();

    public CipherInfo Cipher { get; set; } = new();

    public DateTimeOffset UpdatedUtc { get; set; }
}

public sealed class KdfInfo
{
    public string Algorithm { get; set; } = "Argon2id";

    public int MemoryKiB { get; set; }

    public int Iterations { get; set; }

    public int Parallelism { get; set; }

    public string Salt { get; set; } = string.Empty;
}

public sealed class CipherInfo
{
    public string Algorithm { get; set; } = "AES-256-GCM";

    public string Nonce { get; set; } = string.Empty;

    public string Tag { get; set; } = string.Empty;

    public string Ciphertext { get; set; } = string.Empty;
}

/// <summary>
/// Authenticated encryption for the local vault and encrypted backups.
/// Key derivation: Argon2id. Encryption: AES-256-GCM with a fresh 96-bit nonce per write.
/// </summary>
public static class VaultCrypto
{
    public const int SaltSize = 16;
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const int KeySize = 32;
    private const int MinMemoryKiB = 8192;
    private const int MaxMemoryKiB = 1024 * 1024;
    private const int MaxIterations = 32;
    private const int MaxParallelism = 16;

    public static readonly JsonSerializerOptions DataJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static readonly JsonSerializerOptions EnvelopeJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static byte[] DeriveKey(string password, byte[] salt, KdfConfig config)
    {
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(salt);
        ArgumentNullException.ThrowIfNull(config);

        if (salt.Length < SaltSize)
        {
            throw new ArgumentException("Salt is too short.", nameof(salt));
        }

        ValidateKdfBounds(config.MemoryKiB, config.Iterations, config.Parallelism);

        var passwordBytes = Encoding.UTF8.GetBytes(password);
        try
        {
            using var argon2 = new Argon2id(passwordBytes)
            {
                Salt = salt,
                MemorySize = config.MemoryKiB,
                Iterations = config.Iterations,
                DegreeOfParallelism = config.Parallelism,
            };
            return argon2.GetBytes(KeySize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    /// <summary>
    /// Encrypts data with a password using a fresh salt and fresh key. Used for backups and initial vault creation.
    /// </summary>
    public static string Encrypt(VaultData data, string password, string format = VaultFormats.Vault,
        KdfConfig? config = null, DateTimeOffset? updatedUtc = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        config ??= KdfConfig.Default;
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var kdf = new KdfInfo
        {
            Algorithm = "Argon2id",
            MemoryKiB = config.MemoryKiB,
            Iterations = config.Iterations,
            Parallelism = config.Parallelism,
            Salt = Convert.ToBase64String(salt),
        };

        var key = DeriveKey(password, salt, config);
        try
        {
            return EncryptWithKey(data, key, kdf, format, updatedUtc);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// Encrypts data using a cached session key. A new nonce is generated for every call.
    /// </summary>
    public static string EncryptWithKey(VaultData data, byte[] key, KdfInfo kdfInfo, string format,
        DateTimeOffset? updatedUtc = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(kdfInfo);
        if (key.Length != KeySize)
        {
            throw new ArgumentException("The encryption key must be 32 bytes.", nameof(key));
        }

        var salt = DecodeBase64Strict(kdfInfo.Salt, "salt");
        if (salt.Length < SaltSize)
        {
            throw new VaultFormatException("The vault header contains an invalid salt.");
        }

        ValidateKdfBounds(kdfInfo.MemoryKiB, kdfInfo.Iterations, kdfInfo.Parallelism);

        var plaintext = JsonSerializer.SerializeToUtf8Bytes(data, DataJsonOptions);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];
        var envelope = new VaultEnvelope
        {
            Format = format,
            Version = VaultFormats.CurrentVersion,
            Kdf = new KdfInfo
            {
                Algorithm = "Argon2id",
                MemoryKiB = kdfInfo.MemoryKiB,
                Iterations = kdfInfo.Iterations,
                Parallelism = kdfInfo.Parallelism,
                Salt = kdfInfo.Salt,
            },
            Cipher = new CipherInfo
            {
                Algorithm = "AES-256-GCM",
                Nonce = Convert.ToBase64String(nonce),
                Tag = Convert.ToBase64String(tag),
                Ciphertext = Convert.ToBase64String(ciphertext),
            },
            UpdatedUtc = updatedUtc ?? DateTimeOffset.UtcNow,
        };

        try
        {
            var aad = BuildAad(format, envelope.Version, kdfInfo, salt);
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);
            envelope.Cipher.Tag = Convert.ToBase64String(tag);
            envelope.Cipher.Ciphertext = Convert.ToBase64String(ciphertext);
            return JsonSerializer.Serialize(envelope, EnvelopeJsonOptions);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static VaultData Decrypt(string envelopeJson, string password, string expectedFormat = VaultFormats.Vault)
    {
        var envelope = ParseEnvelope(envelopeJson, expectedFormat);
        var salt = DecodeBase64Strict(envelope.Kdf.Salt, "salt");
        var config = new KdfConfig(envelope.Kdf.MemoryKiB, envelope.Kdf.Iterations, envelope.Kdf.Parallelism);
        var key = DeriveKey(password, salt, config);
        try
        {
            return DecryptWithKey(envelope, key, expectedFormat);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static VaultData DecryptWithKey(string envelopeJson, byte[] key, string expectedFormat = VaultFormats.Vault)
    {
        var envelope = ParseEnvelope(envelopeJson, expectedFormat);
        return DecryptWithKey(envelope, key, expectedFormat);
    }

    public static VaultData DecryptWithKey(VaultEnvelope envelope, byte[] key, string expectedFormat = VaultFormats.Vault)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(key);

        ValidateEnvelope(envelope, expectedFormat);
        if (key.Length != KeySize)
        {
            throw new ArgumentException("The encryption key must be 32 bytes.", nameof(key));
        }

        var salt = DecodeBase64Strict(envelope.Kdf.Salt, "salt");
        var nonce = DecodeBase64Strict(envelope.Cipher.Nonce, "nonce");
        var tag = DecodeBase64Strict(envelope.Cipher.Tag, "tag");
        var ciphertext = DecodeBase64Strict(envelope.Cipher.Ciphertext, "ciphertext");
        if (nonce.Length != NonceSize || tag.Length != TagSize)
        {
            throw new VaultFormatException("The encrypted payload has an invalid nonce or tag length.");
        }

        var plaintext = new byte[ciphertext.Length];
        try
        {
            var aad = BuildAad(envelope.Format, envelope.Version, envelope.Kdf, salt);
            using var aes = new AesGcm(key, TagSize);
            try
            {
                aes.Decrypt(nonce, ciphertext, tag, plaintext, aad);
            }
            catch (AuthenticationTagMismatchException)
            {
                throw new VaultAuthenticationException();
            }
            catch (CryptographicException)
            {
                throw new VaultAuthenticationException();
            }

            VaultData? data;
            try
            {
                data = JsonSerializer.Deserialize<VaultData>(plaintext, DataJsonOptions);
            }
            catch (JsonException)
            {
                throw new VaultFormatException("The decrypted vault data is not valid.");
            }

            if (data is null)
            {
                throw new VaultFormatException("The decrypted vault data is empty.");
            }

            data.Authenticators ??= [];
            data.Passwords ??= [];
            data.RecoveryEntries ??= [];
            data.BackupCodes ??= [];
            return data;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static VaultEnvelope ParseEnvelope(string envelopeJson, string expectedFormat)
    {
        if (string.IsNullOrWhiteSpace(envelopeJson))
        {
            throw new VaultFormatException("The encrypted file is empty.");
        }

        VaultEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<VaultEnvelope>(envelopeJson, EnvelopeJsonOptions);
        }
        catch (JsonException)
        {
            throw new VaultFormatException("The encrypted file is not a valid Xuthenticator file.");
        }

        if (envelope is null)
        {
            throw new VaultFormatException("The encrypted file is empty.");
        }

        ValidateEnvelope(envelope, expectedFormat);
        return envelope;
    }

    private static void ValidateEnvelope(VaultEnvelope envelope, string expectedFormat)
    {
        if (!string.Equals(envelope.Format, expectedFormat, StringComparison.Ordinal))
        {
            throw new VaultFormatException(expectedFormat == VaultFormats.Backup
                ? "This file is not an encrypted Xuthenticator backup."
                : "This file is not a valid Xuthenticator vault.");
        }

        if (envelope.Version != VaultFormats.CurrentVersion)
        {
            throw new VaultFormatException($"Unsupported vault version ({envelope.Version}).");
        }

        if (envelope.Kdf is null || envelope.Cipher is null)
        {
            throw new VaultFormatException("The encrypted file is missing required fields.");
        }

        if (!string.Equals(envelope.Kdf.Algorithm, "Argon2id", StringComparison.Ordinal))
        {
            throw new VaultFormatException("Unsupported key derivation algorithm.");
        }

        if (!string.Equals(envelope.Cipher.Algorithm, "AES-256-GCM", StringComparison.Ordinal))
        {
            throw new VaultFormatException("Unsupported encryption algorithm.");
        }

        try
        {
            ValidateKdfBounds(envelope.Kdf.MemoryKiB, envelope.Kdf.Iterations, envelope.Kdf.Parallelism);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new VaultFormatException(ex.Message);
        }

        if (string.IsNullOrWhiteSpace(envelope.Kdf.Salt) ||
            string.IsNullOrWhiteSpace(envelope.Cipher.Nonce) ||
            string.IsNullOrWhiteSpace(envelope.Cipher.Tag) ||
            string.IsNullOrWhiteSpace(envelope.Cipher.Ciphertext))
        {
            throw new VaultFormatException("The encrypted file is incomplete.");
        }
    }

    private static void ValidateKdfBounds(int memoryKiB, int iterations, int parallelism)
    {
        if (memoryKiB is < MinMemoryKiB or > MaxMemoryKiB)
        {
            throw new ArgumentOutOfRangeException(nameof(memoryKiB), "Argon2 memory parameter is out of range.");
        }

        if (iterations is < 1 or > MaxIterations)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations), "Argon2 iteration count is out of range.");
        }

        if (parallelism is < 1 or > MaxParallelism)
        {
            throw new ArgumentOutOfRangeException(nameof(parallelism), "Argon2 parallelism is out of range.");
        }
    }

    private static byte[] BuildAad(string format, int version, KdfInfo kdf, byte[] salt)
    {
        var text = string.Join('|',
            format,
            version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            kdf.Algorithm,
            kdf.MemoryKiB.ToString(System.Globalization.CultureInfo.InvariantCulture),
            kdf.Iterations.ToString(System.Globalization.CultureInfo.InvariantCulture),
            kdf.Parallelism.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Convert.ToBase64String(salt));
        return Encoding.UTF8.GetBytes(text);
    }

    private static byte[] DecodeBase64Strict(string value, string fieldName)
    {
        try
        {
            return Convert.FromBase64String(value);
        }
        catch (FormatException)
        {
            throw new VaultFormatException($"The encrypted file has an invalid {fieldName}.");
        }
    }
}
