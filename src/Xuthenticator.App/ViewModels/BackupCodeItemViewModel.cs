using System.Collections.ObjectModel;
using Xuthenticator.Core.Models;

namespace Xuthenticator.App.ViewModels;

/// <summary>One remaining backup code row with its own copy feedback.</summary>
public sealed class BackupCodeRowViewModel : ObservableObject
{
    private bool _isCopied;
    private DateTime _copiedUntil;

    public BackupCodeRowViewModel(Guid entryId, string code)
    {
        EntryId = entryId;
        Code = code;
    }

    public Guid EntryId { get; }

    public string Code { get; }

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
}

/// <summary>
/// One backup-codes card: the remaining unused codes, each removable once it has been used.
/// </summary>
public sealed class BackupCodeItemViewModel : ObservableObject
{
    private bool _isCopied;
    private bool _isExpanded;
    private DateTime _copiedUntil;

    public BackupCodeItemViewModel(BackupCodeEntry entry)
    {
        Entry = entry;
        Title = entry.DisplayName;
        Subtitle = string.IsNullOrWhiteSpace(entry.Name) ? string.Empty : entry.Account;
        Rows = [];
        foreach (var code in entry.Codes)
        {
            Rows.Add(new BackupCodeRowViewModel(entry.Id, code));
        }
    }

    public BackupCodeEntry Entry { get; }

    public Guid Id => Entry.Id;

    public string Title { get; }

    public string Subtitle { get; }

    public string Icon => Entry.Icon;

    public bool HasSubtitle => Subtitle.Length > 0;

    public ObservableCollection<BackupCodeRowViewModel> Rows { get; }

    public int Count => Rows.Count;

    public bool HasRows => Rows.Count > 0;

    public bool HasNoRows => Rows.Count == 0;

    /// <summary>Cards start collapsed; the chevron toggle reveals the remaining codes.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                OnPropertiesChanged(nameof(ShowRows), nameof(ExpandIconKind), nameof(ExpandToolTip));
            }
        }
    }

    public bool ShowRows => IsExpanded && HasRows;

    public string ExpandIconKind => IsExpanded ? "chevron-down" : "chevron-up";

    public string ExpandToolTip => IsExpanded ? "Hide codes" : "Show codes";

    public void ToggleExpanded() => IsExpanded = !IsExpanded;

    public string CountLabel => Rows.Count switch
    {
        0 => "No codes remaining",
        1 => "1 code remaining",
        _ => $"{Rows.Count} codes remaining",
    };

    public string SourceLabel => Entry.SourceFileName;

    public bool HasSource => SourceLabel.Length > 0;

    /// <summary>"Copy remaining" feedback for the whole card.</summary>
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
}
