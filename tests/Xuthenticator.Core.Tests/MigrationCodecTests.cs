using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;
using Xuthenticator.Core.Qr;

namespace Xuthenticator.Core.Tests;

public class MigrationCodecTests
{
    // Known-good payload from the Go otpauth migration test suite (Google Authenticator format).
    private const string KnownFixture =
        "otpauth-migration://offline?data=CjEKCkhlbGxvId6tvu8SGEV4YW1wbGU6YWxpY2VAZ29vZ2xlLmNvbRoHRXhhbXBsZTAC";

    // Same helper fixture encoded with standard Base64 (contains + and /).
    private const string StandardBase64Fixture =
        "otpauth-migration://offline?data=CjsKFBHMQnKu/odWlB/zUy+dfiRIaHj0EhhFeGFtcGxlOmFsaWNlQGdvb2dsZS5jb20aB0V4YW1wbGUwAg==";

    [Fact]
    public void Decode_KnownGoogleAuthenticatorFixture()
    {
        Assert.True(MigrationCodec.TryDecode(KnownFixture, out var result, out var error), error);
        var entry = Assert.Single(result!.Entries);

        Assert.Equal("JBSWY3DPEHPK3PXP", entry.Secret);
        Assert.Equal("Example", entry.Name);
        Assert.Equal("alice@google.com", entry.Account);
        Assert.Equal(OtpKind.Totp, entry.Kind);
        Assert.Equal(OtpAlgorithm.Sha1, entry.Algorithm);
        Assert.Equal(6, entry.Digits);
        Assert.Equal(30, entry.Period);
    }

    [Fact]
    public void Decode_KnownFixtureWithStandardBase64Characters()
    {
        Assert.True(MigrationCodec.TryDecode(StandardBase64Fixture, out var result, out var error), error);
        var entry = Assert.Single(result!.Entries);
        Assert.Equal("Example", entry.Name);
        Assert.Equal("alice@google.com", entry.Account);
        Assert.Equal(20, Base32.Decode(entry.Secret).Length);
    }

    [Fact]
    public void EncodeBatches_AndDecode_RoundTripsAllProperties()
    {
        var accounts = new List<AuthEntry>
        {
            new() { Name = "GitHub", Account = "octocat", Secret = "JBSWY3DPEHPK3PXP", Kind = OtpKind.Totp, Algorithm = OtpAlgorithm.Sha1, Digits = 6, Period = 30 },
            new() { Name = "Studio: Games", Account = "player@example.com", Secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", Kind = OtpKind.Totp, Algorithm = OtpAlgorithm.Sha256, Digits = 8, Period = 30 },
            new() { Name = "", Account = "only-account", Secret = "MFRGGZDFMZTWQ2LK", Kind = OtpKind.Hotp, Algorithm = OtpAlgorithm.Sha512, Digits = 8, Counter = 9876543210 },
            new() { Name = "No Counter", Account = "zero@example.com", Secret = "MFRGGZDFMZTWQ2LK", Kind = OtpKind.Hotp, Algorithm = OtpAlgorithm.Sha1, Digits = 6, Counter = 0 },
            new() { Name = "Unicode 秘密", Account = "用户@example.com", Secret = "JBSWY3DPEHPK3PXP", Kind = OtpKind.Totp, Algorithm = OtpAlgorithm.Sha1, Digits = 6, Period = 30 },
        };

        var uris = MigrationCodec.EncodeBatches(accounts);
        Assert.Single(uris);
        Assert.True(MigrationCodec.TryDecode(uris[0], out var result, out var error), error);
        Assert.Empty(result!.Warnings);
        Assert.Equal(accounts.Count, result.Entries.Count);

        for (var i = 0; i < accounts.Count; i++)
        {
            var expected = accounts[i];
            var actual = result.Entries[i];
            Assert.Equal(expected.Name, actual.Name);
            Assert.Equal(expected.Account, actual.Account);
            Assert.Equal(expected.Secret, actual.Secret);
            Assert.Equal(expected.Kind, actual.Kind);
            Assert.Equal(expected.Algorithm, actual.Algorithm);
            Assert.Equal(expected.Digits, actual.Digits);
            Assert.Equal(expected.Kind == OtpKind.Hotp ? expected.Counter : 0, actual.Counter);
            Assert.Equal(30, actual.Period);
        }
    }

    [Fact]
    public void EncodeBatches_SplitsIntoLimitedBatchesWithMetadata()
    {
        var accounts = Enumerable.Range(0, 23).Select(i => new AuthEntry
        {
            Name = $"Service {i}",
            Account = $"user{i}@example.com",
            Secret = "JBSWY3DPEHPK3PXP",
            Kind = OtpKind.Totp,
        }).ToList();

        var uris = MigrationCodec.EncodeBatches(accounts, maxPerBatch: 10);

        Assert.Equal(3, uris.Count);
        var decoded = new List<AuthEntry>();
        for (var i = 0; i < uris.Count; i++)
        {
            Assert.True(MigrationCodec.TryDecode(uris[i], out var result, out var error), error);
            Assert.Equal(3, result!.BatchSize);
            Assert.Equal(i, result.BatchIndex);
            Assert.True(result.BatchId > 0);
            decoded.AddRange(result.Entries);
        }

        Assert.Equal(23, decoded.Count);
        Assert.Equal(accounts.Select(a => a.Account), decoded.Select(a => a.Account));
    }

    [Fact]
    public void EncodedMigrationQr_DecodesBackToSamePayload()
    {
        var accounts = new[]
        {
            new AuthEntry { Name = "GitHub", Account = "octocat", Secret = "JBSWY3DPEHPK3PXP", Kind = OtpKind.Totp, Algorithm = OtpAlgorithm.Sha1, Digits = 6 },
            new AuthEntry { Name = "Steam", Account = "gamer", Secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", Kind = OtpKind.Hotp, Algorithm = OtpAlgorithm.Sha256, Digits = 8, Counter = 7 },
        };

        var uri = MigrationCodec.EncodeBatches(accounts)[0];
        var png = QrCodec.GeneratePng(uri, 10);
        var decodedPayload = QrCodec.Decode(png);

        Assert.Equal(uri, decodedPayload);
        Assert.True(MigrationCodec.TryDecode(decodedPayload, out var result, out var error), error);
        Assert.Equal(2, result!.Entries.Count);
    }

    [Theory]
    [InlineData("not a uri")]
    [InlineData("https://example.com/?data=abc")]
    [InlineData("otpauth-migration://offline")]
    [InlineData("otpauth-migration://offline?data=")]
    [InlineData("otpauth-migration://offline?data=!!!notbase64!!!")]
    [InlineData("otpauth-migration://offline?data=Cg==")]
    public void TryDecode_RejectsMalformedPayloads(string uri)
    {
        Assert.False(MigrationCodec.TryDecode(uri, out var result, out var error));
        Assert.Null(result);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Decode_ReportsUnsupportedMd5EntriesAsWarnings()
    {
        // Manually built payload with algorithm = MD5 (4) and then a valid SHA1 entry.
        var md5 = BuildSingleTotp("Legacy", "legacy@example.com", "JBSWY3DPEHPK3PXP", algorithmValue: 4, digitsValue: 1, typeValue: 2);
        var valid = BuildSingleTotp("Good", "good@example.com", "JBSWY3DPEHPK3PXP", algorithmValue: 1, digitsValue: 1, typeValue: 2);
        var payload = CombinePayloads(md5, valid);
        var uri = "otpauth-migration://offline?data=" + Uri.EscapeDataString(Convert.ToBase64String(payload));

        Assert.True(MigrationCodec.TryDecode(uri, out var result, out var error), error);
        var entry = Assert.Single(result!.Entries);
        Assert.Equal("Good", entry.Name);
        Assert.Single(result.Warnings);
        Assert.Contains("MD5", result.Warnings[0]);
    }

    private static byte[] BuildSingleTotp(string name, string account, string base32Secret, OtpAlgorithm algorithm, int digits, long counter) =>
        BuildSingleTotp(name, account, base32Secret, AlgorithmValue(algorithm), digits == 8 ? 2 : 1, typeValue: 2, counter);

    private static byte[] BuildSingleTotp(string name, string account, string base32Secret, int algorithmValue, int digitsValue, int typeValue, long counter = 0)
    {
        var inner = new MemoryStream();
        WriteBytes(inner, 1, Base32.Decode(base32Secret));
        WriteString(inner, 2, string.IsNullOrEmpty(name) ? account : $"{name}:{account}");
        if (!string.IsNullOrEmpty(name))
        {
            WriteString(inner, 3, name);
        }

        WriteVarintField(inner, 4, algorithmValue);
        WriteVarintField(inner, 5, digitsValue);
        WriteVarintField(inner, 6, typeValue);
        if (counter != 0)
        {
            WriteVarintField(inner, 7, (ulong)counter);
        }

        var payload = new MemoryStream();
        WriteBytes(payload, 1, inner.ToArray());
        WriteVarintField(payload, 2, 1);
        WriteVarintField(payload, 3, 1);
        WriteVarintField(payload, 4, 0);
        WriteVarintField(payload, 5, 42);
        return payload.ToArray();
    }

    private static byte[] CombinePayloads(params byte[][] otpMessages)
    {
        var payload = new MemoryStream();
        foreach (var otp in otpMessages)
        {
            // Strip the single-entry wrapper fields (everything after field 1) and keep the OtpParameters message.
            var inner = ExtractFirstMessage(otp);
            WriteBytes(payload, 1, inner);
        }

        WriteVarintField(payload, 2, 1);
        WriteVarintField(payload, 3, 1);
        WriteVarintField(payload, 4, 0);
        WriteVarintField(payload, 5, 42);
        return payload.ToArray();
    }

    private static byte[] ExtractFirstMessage(byte[] payload)
    {
        // First field is tag 0x0A followed by a varint length then the message bytes.
        var pos = 1;
        var length = 0;
        var shift = 0;
        while (true)
        {
            var b = payload[pos++];
            length |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                break;
            }

            shift += 7;
        }

        return payload.Skip(pos).Take(length).ToArray();
    }

    private static int AlgorithmValue(OtpAlgorithm algorithm) => algorithm switch
    {
        OtpAlgorithm.Sha1 => 1,
        OtpAlgorithm.Sha256 => 2,
        OtpAlgorithm.Sha512 => 3,
        _ => 1,
    };

    private static void WriteString(Stream stream, int field, string value) => WriteBytes(stream, field, System.Text.Encoding.UTF8.GetBytes(value));

    private static void WriteBytes(Stream stream, int field, byte[] bytes)
    {
        WriteVarint(stream, ((ulong)field << 3) | 2);
        WriteVarint(stream, (ulong)bytes.Length);
        stream.Write(bytes);
    }

    private static void WriteVarintField(Stream stream, int field, int value)
    {
        WriteVarint(stream, ((ulong)field << 3) | 0);
        WriteVarint(stream, (ulong)value);
    }

    private static void WriteVarintField(Stream stream, int field, ulong value)
    {
        WriteVarint(stream, ((ulong)field << 3) | 0);
        WriteVarint(stream, value);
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
}
