using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using Xuthenticator.Core.Icons;
using Xuthenticator.Core.Models;

namespace Xuthenticator.Core.Services;

/// <summary>Result of reading an uploaded recovery file (bytes kept intact plus best-effort text extraction).</summary>
public sealed class RecoveryFileReadResult
{
    public bool Success => Error is null;

    public string? Error { get; init; }

    public string? Warning { get; init; }

    public string FileName { get; init; } = string.Empty;

    public byte[]? FileData { get; init; }

    public string TextContent { get; init; } = string.Empty;
}

/// <summary>
/// Reads and validates recovery files: keeps the original bytes and extracts text for the "Copy" action.
/// PDFs are read with PdfPig; text files are decoded as UTF-8 (with BOM detection) or Latin-1.
/// </summary>
public static class RecoveryContentService
{
    public const long MaxFileBytes = 16L * 1024 * 1024;
    public const int MaxTextLength = 2_000_000;
    public const int MaxNameLength = 128;
    public const int MaxAccountLength = 256;
    public const int MaxFileNameLength = 200;
    public const string MaxFileSizeLabel = "16 MB";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Reads a file from disk for storing in a recovery entry. Never throws for normal I/O or parsing problems.</summary>
    public static RecoveryFileReadResult ReadFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new RecoveryFileReadResult { Error = "Choose a file to store." };
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return new RecoveryFileReadResult { Error = "The file path is not valid." };
        }

        try
        {
            if (!File.Exists(fullPath))
            {
                return new RecoveryFileReadResult { Error = "The file could not be found." };
            }

            var info = new FileInfo(fullPath);
            if (info.Length == 0)
            {
                return new RecoveryFileReadResult { Error = "The file is empty." };
            }

            if (info.Length > MaxFileBytes)
            {
                return new RecoveryFileReadResult { Error = $"The file is larger than {MaxFileSizeLabel} and cannot be stored." };
            }

            var bytes = File.ReadAllBytes(fullPath);
            if (bytes.Length == 0)
            {
                return new RecoveryFileReadResult { Error = "The file is empty." };
            }

            if (bytes.Length > MaxFileBytes)
            {
                return new RecoveryFileReadResult { Error = $"The file is larger than {MaxFileSizeLabel} and cannot be stored." };
            }

            var fileName = SanitizeFileName(Path.GetFileName(fullPath));
            if (fileName.Length == 0)
            {
                fileName = "recovery.bin";
            }

            var (text, warning) = ExtractText(bytes, fileName);
            return new RecoveryFileReadResult
            {
                FileName = fileName,
                FileData = bytes,
                TextContent = text,
                Warning = warning,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException)
        {
            return new RecoveryFileReadResult { Error = "The file could not be read: " + ex.Message };
        }
    }

    /// <summary>Extracts plain text from file bytes. Returns an empty string and a warning when no text can be read.</summary>
    public static (string Text, string? Warning) ExtractText(byte[] bytes, string fileName)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var extension = (Path.GetExtension(fileName) ?? string.Empty).ToLowerInvariant();
        if (extension == ".pdf")
        {
            if (TryExtractPdfText(bytes, out var pdfText))
            {
                return (FinishExtractedText(pdfText), null);
            }

            return (string.Empty, "Text could not be extracted from this PDF. The original file is stored and can still be retrieved.");
        }

        var decoded = TryDecodeText(bytes);
        if (decoded is not null)
        {
            return (FinishExtractedText(decoded), null);
        }

        return (string.Empty, "Text could not be extracted from this file type. The original file is stored and can still be retrieved.");
    }

    /// <summary>Decodes text bytes using BOM detection, then strict UTF-8, then Latin-1. Returns null for binary data.</summary>
    public static string? TryDecodeText(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return string.Empty;
        }

        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
        {
            return Encoding.UTF32.GetString(bytes, 4, bytes.Length - 4);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        for (var i = 0; i < bytes.Length; i++)
        {
            var value = bytes[i];
            if (value == 0 || (value < 0x20 && value != (byte)'\t' && value != (byte)'\n' && value != (byte)'\r' && value != 0x0C))
            {
                return null;
            }
        }

        var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        try
        {
            return StrictUtf8.GetString(bytes, offset, bytes.Length - offset);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes, offset, bytes.Length - offset);
        }
    }

    private static bool TryExtractPdfText(byte[] bytes, out string text)
    {
        try
        {
            using var document = PdfDocument.Open(bytes);
            var builder = new StringBuilder();
            foreach (var page in document.GetPages())
            {
                var pageText = ContentOrderTextExtractor.GetText(page, addDoubleNewline: false);
                if (string.IsNullOrWhiteSpace(pageText))
                {
                    continue;
                }

                if (builder.Length > 0)
                {
                    builder.Append('\n');
                }

                builder.Append(pageText.Trim());
                if (builder.Length > MaxTextLength * 2)
                {
                    break;
                }
            }

            text = builder.ToString();
            return true;
        }
        catch (Exception)
        {
            text = string.Empty;
            return false;
        }
    }

    /// <summary>Normalizes line endings and trims surrounding whitespace, clamping extracted text to the storage limit.</summary>
    public static string FinishExtractedText(string? text)
    {
        var normalized = NormalizeText(text);
        return normalized.Length > MaxTextLength ? normalized[..MaxTextLength] : normalized;
    }

    public static string NormalizeText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
    }

    /// <summary>Removes any directory part, invalid file-name characters and oversized names while keeping the extension.</summary>
    public static string SanitizeFileName(string? fileName, int maxLength = MaxFileNameLength)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return string.Empty;
        }

        var name = fileName.Trim();
        var cut = name.LastIndexOfAny(['\\', '/']);
        if (cut >= 0)
        {
            name = name[(cut + 1)..];
        }

        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            builder.Append(Array.IndexOf(invalid, ch) >= 0 || ch < 0x20 ? '_' : ch);
        }

        name = builder.ToString().Trim().TrimEnd('.', ' ');
        if (name.Length == 0)
        {
            return string.Empty;
        }

        var cap = Math.Max(8, maxLength);
        if (name.Length <= cap)
        {
            return name;
        }

        var extension = Path.GetExtension(name);
        if (extension.Length > 16)
        {
            extension = string.Empty;
        }

        var stemLength = Math.Max(1, cap - extension.Length);
        return name[..stemLength].TrimEnd('.', ' ') + extension;
    }

    public static void Normalize(RecoveryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.Name = (entry.Name ?? string.Empty).Trim();
        entry.Account = (entry.Account ?? string.Empty).Trim();
        entry.Icon = IconValue.Normalize(entry.Icon);
        if (entry.FileData is { Length: 0 })
        {
            entry.FileData = null;
        }

        if (entry.HasFile)
        {
            entry.FileName = SanitizeFileName(entry.FileName);
            if (entry.FileName.Length == 0)
            {
                entry.FileName = "recovery.bin";
            }

            entry.TextContent = NormalizeText(entry.TextContent);
        }
        else
        {
            entry.FileName = string.Empty;
            entry.TextContent = NormalizeText(entry.TextContent);
        }
    }

    public static bool TryValidate(RecoveryEntry entry, out string error)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (string.IsNullOrWhiteSpace(entry.Account))
        {
            error = "Account is required.";
            return false;
        }

        if (entry.Account.Length > MaxAccountLength)
        {
            error = $"Account must be {MaxAccountLength} characters or fewer.";
            return false;
        }

        if ((entry.Name?.Length ?? 0) > MaxNameLength)
        {
            error = $"Name must be {MaxNameLength} characters or fewer.";
            return false;
        }

        if (entry.FileData is { Length: > 0 })
        {
            if (entry.FileData.Length > MaxFileBytes)
            {
                error = $"The file must be {MaxFileSizeLabel} or smaller.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(entry.FileName))
            {
                error = "The file name is missing.";
                return false;
            }
        }
        else if (string.IsNullOrWhiteSpace(entry.TextContent))
        {
            error = "Add a recovery file or enter recovery text.";
            return false;
        }

        if ((entry.TextContent?.Length ?? 0) > MaxTextLength)
        {
            error = $"Recovery text must be {MaxTextLength:N0} characters or fewer.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Returns the file name offered by "Get file": the original uploaded name and extension,
    /// or a sanitized display name with .txt for manual entries.
    /// </summary>
    public static string GetDownloadFileName(RecoveryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.FileData is { Length: > 0 })
        {
            var original = SanitizeFileName(entry.FileName);
            if (original.Length > 0)
            {
                return original;
            }
        }

        var stem = SanitizeFileName(entry.DisplayName, 120);
        if (stem.Length == 0)
        {
            stem = "recovery";
        }

        return stem + ".txt";
    }
}
