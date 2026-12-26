using Xuthenticator.Core.Icons;

namespace Xuthenticator.App.ViewModels;

/// <summary>
/// One saved login shown in the password-field prompt. Carries only the non-secret name/account and a fixed mask;
/// the password itself is never placed in the prompt UI.
/// </summary>
public sealed class PasswordFieldPromptItem
{
    public PasswordFieldPromptItem(Guid id, string? name, string? account, string? icon = null)
    {
        Id = id;
        Account = (account ?? string.Empty).Trim();
        var trimmedName = (name ?? string.Empty).Trim();
        DisplayName = trimmedName.Length > 0 ? trimmedName : (Account.Length > 0 ? Account : "Saved password");
        ShowAccount = Account.Length > 0 && !string.Equals(Account, DisplayName, StringComparison.Ordinal);
        Icon = IconValue.Normalize(icon);
    }

    public Guid Id { get; }

    public string DisplayName { get; }

    public string Account { get; }

    public string Icon { get; }

    public bool ShowAccount { get; }

    /// <summary>Passwords are always masked in the prompt, whatever their real length.</summary>
    public string MaskedPassword => "********";
}
