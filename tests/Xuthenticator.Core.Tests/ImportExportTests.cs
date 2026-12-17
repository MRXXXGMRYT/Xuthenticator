using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Xuthenticator.Core.ImportExport;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;
using Xuthenticator.Core.Qr;
using Xuthenticator.Core.Security;
using Xuthenticator.Core.Services;

namespace Xuthenticator.Core.Tests;

public class PasswordGeneratorTests
{
    [Fact]
    public void Generate_UsesRequestedLengthAndAllEnabledClasses()
    {
        for (var i = 0; i < 50; i++)
        {
            var password = PasswordGenerator.Generate(new PasswordOptions
            {
                Length = 24,
                IncludeUppercase = true,
                IncludeLowercase = true,
                IncludeDigits = true,
                IncludeSymbols = true,
                ExcludeAmbiguous = true,
            });

            Assert.Equal(24, password.Length);
            Assert.Contains(password, char.IsUpper);
            Assert.Contains(password, char.IsLower);
            Assert.Contains(password, char.IsDigit);
            Assert.Contains(password, ch => !char.IsLetterOrDigit(ch));
            Assert.DoesNotContain(password, ch => "Il1O0o".Contains(ch));
        }
    }

    [Fact]
    public void Generate_RespectsDisabledClasses()
    {
        for (var i = 0; i < 25; i++)
        {
            var digitsOnly = PasswordGenerator.Generate(new PasswordOptions
            {
                Length = 16,
                IncludeUppercase = false,
                IncludeLowercase = false,
                IncludeDigits = true,
                IncludeSymbols = false,
            });
            Assert.Equal(16, digitsOnly.Length);
            Assert.All(digitsOnly, ch => Assert.True(char.IsDigit(ch)));

            var lettersOnly = PasswordGenerator.Generate(new PasswordOptions
            {
                Length = 32,
                IncludeUppercase = true,
                IncludeLowercase = false,
                IncludeDigits = false,
                IncludeSymbols = false,
            });
            Assert.Equal(32, lettersOnly.Length);
            Assert.All(lettersOnly, ch => Assert.True(char.IsUpper(ch)));
        }
    }

    [Fact]
    public void Generate_ProducesDifferentPasswords()
    {
        var generated = Enumerable.Range(0, 100).Select(_ => PasswordGenerator.Generate()).ToHashSet();
        Assert.True(generated.Count > 95);
    }

    [Fact]
    public void Generate_RejectsInvalidOptions()
    {
        Assert.Throws<InvalidOperationException>(() => PasswordGenerator.Generate(new PasswordOptions
        {
            IncludeUppercase = false,
            IncludeLowercase = false,
            IncludeDigits = false,
            IncludeSymbols = false,
        }));

        Assert.Throws<ArgumentOutOfRangeException>(() => PasswordGenerator.Generate(new PasswordOptions { Length = 4 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => PasswordGenerator.Generate(new PasswordOptions { Length = 200 }));
    }
}

public class ImportExportTests
{
    private static AuthEntry Account(string name, string account, OtpKind kind = OtpKind.Totp,
        OtpAlgorithm algorithm = OtpAlgorithm.Sha1, int digits = 6, long counter = 0) => new()
    {
        Name = name,
        Account = account,
        Secret = "JBSWY3DPEHPK3PXP",
        Kind = kind,
        Algorithm = algorithm,
        Digits = digits,
        Period = 30,
        Counter = counter,
    };

    [Fact]
    public void ExportAccounts_WritesAllFormatsAtOnce_AndImportsBack()
    {
        using var temp = new TempDirectory();
        var accounts = Enumerable.Range(0, 12).Select(i => Account($"Service {i}", $"user{i}@example.com",
            kind: i == 0 ? OtpKind.Hotp : OtpKind.Totp,
            algorithm: i % 3 == 0 ? OtpAlgorithm.Sha256 : OtpAlgorithm.Sha1,
            digits: i % 2 == 0 ? 8 : 6,
            counter: i == 0 ? 5 : 0)).ToList();

        var folder = new DirectoryInfo(ExportService.CreateExportFolder(temp.Path, "Accounts")).FullName;
        var files = ExportService.ExportAccounts(folder, accounts,
            AuthExportFormats.GoogleMigration | AuthExportFormats.Json | AuthExportFormats.UriList);

        Assert.Contains(files, f => f.EndsWith("Xuthenticator-GoogleAuth-QR-1of2.png", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith("Xuthenticator-GoogleAuth-QR-2of2.png", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith("Xuthenticator-GoogleAuth-URIs.txt", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith("Xuthenticator-Accounts.json", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith("Xuthenticator-Accounts-URIs.txt", StringComparison.Ordinal));
        Assert.All(files, f => Assert.True(File.Exists(f)));

        // Google migration QR images decode back to all 12 accounts.
        var fromQr = new List<AuthEntry>();
        foreach (var png in Directory.GetFiles(folder, "Xuthenticator-GoogleAuth-QR-*.png").OrderBy(f => f))
        {
            var migrationUri = QrCodec.Decode(File.ReadAllBytes(png));
            fromQr.AddRange(MigrationCodec.Decode(migrationUri).Entries);
        }

        Assert.Equal(accounts.Count, fromQr.Count);
        Assert.Equal(accounts.Select(a => a.Account), fromQr.Select(a => a.Account));

        // JSON round-trip.
        var jsonResult = ImportService.ParseJson(File.ReadAllText(Path.Combine(folder, "Xuthenticator-Accounts.json")));
        Assert.Empty(jsonResult.Errors);
        Assert.Equal(accounts.Count, jsonResult.Accounts.Count);
        Assert.Equal(OtpKind.Hotp, jsonResult.Accounts[0].Kind);
        Assert.Equal(5, jsonResult.Accounts[0].Counter);
        Assert.Equal(OtpAlgorithm.Sha256, jsonResult.Accounts[0].Algorithm);
        Assert.Equal(8, jsonResult.Accounts[0].Digits);

        // otpauth URI list round-trip.
        var uriResult = ImportService.ParseText(File.ReadAllText(Path.Combine(folder, "Xuthenticator-Accounts-URIs.txt")));
        Assert.Empty(uriResult.Errors);
        Assert.Equal(accounts.Count, uriResult.Accounts.Count);
    }

    [Fact]
    public void ExportAccounts_RejectsMissingSelections()
    {
        using var temp = new TempDirectory();
        Assert.Throws<ArgumentException>(() => ExportService.ExportAccounts(temp.Path, [], AuthExportFormats.Json));
        Assert.Throws<ArgumentException>(() => ExportService.ExportAccounts(temp.Path, [Account("A", "a")], AuthExportFormats.None));
    }

    [Fact]
    public void ExportPasswords_WritesCsvAndJson_WithProperEscaping()
    {
        using var temp = new TempDirectory();
        var passwords = new List<PasswordEntry>
        {
            new() { Name = "Steam", Account = "player,one", Password = "p\"a ss" },
            new() { Name = "", Account = "plain@example.com", Password = "line\nbreak" },
        };

        var files = ExportService.ExportPasswords(temp.Path, passwords, PasswordExportFormats.Csv | PasswordExportFormats.Json);
        Assert.Equal(2, files.Count);

        var csv = File.ReadAllText(Path.Combine(temp.Path, "Xuthenticator-Passwords.csv"));
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("name,account,password", lines[0]);
        Assert.Equal("Steam,\"player,one\",\"p\"\"a ss\"", lines[1]);
        Assert.Contains("\"line\nbreak\"", csv);

        var json = File.ReadAllText(Path.Combine(temp.Path, "Xuthenticator-Passwords.json"));
        var parsed = ImportService.ParseJson(json);
        Assert.Empty(parsed.Errors);
        Assert.Equal(2, parsed.Passwords.Count);
        Assert.Equal("player,one", parsed.Passwords[0].Account);
        Assert.Equal("p\"a ss", parsed.Passwords[0].Password);
        Assert.Empty(parsed.Accounts);
    }

    [Fact]
    public void ExportService_CreateExportFolder_AvoidsCollisions()
    {
        using var temp = new TempDirectory();
        var now = new DateTimeOffset(2026, 12, 17, 10, 30, 0, TimeSpan.Zero);
        var first = ExportService.CreateExportFolder(temp.Path, "Accounts", now);
        var second = ExportService.CreateExportFolder(temp.Path, "Accounts", now);
        var third = ExportService.CreateExportFolder(temp.Path, "Accounts", now);

        Assert.NotEqual(first, second);
        Assert.NotEqual(second, third);
        Assert.True(Directory.Exists(first));
        Assert.True(Directory.Exists(second));
        Assert.Contains("Xuthenticator-Accounts-20261217-103000", first);
    }

    [Fact]
    public void ParseText_HandlesMultipleUriKindsAndReportsBadLines()
    {
        var valid = OtpAuthUri.Build(Account("GitHub", "octocat"));
        var migration = MigrationCodec.EncodeBatches([Account("Mail", "me@example.com"), Account("Game", "gamer", OtpKind.Hotp, counter: 3)])[0];
        var text = string.Join("\n", valid, "", migration, "garbage line", "otpauth://totp/Bad?secret=invalid!");

        var result = ImportService.ParseText(text);

        Assert.Equal(3, result.Accounts.Count);
        Assert.Equal(2, result.Errors.Count);
        Assert.Contains("Line 4", result.Errors[0]);
        Assert.Contains("Line 5", result.Errors[1]);
        Assert.Equal(3, result.Accounts.Single(a => a.Name == "Game").Counter);
    }

    [Fact]
    public void ParseJson_HandlesInvalidAndUnrecognizedFiles()
    {
        Assert.NotEmpty(ImportService.ParseJson("{ not valid json").Errors);
        Assert.NotEmpty(ImportService.ParseJson("{\"format\":\"something-else\"}").Errors);
        Assert.NotEmpty(ImportService.ParseJson("[]").Errors);

        var partial = """
        {
          "format": "xuthenticator-auth",
          "version": 1,
          "accounts": [
            { "name": "Good", "account": "good@example.com", "secret": "JBSWY3DPEHPK3PXP", "type": "totp", "digits": 6, "period": 30 },
            { "name": "BadPeriod", "account": "bad@example.com", "secret": "JBSWY3DPEHPK3PXP", "type": "totp", "period": 45 },
            { "name": "MissingKey", "account": "nokey@example.com", "type": "totp" }
          ]
        }
        """;
        var result = ImportService.ParseJson(partial);
        Assert.Single(result.Accounts);
        Assert.Equal("Good", result.Accounts[0].Name);
        Assert.Equal(2, result.Errors.Count);
    }

    [Fact]
    public void ParseQrImage_DecodesOtpAuthQr_AndRejectsUnrelatedImages()
    {
        var uri = OtpAuthUri.Build(Account("GitHub", "octocat"));
        var png = QrCodec.GeneratePng(uri, 8);

        var result = ImportService.ParseQrImage(png, "github.png");
        Assert.Empty(result.Errors);
        var entry = Assert.Single(result.Accounts);
        Assert.Equal("GitHub", entry.Name);
        Assert.Equal("octocat", entry.Account);

        var garbage = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        var bad = ImportService.ParseQrImage(garbage, "bad.png");
        Assert.Empty(bad.Accounts);
        Assert.Contains("bad.png", Assert.Single(bad.Errors));
    }

    [Fact]
    public void ParseQrImage_DecodesGoogleMigrationQr()
    {
        var migration = MigrationCodec.EncodeBatches([Account("GitHub", "octocat"), Account("GitLab", "octocat")])[0];
        var png = QrCodec.GeneratePng(migration, 8);
        var result = ImportService.ParseQrImage(png, "google.png");
        Assert.Empty(result.Errors);
        Assert.Equal(2, result.Accounts.Count);
    }

    [Fact]
    public void DecodeQr_SupportsRotatedAndScaledImages()
    {
        var uri = OtpAuthUri.Build(Account("GitHub", "octocat"));
        var png = QrCodec.GeneratePng(uri, 6);

        using var sourceStream = new MemoryStream(png);
        using var source = new System.Drawing.Bitmap(sourceStream);
        source.RotateFlip(System.Drawing.RotateFlipType.Rotate90FlipNone);

        using var resized = new System.Drawing.Bitmap(source.Width * 2 + 37, source.Height + 53);
        using (var graphics = System.Drawing.Graphics.FromImage(resized))
        {
            graphics.Clear(System.Drawing.Color.White);
            graphics.DrawImage(source, 17, 21, source.Width, source.Height);
        }

        using var output = new MemoryStream();
        resized.Save(output, System.Drawing.Imaging.ImageFormat.Png);

        Assert.True(QrCodec.TryDecode(output.ToArray(), out var decoded, out var error), error);
        Assert.Equal(uri, decoded);
    }

    [Fact]
    public async Task ParseTextOrUrlsAsync_DownloadsImageUrls_AndParsesMixedLines()
    {
        var qrUri = OtpAuthUri.Build(Account("From URL", "url@example.com"));
        var qrPng = QrCodec.GeneratePng(qrUri, 8);
        var migration = MigrationCodec.EncodeBatches([Account("From Migration", "migration@example.com")])[0];
        var directUri = OtpAuthUri.Build(Account("Direct", "direct@example.com"));

        var handler = new StubHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/qr.png")
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(qrPng) };
                response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                return response;
            }

            if (path == "/not-an-image.png")
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("hello")) };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var client = new HttpClient(handler);
        var fetcher = new QrImageFetcher(client);
        var input = string.Join("\n",
            "https://example.test/qr.png",
            directUri,
            migration,
            "https://example.test/missing.png",
            "https://example.test/not-an-image.png");

        var result = await ImportService.ParseTextOrUrlsAsync(input, fetcher);

        Assert.Equal(3, result.Accounts.Count);
        Assert.Contains(result.Accounts, a => a.Name == "From URL");
        Assert.Contains(result.Accounts, a => a.Name == "Direct");
        Assert.Contains(result.Accounts, a => a.Name == "From Migration");
        Assert.Equal(2, result.Errors.Count); // 404 image URL and a non-QR image URL
    }

    [Fact]
    public async Task QrImageFetcher_RejectsNonHttpSchemesAndLargeResponses()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[QrImageFetcher.MaxDownloadBytes + 10]),
        });
        using var client = new HttpClient(handler);
        var fetcher = new QrImageFetcher(client);

        await Assert.ThrowsAsync<InvalidOperationException>(() => fetcher.DownloadAsync("file:///C:/secret.png"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fetcher.DownloadAsync("https://example.test/huge.png"));
    }

    [Fact]
    public void DuplicateDetector_ComparesAccountsAndPasswords()
    {
        var a = Account("GitHub", "octocat@example.com");
        var b = Account("Different Name", "OCTOCAT@example.com");
        var differentKind = b.Clone();
        differentKind.Kind = OtpKind.Hotp;
        differentKind.Counter = 0;

        Assert.True(DuplicateDetector.AreSameAccount(a, b));
        Assert.False(DuplicateDetector.AreSameAccount(a, differentKind));
        Assert.True(DuplicateDetector.HasAccount([a], b));

        var p1 = new PasswordEntry { Name = "Steam", Account = "player@example.com", Password = "Secret!1" };
        var p2 = new PasswordEntry { Name = "Other", Account = "PLAYER@example.com", Password = "Secret!1" };
        var p3 = p2.Clone();
        p3.Password = "Secret!2";
        Assert.True(DuplicateDetector.AreSamePassword(p1, p2));
        Assert.False(DuplicateDetector.AreSamePassword(p1, p3));
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _factory;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> factory)
        {
            _factory = factory;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_factory(request));
    }
}
