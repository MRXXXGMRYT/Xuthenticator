using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;

namespace Xuthenticator.App.ViewModels;

public sealed class SelectableAccountViewModel : ObservableObject
{
    private bool _isSelected = true;

    public SelectableAccountViewModel(AuthEntry entry)
    {
        Entry = entry;
        Title = entry.DisplayName;
        Subtitle = string.IsNullOrWhiteSpace(entry.Name) ? string.Empty : entry.Account;
    }

    public AuthEntry Entry { get; }

    public string Title { get; }

    public string Subtitle { get; }

    public string Icon => Entry.Icon;

    public bool HasSubtitle => Subtitle.Length > 0;

    public bool IsTotp => Entry.Kind == OtpKind.Totp;

    public bool IsHotp => !IsTotp;

    public string KindLabel => IsTotp ? $"TOTP · {Entry.Period}s" : "HOTP";

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

public sealed class SelectablePasswordViewModel : ObservableObject
{
    private bool _isSelected = true;

    public SelectablePasswordViewModel(PasswordEntry entry)
    {
        Entry = entry;
        Title = entry.DisplayName;
        Subtitle = string.IsNullOrWhiteSpace(entry.Name) ? string.Empty : entry.Account;
    }

    public PasswordEntry Entry { get; }

    public string Title { get; }

    public string Subtitle { get; }

    public string Icon => Entry.Icon;

    public bool HasSubtitle => Subtitle.Length > 0;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
