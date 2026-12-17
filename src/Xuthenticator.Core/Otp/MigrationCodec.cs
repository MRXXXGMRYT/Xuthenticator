using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Xuthenticator.Core.Models;

namespace Xuthenticator.Core.Otp;

public sealed class MigrationParseResult
{
    public List<AuthEntry> Entries { get; } = [];

    public List<string> Warnings { get; } = [];

    public int Version { get; set; }

    public int BatchSize { get; set; }

    public int BatchIndex { get; set; }

    public int BatchId { get; set; }
}

/// <summary>
/// Google Authenticator's otpauth-migration://offline?data=... payload, implemented without a protobuf dependency.
/// Wire format matches migration.proto:
///   MigrationPayload { repeated OtpParameters otp_parameters = 1; int32 version = 2;
///                      int32 batch_size = 3; int32 batch_index = 4; int32 batch_id = 5; }
///   OtpParameters    { bytes secret = 1; string name = 2; string issuer = 3;
///                      Algorithm algorithm = 4; DigitCount digits = 5; OtpType type = 6; int64 counter = 7; }
/// </summary>
public static class MigrationCodec
{
    public const string Scheme = "otpauth-migration";
    public const int DefaultMaxPerBatch = 10;

    private const int AlgorithmSha1 = 1;
    private const int AlgorithmSha256 = 2;
    private const int AlgorithmSha512 = 3;
    private const int AlgorithmMd5 = 4;

    private const int DigitsSix = 1;
    private const int DigitsEight = 2;

    private const int TypeHotp = 1;
    private const int TypeTotp = 2;

    public static bool IsMigrationUri(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        text.TrimStart().StartsWith("otpauth-migration://", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Encodes entries into one or more batch URIs, at most <paramref name="maxPerBatch"/> accounts per QR code.
    /// </summary>
    public static IReadOnlyList<string> EncodeBatches(IReadOnlyList<AuthEntry> entries, int maxPerBatch = DefaultMaxPerBatch)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            throw new ArgumentException("At least one account is required.", nameof(entries));
        }

        if (maxPerBatch < 1 || maxPerBatch > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPerBatch));
        }

        foreach (var entry in entries)
        {
            if (!AuthEntryValidator.TryValidate(entry, out var error))
            {
                throw new ArgumentException($"'{entry.DisplayName}' is invalid: {error}", nameof(entries));
            }
        }

        var chunks = new List<List<AuthEntry>>();
        for (var i = 0; i < entries.Count; i += maxPerBatch)
        {
            chunks.Add(entries.Skip(i).Take(maxPerBatch).ToList());
        }

        var batchId = RandomNumberGenerator.GetInt32(1, int.MaxValue);
        var result = new List<string>(chunks.Count);
        for (var index = 0; index < chunks.Count; index++)
        {
            result.Add(EncodeBatch(chunks[index], index, chunks.Count, batchId));
        }

        return result;
    }

    public static string EncodeBatch(IReadOnlyList<AuthEntry> entries, int batchIndex, int batchSize, int batchId)
    {
        var bytes = EncodeProtobuf(entries, batchIndex, batchSize, batchId);
        return $"otpauth-migration://offline?data={Uri.EscapeDataString(Convert.ToBase64String(bytes))}";
    }

    public static byte[] EncodeProtobuf(IReadOnlyList<AuthEntry> entries, int batchIndex, int batchSize, int batchId)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            throw new ArgumentException("At least one account is required.", nameof(entries));
        }

        using var payload = new MemoryStream();
        foreach (var entry in entries)
        {
            var otp = EncodeOtpParameters(entry);
            WriteLengthDelimited(payload, 1, otp);
        }

        WriteVarintField(payload, 2, 1UL); // version
        WriteVarintField(payload, 3, (ulong)batchSize);
        WriteVarintField(payload, 4, (ulong)batchIndex);
        WriteVarintField(payload, 5, (uint)batchId);
        return payload.ToArray();
    }

    public static bool TryDecode(string? uriText, out MigrationParseResult? result, out string error)
    {
        result = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(uriText))
        {
            error = "The Google Authenticator link is empty.";
            return false;
        }

        var trimmed = uriText.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase))
        {
            error = "This is not an otpauth-migration:// link.";
            return false;
        }

        string? data = null;
        var query = uri.Query;
        if (query.StartsWith('?'))
        {
            query = query[1..];
        }

        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            if (equals < 0)
            {
                continue;
            }

            var key = pair[..equals];
            if (!key.Equals("data", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var raw = pair[(equals + 1)..];
            try
            {
                // Do not turn '+' into a space here: '+' is part of standard Base64.
                data = Uri.UnescapeDataString(raw.Replace(" ", "+", StringComparison.Ordinal));
            }
            catch (UriFormatException)
            {
                error = "The migration link contains malformed data.";
                return false;
            }

            break;
        }

        if (string.IsNullOrWhiteSpace(data))
        {
            error = "The migration link does not include a data payload.";
            return false;
        }

        byte[] payloadBytes;
        try
        {
            var normalized = data.Replace('-', '+').Replace('_', '/');
            var padding = (4 - normalized.Length % 4) % 4;
            normalized += new string('=', padding);
            payloadBytes = Convert.FromBase64String(normalized);
        }
        catch (FormatException)
        {
            error = "The migration payload is not valid Base64.";
            return false;
        }

        try
        {
            result = DecodeProtobuf(payloadBytes);
            if (result.Entries.Count == 0)
            {
                error = result.Warnings.Count > 0
                    ? $"No supported accounts were found. {result.Warnings[0]}"
                    : "No accounts were found in the migration payload.";
                result = null;
                return false;
            }

            return true;
        }
        catch (MigrationFormatException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static MigrationParseResult Decode(string uriText)
    {
        if (!TryDecode(uriText, out var result, out var error))
        {
            throw new FormatException(error);
        }

        return result!;
    }

    public static MigrationParseResult DecodeProtobuf(ReadOnlySpan<byte> payload)
    {
        var result = new MigrationParseResult();
        var reader = new ProtoReader(payload);

        while (reader.HasMore)
        {
            var tag = reader.ReadVarint();
            var field = (int)(tag >> 3);
            var wire = (int)(tag & 7);
            if (field == 0)
            {
                throw new MigrationFormatException("The migration payload contains an invalid field.");
            }

            switch (field)
            {
                case 1 when wire == 2:
                    var message = reader.ReadBytes();
                    DecodeOtpParameters(message, result);
                    break;
                case 2 when wire == 0:
                    result.Version = unchecked((int)reader.ReadVarint());
                    break;
                case 3 when wire == 0:
                    result.BatchSize = unchecked((int)reader.ReadVarint());
                    break;
                case 4 when wire == 0:
                    result.BatchIndex = unchecked((int)reader.ReadVarint());
                    break;
                case 5 when wire == 0:
                    result.BatchId = unchecked((int)reader.ReadVarint());
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }

        if (result.Version is not (0 or 1))
        {
            throw new MigrationFormatException($"Unsupported Google Authenticator migration version ({result.Version}).");
        }

        return result;
    }

    private static void DecodeOtpParameters(ReadOnlySpan<byte> message, MigrationParseResult result)
    {
        byte[] secret = [];
        var name = string.Empty;
        var issuer = string.Empty;
        var algorithm = 0;
        var digits = 0;
        var type = 0;
        var counter = 0L;

        var reader = new ProtoReader(message);
        while (reader.HasMore)
        {
            var tag = reader.ReadVarint();
            var field = (int)(tag >> 3);
            var wire = (int)(tag & 7);
            switch (field)
            {
                case 1 when wire == 2:
                    secret = reader.ReadBytes().ToArray();
                    break;
                case 2 when wire == 2:
                    name = Encoding.UTF8.GetString(reader.ReadBytes());
                    break;
                case 3 when wire == 2:
                    issuer = Encoding.UTF8.GetString(reader.ReadBytes());
                    break;
                case 4 when wire == 0:
                    algorithm = unchecked((int)reader.ReadVarint());
                    break;
                case 5 when wire == 0:
                    digits = unchecked((int)reader.ReadVarint());
                    break;
                case 6 when wire == 0:
                    type = unchecked((int)reader.ReadVarint());
                    break;
                case 7 when wire == 0:
                    counter = unchecked((long)reader.ReadVarint());
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }

        var label = ResolveLabel(name, issuer);
        if (string.IsNullOrWhiteSpace(label.Account))
        {
            result.Warnings.Add("Skipped an account without a name.");
            return;
        }

        if (secret.Length == 0)
        {
            result.Warnings.Add($"Skipped '{label.Account}' because its secret is empty.");
            return;
        }

        OtpAlgorithm parsedAlgorithm;
        switch (algorithm)
        {
            case 0:
            case AlgorithmSha1:
                parsedAlgorithm = OtpAlgorithm.Sha1;
                break;
            case AlgorithmSha256:
                parsedAlgorithm = OtpAlgorithm.Sha256;
                break;
            case AlgorithmSha512:
                parsedAlgorithm = OtpAlgorithm.Sha512;
                break;
            case AlgorithmMd5:
                result.Warnings.Add($"Skipped '{label.Account}' because MD5 codes are not supported.");
                return;
            default:
                result.Warnings.Add($"Skipped '{label.Account}' because it uses an unknown algorithm.");
                return;
        }

        int parsedDigits;
        switch (digits)
        {
            case 0:
            case DigitsSix:
                parsedDigits = 6;
                break;
            case DigitsEight:
                parsedDigits = 8;
                break;
            default:
                result.Warnings.Add($"Skipped '{label.Account}' because it uses an unsupported digit count.");
                return;
        }

        OtpKind kind;
        switch (type)
        {
            case 0:
            case TypeTotp:
                kind = OtpKind.Totp;
                break;
            case TypeHotp:
                kind = OtpKind.Hotp;
                break;
            default:
                result.Warnings.Add($"Skipped '{label.Account}' because it uses an unsupported code type.");
                return;
        }

        if (counter < 0)
        {
            result.Warnings.Add($"Skipped '{label.Account}' because its counter is invalid.");
            return;
        }

        var entry = new AuthEntry
        {
            Name = label.Name,
            Account = label.Account,
            Secret = Base32.Encode(secret),
            Kind = kind,
            Algorithm = parsedAlgorithm,
            Digits = parsedDigits,
            Period = OtpService.DefaultPeriod,
            Counter = kind == OtpKind.Hotp ? counter : 0,
        };

        if (!AuthEntryValidator.TryValidate(entry, out var validationError))
        {
            result.Warnings.Add($"Skipped '{label.Account}': {validationError}");
            return;
        }

        result.Entries.Add(entry);
    }

    private static (string Name, string Account) ResolveLabel(string? rawName, string? rawIssuer)
    {
        var name = (rawName ?? string.Empty).Trim();
        var issuer = (rawIssuer ?? string.Empty).Trim();

        if (name.Length > 0)
        {
            // Google Authenticator writes name as "Issuer:account". When the issuer is known,
            // strip that exact prefix first so issuers containing ':' still round-trip.
            if (issuer.Length > 0 &&
                name.StartsWith(issuer + ":", StringComparison.Ordinal) &&
                name.Length > issuer.Length + 1)
            {
                return (issuer, name[(issuer.Length + 1)..].Trim());
            }

            var colon = name.IndexOf(':');
            if (colon >= 0)
            {
                var left = name[..colon].Trim();
                var right = name[(colon + 1)..].Trim();
                if (right.Length > 0)
                {
                    return (issuer.Length > 0 ? issuer : left, right);
                }

                if (left.Length > 0)
                {
                    return (issuer, left);
                }
            }

            return (issuer, name);
        }

        return issuer.Length > 0 ? (string.Empty, issuer) : (string.Empty, string.Empty);
    }

    private static byte[] EncodeOtpParameters(AuthEntry entry)
    {
        using var stream = new MemoryStream();
        var secret = Base32.Decode(entry.Secret);
        WriteLengthDelimited(stream, 1, secret);

        var name = string.IsNullOrWhiteSpace(entry.Name)
            ? entry.Account.Trim()
            : $"{entry.Name.Trim()}:{entry.Account.Trim()}";
        WriteString(stream, 2, name);

        if (!string.IsNullOrWhiteSpace(entry.Name))
        {
            WriteString(stream, 3, entry.Name.Trim());
        }

        var algorithm = entry.Algorithm switch
        {
            OtpAlgorithm.Sha1 => AlgorithmSha1,
            OtpAlgorithm.Sha256 => AlgorithmSha256,
            OtpAlgorithm.Sha512 => AlgorithmSha512,
            _ => throw new ArgumentOutOfRangeException(nameof(entry), "Unsupported algorithm."),
        };
        WriteVarintField(stream, 4, (ulong)algorithm);

        WriteVarintField(stream, 5, (ulong)(entry.Digits == 8 ? DigitsEight : DigitsSix));
        WriteVarintField(stream, 6, (ulong)(entry.Kind == OtpKind.Hotp ? TypeHotp : TypeTotp));

        if (entry.Kind == OtpKind.Hotp || entry.Counter != 0)
        {
            WriteVarintField(stream, 7, (ulong)entry.Counter);
        }

        return stream.ToArray();
    }

    private static void WriteVarintField(Stream stream, int field, ulong value)
    {
        WriteVarint(stream, ((ulong)field << 3) | 0);
        WriteVarint(stream, value);
    }

    private static void WriteString(Stream stream, int field, string value)
    {
        WriteLengthDelimited(stream, field, Encoding.UTF8.GetBytes(value));
    }

    private static void WriteLengthDelimited(Stream stream, int field, ReadOnlySpan<byte> bytes)
    {
        WriteVarint(stream, ((ulong)field << 3) | 2);
        WriteVarint(stream, (ulong)bytes.Length);
        stream.Write(bytes);
    }

    private static void WriteVarint(Stream stream, ulong value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)((value & 0x7F) | 0x80));
            value >>= 7;
        }

        stream.WriteByte((byte)value);
    }

    private ref struct ProtoReader
    {
        private readonly ReadOnlySpan<byte> _data;
        private int _position;

        public ProtoReader(ReadOnlySpan<byte> data)
        {
            _data = data;
            _position = 0;
        }

        public bool HasMore => _position < _data.Length;

        public ulong ReadVarint()
        {
            ulong result = 0;
            var shift = 0;
            for (var i = 0; i < 10; i++)
            {
                if (_position >= _data.Length)
                {
                    throw new MigrationFormatException("The migration payload is truncated.");
                }

                var b = _data[_position++];
                result |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0)
                {
                    return result;
                }

                shift += 7;
            }

            throw new MigrationFormatException("The migration payload contains an invalid varint.");
        }

        public ReadOnlySpan<byte> ReadBytes()
        {
            var length = ReadVarint();
            if (length > int.MaxValue || (long)_position + (long)length > _data.Length)
            {
                throw new MigrationFormatException("The migration payload is truncated.");
            }

            var slice = _data.Slice(_position, (int)length);
            _position += (int)length;
            return slice;
        }

        public void Skip(int wireType)
        {
            switch (wireType)
            {
                case 0:
                    ReadVarint();
                    break;
                case 1:
                    Advance(8);
                    break;
                case 2:
                    var length = ReadVarint();
                    if (length > int.MaxValue)
                    {
                        throw new MigrationFormatException("The migration payload is malformed.");
                    }

                    Advance((int)length);
                    break;
                case 5:
                    Advance(4);
                    break;
                default:
                    throw new MigrationFormatException("The migration payload uses an unsupported wire type.");
            }
        }

        private void Advance(int count)
        {
            if (count < 0 || _position + count > _data.Length)
            {
                throw new MigrationFormatException("The migration payload is truncated.");
            }

            _position += count;
        }
    }
}

public sealed class MigrationFormatException : Exception
{
    public MigrationFormatException(string message) : base(message)
    {
    }
}
