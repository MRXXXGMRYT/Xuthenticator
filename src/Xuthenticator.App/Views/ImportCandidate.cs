using System.ComponentModel;
using Xuthenticator.Core.Models;

namespace Xuthenticator.App.Views;

public enum ImportCandidateKind
{
    Account,
    Password,
}

/// <summary>
/// One parsed item waiting for review in the import dialog. Passwords are never shown in clear text.
/// </summary>
public sealed class ImportCandidate : INotifyPropertyChanged
{
    private bool _isSelected;

    private ImportCandidate()
    {
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ImportCandidateKind Kind { get; private init; }

    public AuthEntry? AccountEntry { get; private init; }

    public PasswordEntry? PasswordEntry { get; private init; }

    public string Title { get; private init; } = string.Empty;

    public string Subtitle { get; private init; } = string.Empty;

    public string Icon { get; private init; } = string.Empty;

    public bool HasSubtitle => Subtitle.Length > 0;

    public string KindLabel { get; private init; } = string.Empty;

    public bool AlreadyInVault { get; private init; }

    public bool IsDuplicateInBatch { get; private init; }

    public bool ShowVaultBadge => AlreadyInVault;

    public bool ShowBatchBadge => IsDuplicateInBatch;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }

    public static ImportCandidate ForAccount(AuthEntry entry, bool alreadyInVault, bool duplicateInBatch)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var title = entry.DisplayName;
        return new ImportCandidate
        {
            Kind = ImportCandidateKind.Account,
            AccountEntry = entry,
            Title = title,
            Subtitle = string.IsNullOrWhiteSpace(entry.Name) ? string.Empty : entry.Account,
            Icon = entry.Icon,
            KindLabel = entry.Kind == OtpKind.Totp ? $"TOTP · {entry.Period}s" : "HOTP",
            AlreadyInVault = alreadyInVault,
            IsDuplicateInBatch = duplicateInBatch,
            IsSelected = !alreadyInVault && !duplicateInBatch,
        };
    }

    public static ImportCandidate ForPassword(PasswordEntry entry, bool alreadyInVault, bool duplicateInBatch)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var title = entry.DisplayName;
        return new ImportCandidate
        {
            Kind = ImportCandidateKind.Password,
            PasswordEntry = entry,
            Title = title,
            Subtitle = string.IsNullOrWhiteSpace(entry.Name) ? string.Empty : entry.Account,
            Icon = entry.Icon,
            KindLabel = "PASSWORD",
            AlreadyInVault = alreadyInVault,
            IsDuplicateInBatch = duplicateInBatch,
            IsSelected = !alreadyInVault && !duplicateInBatch,
        };
    }
}
