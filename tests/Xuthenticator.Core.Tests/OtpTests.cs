using System.Text;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;

namespace Xuthenticator.Core.Tests;

public class Base32Tests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foo", "MZXW6")]
    [InlineData("foob", "MZXW6YQ")]
    [InlineData("fooba", "MZXW6YTB")]
    [InlineData("foobar", "MZXW6YTBOI")]
    public void Encode_MatchesRfc4648Vectors(string ascii, string expectedBase32)
    {
        Assert.Equal(expectedBase32, Base32.Encode(Encoding.ASCII.GetBytes(ascii)));
    }

    [Theory]
    [InlineData("MY======", "f")]
    [InlineData("MZXQ====", "fo")]
    [InlineData("MZXW6===", "foo")]
    [InlineData("MZXW6YQ=", "foob")]
    [InlineData("mzxw6ytb", "fooba")]
    [InlineData("MZXW 6YTB OI", "foobar")]
    [InlineData("mzxw-6ytb-oi", "foobar")]
    public void Decode_AcceptsPaddingCaseWhitespaceAndDashes(string encoded, string expectedAscii)
    {
        Assert.Equal(expectedAscii, Encoding.ASCII.GetString(Base32.Decode(encoded)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ABC1")]
    [InlineData("ABC")]
    [InlineData("A")]
    [InlineData("A=======")]
    public void TryDecode_RejectsInvalidInput(string? input)
    {
        Assert.False(Base32.TryDecode(input, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Normalize_RemovesSeparatorsAndUppercases()
    {
        Assert.Equal("JBSWY3DPEHPK3PXP", Base32.Normalize("jbsw y3dp-ehpk3pxp===="));
    }
}

public class OtpServiceTests
{
    private const string RfcSha1Secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"; // "12345678901234567890"

    [Theory]
    [InlineData(0, "755224")]
    [InlineData(1, "287082")]
    [InlineData(2, "359152")]
    [InlineData(3, "969429")]
    [InlineData(4, "338314")]
    [InlineData(5, "254676")]
    [InlineData(6, "287922")]
    [InlineData(7, "162583")]
    [InlineData(8, "399871")]
    [InlineData(9, "520489")]
    public void Hotp_MatchesRfc4226Vectors(long counter, string expected)
    {
        var entry = new AuthEntry
        {
            Name = "RFC",
            Account = "rfc@example.com",
            Secret = RfcSha1Secret,
            Kind = OtpKind.Hotp,
            Algorithm = OtpAlgorithm.Sha1,
            Digits = 6,
            Counter = counter,
        };

        Assert.Equal(expected, OtpService.GenerateHotp(entry));
    }

    public static TheoryData<string, OtpAlgorithm, long, string> Rfc6238Vectors => new()
    {
        { "94287082", OtpAlgorithm.Sha1, 59, "12345678901234567890" },
        { "46119246", OtpAlgorithm.Sha256, 59, "12345678901234567890123456789012" },
        { "90693936", OtpAlgorithm.Sha512, 59, "1234567890123456789012345678901234567890123456789012345678901234" },
        { "07081804", OtpAlgorithm.Sha1, 1111111109, "12345678901234567890" },
        { "68084774", OtpAlgorithm.Sha256, 1111111109, "12345678901234567890123456789012" },
        { "25091201", OtpAlgorithm.Sha512, 1111111109, "1234567890123456789012345678901234567890123456789012345678901234" },
        { "14050471", OtpAlgorithm.Sha1, 1111111111, "12345678901234567890" },
        { "67062674", OtpAlgorithm.Sha256, 1111111111, "12345678901234567890123456789012" },
        { "99943326", OtpAlgorithm.Sha512, 1111111111, "1234567890123456789012345678901234567890123456789012345678901234" },
        { "89005924", OtpAlgorithm.Sha1, 1234567890, "12345678901234567890" },
        { "91819424", OtpAlgorithm.Sha256, 1234567890, "12345678901234567890123456789012" },
        { "93441116", OtpAlgorithm.Sha512, 1234567890, "1234567890123456789012345678901234567890123456789012345678901234" },
        { "69279037", OtpAlgorithm.Sha1, 2000000000, "12345678901234567890" },
        { "90698825", OtpAlgorithm.Sha256, 2000000000, "12345678901234567890123456789012" },
        { "38618901", OtpAlgorithm.Sha512, 2000000000, "1234567890123456789012345678901234567890123456789012345678901234" },
        { "65353130", OtpAlgorithm.Sha1, 20000000000, "12345678901234567890" },
        { "77737706", OtpAlgorithm.Sha256, 20000000000, "12345678901234567890123456789012" },
        { "47863826", OtpAlgorithm.Sha512, 20000000000, "1234567890123456789012345678901234567890123456789012345678901234" },
    };

    [Theory]
    [MemberData(nameof(Rfc6238Vectors))]
    public void Totp_MatchesRfc6238Vectors(string expected, OtpAlgorithm algorithm, long unixSeconds, string asciiSecret)
    {
        var entry = new AuthEntry
        {
            Name = "RFC",
            Account = "rfc@example.com",
            Secret = Base32.Encode(Encoding.ASCII.GetBytes(asciiSecret)),
            Kind = OtpKind.Totp,
            Algorithm = algorithm,
            Digits = 8,
            Period = 30,
        };

        var time = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        Assert.Equal(expected, OtpService.Generate(entry, time));
    }

    [Theory]
    [InlineData(15, 0, 15)]
    [InlineData(15, 1, 14)]
    [InlineData(15, 14, 1)]
    [InlineData(30, 29, 1)]
    [InlineData(30, 30, 30)]
    [InlineData(60, 59, 1)]
    [InlineData(60, 60, 60)]
    public void RemainingSeconds_CountsDownWithinPeriod(int period, int elapsedSeconds, int expectedRemaining)
    {
        var time = DateTimeOffset.FromUnixTimeMilliseconds(elapsedSeconds * 1000L);
        Assert.Equal(expectedRemaining, OtpService.GetRemainingSeconds(period, time));
    }

    [Fact]
    public void Totp_ChangesAtPeriodBoundary_ForEachPeriod()
    {
        foreach (var period in new[] { 15, 30, 60 })
        {
            var entry = new AuthEntry
            {
                Account = "boundary@example.com",
                Secret = RfcSha1Secret,
                Kind = OtpKind.Totp,
                Period = period,
                Digits = 6,
                Algorithm = OtpAlgorithm.Sha1,
            };

            var before = DateTimeOffset.FromUnixTimeSeconds(period * 100 - 1);
            var atBoundary = DateTimeOffset.FromUnixTimeSeconds(period * 100);
            var withinPeriod = DateTimeOffset.FromUnixTimeSeconds(period * 101 - 1);
            var nextBoundary = DateTimeOffset.FromUnixTimeSeconds(period * 101);

            Assert.NotEqual(OtpService.Generate(entry, before), OtpService.Generate(entry, atBoundary));
            Assert.Equal(OtpService.Generate(entry, atBoundary), OtpService.Generate(entry, withinPeriod));
            Assert.NotEqual(OtpService.Generate(entry, withinPeriod), OtpService.Generate(entry, nextBoundary));
            Assert.Equal(99, OtpService.GetTotpStep(period, before));
            Assert.Equal(100, OtpService.GetTotpStep(period, atBoundary));
            Assert.Equal(100, OtpService.GetTotpStep(period, withinPeriod));
            Assert.Equal(101, OtpService.GetTotpStep(period, nextBoundary));
        }
    }

    [Fact]
    public void Generate_SupportsSixAndEightDigits_ForAllAlgorithmsAndKinds()
    {
        foreach (var algorithm in Enum.GetValues<OtpAlgorithm>())
        {
            foreach (var digits in new[] { 6, 8 })
            {
                var totp = new AuthEntry
                {
                    Account = "user@example.com",
                    Secret = RfcSha1Secret,
                    Kind = OtpKind.Totp,
                    Algorithm = algorithm,
                    Digits = digits,
                };
                var code = OtpService.Generate(totp, DateTimeOffset.FromUnixTimeSeconds(1700000000));
                Assert.Equal(digits, code.Length);
                Assert.True(code.All(char.IsDigit));

                var hotp = totp.Clone();
                hotp.Kind = OtpKind.Hotp;
                hotp.Counter = 42;
                var hotpCode = OtpService.Generate(hotp, DateTimeOffset.UnixEpoch);
                Assert.Equal(digits, hotpCode.Length);
                Assert.True(hotpCode.All(char.IsDigit));
            }
        }
    }

    [Fact]
    public void Hotp_NextCounterProducesDifferentCode()
    {
        var entry = new AuthEntry
        {
            Account = "user@example.com",
            Secret = RfcSha1Secret,
            Kind = OtpKind.Hotp,
            Counter = 0,
        };

        var codes = Enumerable.Range(0, 10).Select(counter =>
        {
            entry.Counter = counter;
            return OtpService.GenerateHotp(entry);
        }).ToList();

        Assert.Equal(10, codes.Distinct().Count());
    }

    [Theory]
    [InlineData("123456", "123 456")]
    [InlineData("12345678", "1234 5678")]
    [InlineData("12", "1 2")]
    [InlineData("", "")]
    public void FormatForDisplay_GroupsDigitsInHalf(string code, string expected)
    {
        Assert.Equal(expected, OtpService.FormatForDisplay(code));
    }

    [Fact]
    public void Validator_EnforcesRequiredFieldsAndSupportedParameters()
    {
        var valid = new AuthEntry
        {
            Account = "user@example.com",
            Secret = RfcSha1Secret,
            Kind = OtpKind.Totp,
            Digits = 6,
            Period = 30,
            Algorithm = OtpAlgorithm.Sha1,
        };
        Assert.True(AuthEntryValidator.TryValidate(valid, out _));

        var missingAccount = valid.Clone();
        missingAccount.Account = " ";
        Assert.False(AuthEntryValidator.TryValidate(missingAccount, out var error));
        Assert.Contains("Account", error);

        var missingSecret = valid.Clone();
        missingSecret.Secret = "";
        Assert.False(AuthEntryValidator.TryValidate(missingSecret, out error));
        Assert.Contains("Key", error);

        var badPeriod = valid.Clone();
        badPeriod.Period = 45;
        Assert.False(AuthEntryValidator.TryValidate(badPeriod, out error));

        var badDigits = valid.Clone();
        badDigits.Digits = 7;
        Assert.False(AuthEntryValidator.TryValidate(badDigits, out error));

        var negativeCounter = valid.Clone();
        negativeCounter.Kind = OtpKind.Hotp;
        negativeCounter.Counter = -1;
        Assert.False(AuthEntryValidator.TryValidate(negativeCounter, out error));

        var optionalName = valid.Clone();
        optionalName.Name = "";
        Assert.True(AuthEntryValidator.TryValidate(optionalName, out _));
    }

    [Fact]
    public void Normalize_TrimsFieldsAndZeroesTotpCounter()
    {
        var entry = new AuthEntry
        {
            Name = "  GitHub  ",
            Account = "  user@example.com ",
            Secret = "jbsw y3dp-ehpk3pxp",
            Kind = OtpKind.Totp,
            Counter = 12,
        };

        AuthEntryValidator.Normalize(entry);

        Assert.Equal("GitHub", entry.Name);
        Assert.Equal("user@example.com", entry.Account);
        Assert.Equal("JBSWY3DPEHPK3PXP", entry.Secret);
        Assert.Equal(0, entry.Counter);
    }
}
