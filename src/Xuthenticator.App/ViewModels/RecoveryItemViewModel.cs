using System.Globalization;
using System.IO;
using Xuthenticator.Core.Models;

namespace Xuthenticator.App.ViewModels;

/// <summary>
/// One recovery entry card. Uploaded files keep their original bytes so "Get file" returns the same file;
/// manual entries expose their text for "Copy".
/// </summary>
public sealed class RecoveryItemViewModel : ObservableObject
{
    private bool _isCopied;
    private DateTime _copiedUntil;

    public RecoveryItemViewModel(RecoveryEntry entry)
    {
        Entry = entry;
        Title = entry.DisplayName;
        Subtitle = string.IsNullOrWhiteSpace(entry.Name) ? string.Empty : entry.Account;
        KindLabel = BuildKindLabel(entry);
        Detail = BuildDetail(entry);
    }

    public RecoveryEntry Entry { get; }

    public Guid Id => Entry.Id;

    public string Title { get; }

    public string Subtitle { get; }

    public string Icon => Entry.Icon;

    public bool HasSubtitle => Subtitle.Length > 0;

    public bool HasText => Entry.HasText;

    /// <summary>Short badge such as "PDF", "TXT" or "TEXT" for manual entries.</summary>
    public string KindLabel { get; }

    /// <summary>Caption with the original file name and size, or the character count for manual entries.</summary>
    public string Detail { get; }

    public bool IsCopied
    {
        get => _isCopied;
        private set => SetProperty(ref _isCopied, value);
    }

    public void MarkCopied()
    {
        _copiedUntil = DateTime.UtcNow.AddSeconds(1.8);
        IsCopied = true;
    }

    public void TickCopied(DateTime utcNow)
    {
        if (IsCopied && utcNow >= _copiedUntil)
        {
            IsCopied = false;
        }
    }

    private static string BuildKindLabel(RecoveryEntry entry)
    {
        if (!entry.HasFile)
        {
            return "TEXT";
        }

        var extension = Path.GetExtension(entry.FileName).TrimStart('.').ToUpperInvariant();
        return extension.Length > 0 && extension.Length <= 8 ? extension : "FILE";
    }

    private static string BuildDetail(RecoveryEntry entry)
    {
        if (entry.HasFile)
        {
            var size = FormatSize(entry.FileData!.Length);
            return string.IsNullOrWhiteSpace(entry.FileName) ? size : $"{entry.FileName} · {size}";
        }

        return $"{entry.TextContent.Length.ToString("N0", CultureInfo.InvariantCulture)} characters";
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):0.##} MB");
    }
}
