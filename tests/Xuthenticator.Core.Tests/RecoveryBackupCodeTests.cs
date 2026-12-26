using System.Text;
using System.Text.Json;
using Xuthenticator.Core.Icons;
using Xuthenticator.Core.ImportExport;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Security;
using Xuthenticator.Core.Services;

namespace Xuthenticator.Core.Tests;

public class RecoveryContentServiceTests
{
    [Fact]
    public void TryDecodeText_DetectsBomEncodings()
    {
        var text = "Recovery codes: ABCD-EFGH";
        var utf8Bom = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray();
        var utf16Le = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray();
        var utf16Be = Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes(text)).ToArray();
        var utf32Le = Encoding.UTF32.GetPreamble().Concat(Encoding.UTF32.GetBytes(text)).ToArray();

        Assert.Equal(text, RecoveryContentService.TryDecodeText(utf8Bom));
        Assert.Equal(text, RecoveryContentService.TryDecodeText(utf16Le));
        Assert.Equal(text, RecoveryContentService.TryDecodeText(utf16Be));
        Assert.Equal(text, RecoveryContentService.TryDecodeText(utf32Le));
    }

    [Fact]
    public void TryDecodeText_FallsBackToLatin1AndRejectsBinary()
    {
        var latin1 = Encoding.Latin1.GetBytes("caf\u00e9 r\u00e9cup\u00e9ration");
        Assert.Equal("caf\u00e9 r\u00e9cup\u00e9ration", RecoveryContentService.TryDecodeText(latin1));

        Assert.Null(RecoveryContentService.TryDecodeText([0x00, 0x01, 0x02, 0x03]));
        Assert.Null(RecoveryContentService.TryDecodeText([0x50, 0x4B, 0x03, 0x04, 0x00, 0x00]));
        Assert.Equal(string.Empty, RecoveryContentService.TryDecodeText([]));
        Assert.Equal("plain", RecoveryContentService.TryDecodeText(Encoding.UTF8.GetBytes("plain")));
    }

    [Fact]
    public void ExtractText_Pdf_ExtractsText()
    {
        var pdf = BuildSimplePdf(["ABCD-EFGH", "IJKL-MNOP"]);
        var (text, warning) = RecoveryContentService.ExtractText(pdf, "codes.pdf");

        Assert.Null(warning);
        Assert.Contains("ABCD-EFGH", text);
        Assert.Contains("IJKL-MNOP", text);
        Assert.Equal(["ABCD-EFGH", "IJKL-MNOP"], BackupCodeService.ParseExtractedText(text));
    }

    [Fact]
    public void ExtractText_BrokenPdf_ReturnsWarningAndNoText()
    {
        var (text, warning) = RecoveryContentService.ExtractText(Encoding.ASCII.GetBytes("not a pdf"), "broken.pdf");

        Assert.Equal(string.Empty, text);
        Assert.NotNull(warning);
        Assert.Contains("PDF", warning);
    }

    [Fact]
    public void ExtractText_PlainTextFile_DecodesText()
    {
        var bytes = Encoding.UTF8.GetBytes("Backup codes:\r\nABCD-EFGH\r\n");
        var (text, warning) = RecoveryContentService.ExtractText(bytes, "codes.txt");

        Assert.Null(warning);
        Assert.Equal("Backup codes:\nABCD-EFGH", text);
    }

    [Fact]
    public void ReadFile_KeepsOriginalBytesAndName_AndRejectsMissingEmptyOversized()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "my recovery.pdf");
        var bytes = BuildSimplePdf(["ABCD-EFGH"]);
        File.WriteAllBytes(path, bytes);

        var result = RecoveryContentService.ReadFile(path);
        Assert.True(result.Success);
        Assert.Equal("my recovery.pdf", result.FileName);
        Assert.Equal(bytes, result.FileData);
        Assert.Contains("ABCD-EFGH", result.TextContent);

        var missing = RecoveryContentService.ReadFile(Path.Combine(temp.Path, "nope.pdf"));
        Assert.False(missing.Success);
        Assert.Contains("not be found", missing.Error);

        var emptyPath = Path.Combine(temp.Path, "empty.txt");
        File.WriteAllBytes(emptyPath, []);
        var empty = RecoveryContentService.ReadFile(emptyPath);
        Assert.False(empty.Success);
        Assert.Contains("empty", empty.Error);

        var bigPath = Path.Combine(temp.Path, "big.bin");
        File.WriteAllBytes(bigPath, new byte[RecoveryContentService.MaxFileBytes + 1]);
        var big = RecoveryContentService.ReadFile(bigPath);
        Assert.False(big.Success);
        Assert.Contains("16 MB", big.Error);
    }

    [Fact]
    public void SanitizeFileName_StripsPathsAndInvalidChars_AndKeepsExtension()
    {
        Assert.Equal("report.pdf", RecoveryContentService.SanitizeFileName(@"C:\Users\me\Desktop\report.pdf"));
        Assert.Equal("evil_name.txt", RecoveryContentService.SanitizeFileName("dir/sub/evil:name.txt"));

        var longName = new string('a', 400) + ".pdf";
        var sanitized = RecoveryContentService.SanitizeFileName(longName);
        Assert.True(sanitized.Length <= RecoveryContentService.MaxFileNameLength);
        Assert.EndsWith(".pdf", sanitized);

        Assert.Equal(string.Empty, RecoveryContentService.SanitizeFileName("   "));
    }

    [Fact]
    public void ValidateAndNormalize_RecoveryEntry()
    {
        var manual = new RecoveryEntry { Account = "  me@example.com  ", TextContent = "  hello \r\nworld  " };
        RecoveryContentService.Normalize(manual);
        Assert.Equal("me@example.com", manual.Account);
        Assert.Equal("hello \nworld", manual.TextContent);
        Assert.False(manual.HasFile);
        Assert.True(manual.HasText);
        Assert.True(RecoveryContentService.TryValidate(manual, out _));
        Assert.Equal("me@example.com.txt", RecoveryContentService.GetDownloadFileName(manual));

        var missingAccount = new RecoveryEntry { TextContent = "text" };
        Assert.False(RecoveryContentService.TryValidate(missingAccount, out var accountError));
        Assert.Contains("Account", accountError);

        var noContent = new RecoveryEntry { Account = "me@example.com" };
        Assert.False(RecoveryContentService.TryValidate(noContent, out _));

        var named = new RecoveryEntry { Account = "me@example.com", Name = "My Recovery?", TextContent = "x" };
        Assert.Equal("My Recovery_.txt", RecoveryContentService.GetDownloadFileName(named));

        var fileEntry = new RecoveryEntry
        {
            Account = "me@example.com",
            FileName = "recovery-codes.pdf",
            FileData = [1, 2, 3],
            TextContent = "text",
        };
        RecoveryContentService.Normalize(fileEntry);
        Assert.True(fileEntry.HasFile);
        Assert.Equal("recovery-codes.pdf", RecoveryContentService.GetDownloadFileName(fileEntry));
        Assert.True(RecoveryContentService.TryValidate(fileEntry, out _));

        var tooLongName = new RecoveryEntry { Account = "a", Name = new string('x', 129), TextContent = "t" };
        Assert.False(RecoveryContentService.TryValidate(tooLongName, out var nameError));
        Assert.Contains("Name", nameError);
    }

    [Fact]
    public void FinishExtractedText_NormalizesAndClamps()
    {
        Assert.Equal("a\nb", RecoveryContentService.FinishExtractedText("  a\r\nb \r"));
        var huge = new string('x', RecoveryContentService.MaxTextLength + 50);
        Assert.Equal(RecoveryContentService.MaxTextLength, RecoveryContentService.FinishExtractedText(huge).Length);
    }

    private static byte[] BuildSimplePdf(IReadOnlyList<string> lines)
    {
        var content = new StringBuilder();
        var y = 720;
        foreach (var line in lines)
        {
            content.Append("BT /F1 12 Tf 72 ").Append(y).Append(" Td (")
                .Append(line.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal))
                .Append(") Tj ET\n");
            y -= 20;
        }

        var contentText = content.ToString();
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {Encoding.ASCII.GetByteCount(contentText)} >>\nstream\n{contentText}endstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };

        var builder = new StringBuilder();
        builder.Append("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(builder.Length);
            builder.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }

        var xrefOffset = builder.Length;
        builder.Append("xref\n0 ").Append(objects.Count + 1).Append('\n');
        builder.Append("0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            builder.Append(offset.ToString("D10")).Append(" 00000 n \n");
        }

        builder.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n")
            .Append(xrefOffset).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(builder.ToString());
    }
}

public class BackupCodeServiceTests
{
    [Fact]
    public void ParseManual_OneCodePerLine_PreservesSpacesAndDedupes()
    {
        var codes = BackupCodeService.ParseManual("  ABCD-EFGH \r\n\r\n1234 5678\r\nABCD-EFGH\r\n  IJKL-MNOP  \n");

        Assert.Equal(["ABCD-EFGH", "1234 5678", "IJKL-MNOP"], codes);
        Assert.Null(BackupCodeService.ValidateManualInput(" ABCD-EFGH \n\n IJKL-MNOP "));
    }

    [Fact]
    public void ValidateManualInput_ReportsErrors()
    {
        Assert.Contains("at least one", BackupCodeService.ValidateManualInput("  \n \n"));
        Assert.Contains("128", BackupCodeService.ValidateManualInput(new string('A', 129)));

        var many = string.Join('\n', Enumerable.Range(0, BackupCodeService.MaxCodes + 1).Select(i => $"CODE-{i:D4}"));
        Assert.Contains("500", BackupCodeService.ValidateManualInput(many));
        Assert.Equal(BackupCodeService.MaxCodes, BackupCodeService.ParseManual(many).Count);
    }

    [Fact]
    public void ParseExtractedText_StripsBulletsNumberingAndSeparators()
    {
        var text = """
            Your backup codes
            1. ABCD-EFGH
            2) IJKL-MNOP
            (3) 1234 5678
            • qrst-uvwx
            - QRST-2345
            Code 4: MNOP-6789
            codes: WXYZ-2345, UVWX-9876; STUV-5432 | RSTU-1098
            - "BCDE-FGHI", [CDEF-GHIJ].
            Use these codes if you lose access to your account.
            Keep them somewhere safe.
            """;

        var codes = BackupCodeService.ParseExtractedText(text);

        Assert.Contains("ABCD-EFGH", codes);
        Assert.Contains("IJKL-MNOP", codes);
        Assert.Contains("1234 5678", codes);
        Assert.DoesNotContain("qrst-uvwx", codes);
        Assert.Contains("QRST-2345", codes);
        Assert.Contains("MNOP-6789", codes);
        Assert.Contains("WXYZ-2345", codes);
        Assert.Contains("UVWX-9876", codes);
        Assert.Contains("STUV-5432", codes);
        Assert.Contains("RSTU-1098", codes);
        Assert.Contains("BCDE-FGHI", codes);
        Assert.Contains("CDEF-GHIJ", codes);
        Assert.DoesNotContain(codes, code => code.Contains("codes", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(codes, code => code.Contains("account", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(codes, code => code.Contains("safe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ParseExtractedText_EmptyInput_ReturnsEmpty()
    {
        Assert.Empty(BackupCodeService.ParseExtractedText(null));
        Assert.Empty(BackupCodeService.ParseExtractedText("   "));
    }

    [Fact]
    public void ValidateAndNormalize_BackupCodeEntry()
    {
        var entry = new BackupCodeEntry
        {
            Account = "  me@example.com ",
            Name = " GitHub ",
            Codes = [" ABCD-EFGH ", "ABCD-EFGH", "", "IJKL-MNOP"],
            SourceFileName = @"C:\temp\codes.pdf",
        };
        BackupCodeService.Normalize(entry);

        Assert.Equal("me@example.com", entry.Account);
        Assert.Equal("GitHub", entry.Name);
        Assert.Equal(["ABCD-EFGH", "IJKL-MNOP"], entry.Codes);
        Assert.Equal("codes.pdf", entry.SourceFileName);
        Assert.True(BackupCodeService.TryValidate(entry, out _));

        Assert.False(BackupCodeService.TryValidate(new BackupCodeEntry { Codes = ["ABCD-EFGH"] }, out var accountError));
        Assert.Contains("Account", accountError);

        Assert.False(BackupCodeService.TryValidate(new BackupCodeEntry { Account = "a" }, out var emptyError));
        Assert.Contains("at least one", emptyError);

        Assert.False(BackupCodeService.TryValidate(new BackupCodeEntry { Account = "a", Codes = [new string('A', 129)] }, out var longError));
        Assert.Contains("128", longError);
    }
}

public class RecoveryBackupExportImportTests
{
    private static readonly DateTimeOffset FixedTime = new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RecoveryExport_Json_RoundTripsThroughImport()
    {
        using var temp = new TempDirectory();
        var fileBytes = new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34, 0x0A, 0xFF, 0x00, 0x7F };
        var entries = new List<RecoveryEntry>
        {
            new()
            {
                Name = "GitHub recovery",
                Account = "octocat@example.com",
                Icon = IconValue.Default,
                FileName = "recovery-codes.pdf",
                FileData = fileBytes,
                TextContent = "ABCD-EFGH\nIJKL-MNOP",
            },
            new()
            {
                Name = "Bank",
                Account = "bank@example.com",
                TextContent = "manual recovery text",
            },
        };

        var files = ExportService.ExportRecovery(temp.Path, entries, RecoveryExportFormats.Json, FixedTime);
        var path = Assert.Single(files);
        Assert.Equal("Xuthenticator-Recovery.json", Path.GetFileName(path));
        var json = File.ReadAllText(path);

        using (var doc = JsonDocument.Parse(json))
        {
            Assert.Equal(ExportFormats.RecoveryJson, doc.RootElement.GetProperty("format").GetString());
            var recovery = doc.RootElement.GetProperty("recovery");
            Assert.Equal(2, recovery.GetArrayLength());
            Assert.False(recovery[1].TryGetProperty("fileDataBase64", out _));
        }

        var result = ImportService.ParseJson(json);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Accounts);
        Assert.Empty(result.Passwords);
        Assert.Empty(result.BackupCodes);
        Assert.Equal(2, result.Recovery.Count);
        Assert.Equal("GitHub recovery", result.Recovery[0].Name);
        Assert.Equal("octocat@example.com", result.Recovery[0].Account);
        Assert.Equal("recovery-codes.pdf", result.Recovery[0].FileName);
        Assert.Equal(fileBytes, result.Recovery[0].FileData);
        Assert.Equal("ABCD-EFGH\nIJKL-MNOP", result.Recovery[0].TextContent);
        Assert.False(result.Recovery[1].HasFile);
        Assert.Equal("manual recovery text", result.Recovery[1].TextContent);
        Assert.Equal("Bank", result.Recovery[1].Name);

        var viaText = ImportService.ParseText(json);
        Assert.Empty(viaText.Errors);
        Assert.Equal(2, viaText.Recovery.Count);

        var viaPayload = ImportService.ParsePayload(json);
        Assert.Empty(viaPayload.Errors);
        Assert.Equal(2, viaPayload.Recovery.Count);
    }

    [Fact]
    public void BackupCodesExport_Json_RoundTripsThroughImport()
    {
        using var temp = new TempDirectory();
        var entries = new List<BackupCodeEntry>
        {
            new()
            {
                Name = "GitHub",
                Account = "octocat@example.com",
                Codes = ["ABCD-EFGH", "IJKL-MNOP"],
                SourceFileName = "github-codes.pdf",
            },
            new()
            {
                Account = "gitlab@example.com",
                Codes = ["1234 5678"],
            },
        };

        var files = ExportService.ExportBackupCodes(temp.Path, entries, BackupCodeExportFormats.Json, FixedTime);
        var path = Assert.Single(files);
        Assert.Equal("Xuthenticator-BackupCodes.json", Path.GetFileName(path));
        var json = File.ReadAllText(path);

        var result = ImportService.ParseJson(json);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Accounts);
        Assert.Empty(result.Passwords);
        Assert.Empty(result.Recovery);
        Assert.Equal(2, result.BackupCodes.Count);
        Assert.Equal("GitHub", result.BackupCodes[0].Name);
        Assert.Equal(["ABCD-EFGH", "IJKL-MNOP"], result.BackupCodes[0].Codes);
        Assert.Equal("github-codes.pdf", result.BackupCodes[0].SourceFileName);
        Assert.Equal(["1234 5678"], result.BackupCodes[1].Codes);

        var viaText = ImportService.ParseText(json);
        Assert.Equal(2, viaText.BackupCodes.Count);
    }

    [Fact]
    public void Import_InvalidRecoveryItem_ReportsErrorAndKeepsValidItems()
    {
        var json = """
            {
              "format": "xuthenticator-recovery",
              "version": 1,
              "recovery": [
                { "account": "a@example.com", "fileDataBase64": "not base64!!" },
                { "account": "b@example.com", "textContent": "valid" },
                { "account": "", "textContent": "no account" }
              ]
            }
            """;

        var result = ImportService.ParseJson(json);

        Assert.Single(result.Recovery);
        Assert.Equal("b@example.com", result.Recovery[0].Account);
        Assert.Contains(result.Errors, error => error.Contains("Recovery 1") && error.Contains("base64"));
        Assert.Contains(result.Errors, error => error.Contains("Recovery 3") && error.Contains("Account"));
    }

    [Fact]
    public void Import_InvalidBackupCodesItems_ReportErrors()
    {
        var json = """
            {
              "format": "xuthenticator-backup-codes",
              "version": 1,
              "backupCodes": [
                { "account": "a@example.com" },
                { "account": "b@example.com", "codes": ["ABCD-EFGH", 5] },
                { "account": "c@example.com", "codes": ["ABCD-EFGH", "ABCD-EFGH"] }
              ]
            }
            """;

        var result = ImportService.ParseJson(json);

        Assert.Single(result.BackupCodes);
        Assert.Equal("c@example.com", result.BackupCodes[0].Account);
        Assert.Equal(["ABCD-EFGH"], result.BackupCodes[0].Codes);
        Assert.Contains(result.Errors, error => error.Contains("Backup codes 1") && error.Contains("codes list"));
        Assert.Contains(result.Errors, error => error.Contains("Backup codes 2") && error.Contains("string"));
    }

    [Fact]
    public void Import_NoContentMessage_MentionsNewKinds()
    {
        var result = ImportService.ParseJson("""{ "format": "xuthenticator-recovery", "recovery": [] }""");
        Assert.Contains("recovery", Assert.Single(result.Errors), StringComparison.OrdinalIgnoreCase);

        var empty = ImportService.ParseJson("{}");
        // "{}" is treated as an auth export without an accounts list.
        Assert.Contains("accounts", Assert.Single(empty.Errors), StringComparison.OrdinalIgnoreCase);

        var noContent = ImportService.ParseJson("""{ "format": "xuthenticator-auth", "accounts": [] }""");
        var message = Assert.Single(noContent.Errors);
        Assert.Contains("recovery", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("backup codes", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Export_RejectsEmptySelectionAndMissingFormat()
    {
        using var temp = new TempDirectory();
        Assert.Throws<ArgumentException>(() =>
            ExportService.ExportRecovery(temp.Path, [], RecoveryExportFormats.Json));
        Assert.Throws<ArgumentException>(() =>
            ExportService.ExportRecovery(temp.Path, [new RecoveryEntry { Account = "a", TextContent = "t" }], RecoveryExportFormats.None));
        Assert.Throws<ArgumentException>(() =>
            ExportService.ExportBackupCodes(temp.Path, [], BackupCodeExportFormats.Json));
        Assert.Throws<ArgumentException>(() =>
            ExportService.ExportBackupCodes(temp.Path, [new BackupCodeEntry { Account = "a", Codes = ["ABCD"] }], BackupCodeExportFormats.None));
    }

    [Fact]
    public void DuplicateDetector_ComparesRecoveryAndBackupCodes()
    {
        var left = new RecoveryEntry
        {
            Account = "User@Example.com",
            FileName = "codes.pdf",
            FileData = [1, 2, 3],
            TextContent = " text ",
        };
        var same = new RecoveryEntry
        {
            Account = "user@example.com",
            FileName = "CODES.PDF",
            FileData = [1, 2, 3],
            TextContent = "text",
        };
        var differentBytes = new RecoveryEntry
        {
            Account = "user@example.com",
            FileName = "codes.pdf",
            FileData = [1, 2, 4],
            TextContent = "text",
        };
        var manualLeft = new RecoveryEntry { Account = "user@example.com", TextContent = "text" };
        var manualSame = new RecoveryEntry { Account = "USER@example.com", TextContent = " text" };

        Assert.True(DuplicateDetector.AreSameRecovery(left, same));
        Assert.False(DuplicateDetector.AreSameRecovery(left, differentBytes));
        Assert.True(DuplicateDetector.AreSameRecovery(manualLeft, manualSame));
        Assert.False(DuplicateDetector.AreSameRecovery(left, manualLeft));
        Assert.True(DuplicateDetector.HasRecovery([left], same));

        var codesLeft = new BackupCodeEntry { Account = "user@example.com", Codes = ["ABCD", "EFGH"] };
        var codesSame = new BackupCodeEntry { Account = "USER@example.com", Codes = ["EFGH", "ABCD", "ABCD"] };
        var codesDifferent = new BackupCodeEntry { Account = "user@example.com", Codes = ["ABCD"] };
        Assert.True(DuplicateDetector.AreSameBackupCodes(codesLeft, codesSame));
        Assert.False(DuplicateDetector.AreSameBackupCodes(codesLeft, codesDifferent));
        Assert.True(DuplicateDetector.HasBackupCodes([codesLeft], codesSame));
    }
}

public class RecoveryBackupVaultTests
{
    private const string MasterPassword = "correct horse battery staple";

    [Fact]
    public void Vault_EncryptDecrypt_RoundTripsRecoveryAndBackupCodes()
    {
        var data = new VaultData
        {
            RecoveryEntries =
            [
                new RecoveryEntry
                {
                    Name = "PDF",
                    Account = "a@example.com",
                    FileName = "recovery.pdf",
                    FileData = [9, 8, 7, 6],
                    TextContent = "codes",
                },
                new RecoveryEntry { Name = "Manual", Account = "b@example.com", TextContent = "manual text" },
            ],
            BackupCodes =
            [
                new BackupCodeEntry
                {
                    Name = "GitHub",
                    Account = "octocat@example.com",
                    Codes = ["ABCD-EFGH", "IJKL-MNOP"],
                    SourceFileName = "github.pdf",
                },
            ],
        };

        var envelope = VaultCrypto.Encrypt(data, MasterPassword, VaultFormats.Vault, KdfConfig.Minimal);
        var decrypted = VaultCrypto.Decrypt(envelope, MasterPassword, VaultFormats.Vault);

        Assert.Equal(2, decrypted.RecoveryEntries.Count);
        Assert.Equal([9, 8, 7, 6], decrypted.RecoveryEntries[0].FileData);
        Assert.Equal("recovery.pdf", decrypted.RecoveryEntries[0].FileName);
        Assert.Null(decrypted.RecoveryEntries[1].FileData);
        Assert.Equal("manual text", decrypted.RecoveryEntries[1].TextContent);
        var backup = Assert.Single(decrypted.BackupCodes);
        Assert.Equal(["ABCD-EFGH", "IJKL-MNOP"], backup.Codes);
        Assert.Equal("github.pdf", backup.SourceFileName);
    }

    [Fact]
    public void Vault_OldDataWithoutNewLists_DeserializesWithEmptyLists()
    {
        var oldJson = """{ "schemaVersion": 1, "authenticators": [], "passwords": [] }""";
        var data = JsonSerializer.Deserialize<VaultData>(oldJson, VaultCrypto.DataJsonOptions)!;
        Assert.NotNull(data.RecoveryEntries);
        Assert.NotNull(data.BackupCodes);
        Assert.Empty(data.RecoveryEntries);
        Assert.Empty(data.BackupCodes);
    }

    [Fact]
    public void Vault_NullListsInPayload_AreCoalescedOnDecrypt()
    {
        var data = new VaultData { RecoveryEntries = null!, BackupCodes = null! };
        var envelope = VaultCrypto.Encrypt(data, MasterPassword, VaultFormats.Vault, KdfConfig.Minimal);
        var decrypted = VaultCrypto.Decrypt(envelope, MasterPassword, VaultFormats.Vault);

        Assert.NotNull(decrypted.RecoveryEntries);
        Assert.NotNull(decrypted.BackupCodes);
        Assert.Empty(decrypted.RecoveryEntries);
        Assert.Empty(decrypted.BackupCodes);
    }

    [Fact]
    public void Clone_DeepCopiesFileBytesAndCodes()
    {
        var recovery = new RecoveryEntry { Account = "a", FileName = "f.bin", FileData = [1, 2, 3] };
        var recoveryClone = recovery.Clone(newId: true);
        Assert.NotEqual(recovery.Id, recoveryClone.Id);
        Assert.NotSame(recovery.FileData, recoveryClone.FileData);
        recoveryClone.FileData![0] = 99;
        Assert.Equal(1, recovery.FileData[0]);

        var backup = new BackupCodeEntry { Account = "a", Codes = ["ABCD", "EFGH"] };
        var backupClone = backup.Clone(newId: true);
        Assert.NotSame(backup.Codes, backupClone.Codes);
        backupClone.Codes.RemoveAt(0);
        Assert.Equal(2, backup.Codes.Count);
    }
}
