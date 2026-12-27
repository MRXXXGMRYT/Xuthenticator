using Xuthenticator.Core.Models;

namespace Xuthenticator.App.ViewModels;

public sealed class PasswordItemViewModel : ObservableObject
{
    public const string Mask = "************************";

    private bool _isRevealed;
    private bool _isCopied;
    private DateTime _copiedUntil;

    public PasswordItemViewModel(PasswordEntry entry)
    {
        Entry = entry;
        Title = entry.DisplayName;
        Subtitle = string.IsNullOrWhiteSpace(entry.Name) ? string.Empty : entry.Account;
    }

    public PasswordEntry Entry { get; }

    public Guid Id => Entry.Id;

    public string Title { get; }

    public string Subtitle { get; }

    public string Icon => Entry.Icon;

    public bool HasSubtitle => Subtitle.Length > 0;

    /// <summary>Passwords are always hidden until the eye button is pressed for this row.</summary>
    public bool IsRevealed
    {
        get => _isRevealed;
        private set
        {
            if (SetProperty(ref _isRevealed, value))
            {
                OnPropertiesChanged(nameof(DisplayPassword), nameof(IsMasked));
            }
        }
    }

    public bool IsMasked => !IsRevealed;

    public string DisplayPassword => IsRevealed ? Entry.Password : Mask;

    public bool IsCopied
    {
        get => _isCopied;
        private set => SetProperty(ref _isCopied, value);
    }

    public void ToggleReveal()
    {
        IsRevealed = !IsRevealed;
    }

    public void Hide()
    {
        IsRevealed = false;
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
