using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;

namespace Xuthenticator.Core.Tests;

public class OtpUriTests
{
    private const string Secret = "JBSWY3DPEHPK3PXP";

    [Fact]
    public void Parse_StandardTotpUri()
    {
        var entry = OtpAuthUri.Parse("otpauth://totp/GitHub:octocat?secret=JBSWY3DPEHPK3PXP&issuer=GitHub");

        Assert.Equal("GitHub", entry.Name);
        Assert.Equal("octocat", entry.Account);
        Assert.Equal(Secret, entry.Secret);
        Assert.Equal(OtpKind.Totp, entry.Kind);
        Assert.Equal(OtpAlgorithm.Sha1, entry.Algorithm);
        Assert.Equal(6, entry.Digits);
        Assert.Equal(30, entry.Period);
        Assert.Equal(0, entry.Counter);
    }

    [Fact]
    public void Parse_ExplicitAdvancedParameters_ForHotp()
    {
        var entry = OtpAuthUri.Parse(
            "otpauth://hotp/Example%20Corp:alice%40example.com?secret=jbsw%20y3dp%20ehpk3pxp&issuer=Example%20Corp&algorithm=SHA512&digits=8&counter=42");

        Assert.Equal("Example Corp", entry.Name);
        Assert.Equal("alice@example.com", entry.Account);
        Assert.Equal(Secret, entry.Secret);
        Assert.Equal(OtpKind.Hotp, entry.Kind);
        Assert.Equal(OtpAlgorithm.Sha512, entry.Algorithm);
        Assert.Equal(8, entry.Digits);
        Assert.Equal(42, entry.Counter);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(60)]
    public void Parse_AcceptsSupportedPeriods(int period)
    {
        var entry = OtpAuthUri.Parse($"otpauth://totp/Test:user?secret={Secret}&period={period}");
        Assert.Equal(period, entry.Period);
    }

    [Fact]
    public void Parse_IssuerParameterOverridesLabelIssuer_WhenBothPresent()
    {
        var entry = OtpAuthUri.Parse($"otpauth://totp/OldName:user%40example.com?secret={Secret}&issuer=NewName");
        Assert.Equal("NewName", entry.Name);
        Assert.Equal("user@example.com", entry.Account);
    }

    [Fact]
    public void Parse_WithoutColon_UsesWholeLabelAsAccount()
    {
        var entry = OtpAuthUri.Parse($"otpauth://totp/octocat?secret={Secret}");
        Assert.Equal(string.Empty, entry.Name);
        Assert.Equal("octocat", entry.Account);
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("https://example.com", "not an otpauth")]
    [InlineData("otpauth://totp/GitHub:octocat", "no secret")]
    [InlineData("otpauth://totp/GitHub:octocat?secret=NOT-BASE32-1", "invalid secret")]
    [InlineData("otpauth://totp/GitHub:octocat?secret=JBSWY3DPEHPK3PXP&digits=7", "invalid digits")]
    [InlineData("otpauth://totp/GitHub:octocat?secret=JBSWY3DPEHPK3PXP&period=45", "invalid period")]
    [InlineData("otpauth://totp/GitHub:octocat?secret=JBSWY3DPEHPK3PXP&algorithm=MD5", "invalid algorithm")]
    [InlineData("otpauth://hotp/GitHub:octocat?secret=JBSWY3DPEHPK3PXP", "missing counter")]
    [InlineData("otpauth://hotp/GitHub:octocat?secret=JBSWY3DPEHPK3PXP&counter=-1", "negative counter")]
    [InlineData("otpauth://steam/GitHub:octocat?secret=JBSWY3DPEHPK3PXP", "unknown kind")]
    [InlineData("otpauth://totp/GitHub:?secret=JBSWY3DPEHPK3PXP", "missing account")]
    public void TryParse_RejectsInvalidUris(string uri, string reason)
    {
        Assert.False(OtpAuthUri.TryParse(uri, out var entry, out var error), reason);
        Assert.Null(entry);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void BuildAndParse_RoundTrip_PreservesAllFields()
    {
        var originals = new[]
        {
            new AuthEntry { Name = "GitHub", Account = "octocat", Secret = Secret, Kind = OtpKind.Totp, Algorithm = OtpAlgorithm.Sha1, Digits = 6, Period = 30 },
            new AuthEntry { Name = "Example Corp", Account = "alice@example.com", Secret = Secret, Kind = OtpKind.Totp, Algorithm = OtpAlgorithm.Sha256, Digits = 8, Period = 15 },
            new AuthEntry { Name = "", Account = "plain-account", Secret = Secret, Kind = OtpKind.Totp, Algorithm = OtpAlgorithm.Sha512, Digits = 8, Period = 60 },
            new AuthEntry { Name = "Game + Co", Account = "player:one", Secret = Secret, Kind = OtpKind.Hotp, Algorithm = OtpAlgorithm.Sha1, Digits = 6, Counter = 1234567890123 },
            new AuthEntry { Name = "Counter 8", Account = "steam@example.com", Secret = Secret, Kind = OtpKind.Hotp, Algorithm = OtpAlgorithm.Sha256, Digits = 8, Counter = 0 },
        };

        foreach (var original in originals)
        {
            var uri = OtpAuthUri.Build(original);
            Assert.StartsWith("otpauth://", uri);
            var parsed = OtpAuthUri.Parse(uri);

            Assert.Equal(original.Name, parsed.Name);
            Assert.Equal(original.Account, parsed.Account);
            Assert.Equal(original.Secret, parsed.Secret);
            Assert.Equal(original.Kind, parsed.Kind);
            Assert.Equal(original.Algorithm, parsed.Algorithm);
            Assert.Equal(original.Digits, parsed.Digits);
            Assert.Equal(original.Period, parsed.Period);
            Assert.Equal(original.Counter, parsed.Counter);
        }
    }

    [Fact]
    public void Build_OmitsDefaultsForCompactCompatibleUri()
    {
        var entry = new AuthEntry
        {
            Name = "GitHub",
            Account = "octocat",
            Secret = Secret,
            Kind = OtpKind.Totp,
            Algorithm = OtpAlgorithm.Sha1,
            Digits = 6,
            Period = 30,
        };

        var uri = OtpAuthUri.Build(entry);

        Assert.Equal($"otpauth://totp/GitHub:octocat?secret={Secret}&issuer=GitHub", uri);
    }
}
