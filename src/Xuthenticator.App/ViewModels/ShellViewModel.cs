using System.Collections.ObjectModel;
using System.Windows.Threading;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;

namespace Xuthenticator.App.ViewModels;

/// <summary>
/// State for the unlocked shell: filtered lists, navigation, TOTP ticking and export selections.
/// </summary>
public sealed class ShellViewModel : ObservableObject
{
    public const string PageAuth = "auth";
    public const string PagePasswords = "passwords";
    public const string PageRecovery = "recovery";
    public const string PageBackupCodes = "backup-codes";
    public const string PageTransfer = "transfer";
    public const string PageSettings = "settings";

    private readonly AppController _app;
    private readonly DispatcherTimer _timer;
    private readonly List<AuthItemViewModel> _allAuth = [];
    private readonly List<PasswordItemViewModel> _allPasswords = [];
    private readonly List<RecoveryItemViewModel> _allRecovery = [];
    private readonly List<BackupCodeItemViewModel> _allBackupCodes = [];
    private string _authSearch = string.Empty;
    private string _passwordSearch = string.Empty;
    private string _recoverySearch = string.Empty;
    private string _backupCodeSearch = string.Empty;
    private string _authFilter = "all";
    private string _page = PageAuth;
    private bool _codesVisible;

    public ShellViewModel(AppController app)
    {
        _app = app;
        Settings = new SettingsViewModel(app);
        AuthItems = [];
        PasswordItems = [];
        RecoveryItems = [];
        BackupCodeItems = [];
        ExportAccounts = [];
        ExportPasswords = [];
        ExportRecovery = [];
        ExportBackupCodes = [];

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(100),
        };
        _timer.Tick += (_, _) => OnTick();

        RaisePageFlags();
        RaiseAuthState();
        RaisePasswordState();
        RaiseRecoveryState();
        RaiseBackupCodeState();
    }

    public ObservableCollection<AuthItemViewModel> AuthItems { get; }

    public ObservableCollection<PasswordItemViewModel> PasswordItems { get; }

    public ObservableCollection<RecoveryItemViewModel> RecoveryItems { get; }

    public ObservableCollection<BackupCodeItemViewModel> BackupCodeItems { get; }

    public ObservableCollection<SelectableAccountViewModel> ExportAccounts { get; }

    public ObservableCollection<SelectablePasswordViewModel> ExportPasswords { get; }

    public ObservableCollection<SelectableRecoveryViewModel> ExportRecovery { get; }

    public ObservableCollection<SelectableBackupCodeViewModel> ExportBackupCodes { get; }

    public SettingsViewModel Settings { get; }

    // ------------------------------- Navigation -------------------------------
    public string ActivePage => _page;

    public bool IsAuthPage
    {
        get => _page == PageAuth;
        set
        {
            if (value)
            {
                Navigate(PageAuth);
            }
        }
    }

    public bool IsPasswordsPage
    {
        get => _page == PagePasswords;
        set
        {
            if (value)
            {
                Navigate(PagePasswords);
            }
        }
    }

    public bool IsRecoveryPage
    {
        get => _page == PageRecovery;
        set
        {
            if (value)
            {
                Navigate(PageRecovery);
            }
        }
    }

    public bool IsBackupCodesPage
    {
        get => _page == PageBackupCodes;
        set
        {
            if (value)
            {
                Navigate(PageBackupCodes);
            }
        }
    }

    public bool IsTransferPage
    {
        get => _page == PageTransfer;
        set
        {
            if (value)
            {
                Navigate(PageTransfer);
            }
        }
    }

    public bool IsSettingsPage
    {
        get => _page == PageSettings;
        set
        {
            if (value)
            {
                Navigate(PageSettings);
            }
        }
    }

    public void Navigate(string page)
    {
        if (page is not (PageAuth or PagePasswords or PageRecovery or PageBackupCodes or PageTransfer or PageSettings))
        {
            page = PageAuth;
        }

        var changed = _page != page;
        _page = page;

        if (page != PagePasswords)
        {
            HideAllPasswordReveals();
        }

        if (page != PageAuth)
        {
            CodesVisible = false;
        }

        if (page == PageTransfer)
        {
            RebuildExportLists();
        }
        else if (page == PageSettings)
        {
            Settings.Refresh();
        }

        if (changed)
        {
            RaisePageFlags();
        }
    }

    private void RaisePageFlags() =>
        OnPropertiesChanged(
            nameof(ActivePage),
            nameof(IsAuthPage),
            nameof(IsPasswordsPage),
            nameof(IsRecoveryPage),
            nameof(IsBackupCodesPage),
            nameof(IsTransferPage),
            nameof(IsSettingsPage));

    // ------------------------------- Auth -------------------------------
    public string AuthSearch
    {
        get => _authSearch;
        set
        {
            if (SetProperty(ref _authSearch, value ?? string.Empty))
            {
                ApplyAuthFilter();
            }
        }
    }

    public string AuthFilter
    {
        get => _authFilter;
        set
        {
            value = value is "totp" or "hotp" ? value : "all";
            if (SetProperty(ref _authFilter, value))
            {
                OnPropertiesChanged(nameof(IsFilterAll), nameof(IsFilterTotp), nameof(IsFilterHotp));
                ApplyAuthFilter();
            }
        }
    }

    public bool IsFilterAll
    {
        get => _authFilter == "all";
        set
        {
            if (value)
            {
                AuthFilter = "all";
            }
        }
    }

    public bool IsFilterTotp
    {
        get => _authFilter == "totp";
        set
        {
            if (value)
            {
                AuthFilter = "totp";
            }
        }
    }

    public bool IsFilterHotp
    {
        get => _authFilter == "hotp";
        set
        {
            if (value)
            {
                AuthFilter = "hotp";
            }
        }
    }

    public int AuthCount => _allAuth.Count;

    public int PasswordCount => _allPasswords.Count;

    public int RecoveryCount => _allRecovery.Count;

    public int BackupCodeCount => _allBackupCodes.Count;

    public bool HasAccounts => _allAuth.Count > 0;

    public bool HasPasswords => _allPasswords.Count > 0;

    public bool HasRecoveryEntries => _allRecovery.Count > 0;

    public bool HasBackupCodes => _allBackupCodes.Count > 0;

    public bool HasFilteredAuth => AuthItems.Count > 0;

    public bool HasFilteredPasswords => PasswordItems.Count > 0;

    public bool HasFilteredRecovery => RecoveryItems.Count > 0;

    public bool HasFilteredBackupCodes => BackupCodeItems.Count > 0;

    /// <summary>Auth cards can be dragged to reorder only when no search or code-type filter hides items and there are at least two.</summary>
    public bool CanReorderAuth => _authFilter == "all" && _authSearch.Trim().Length == 0 && _allAuth.Count > 1;

    /// <summary>Password rows can be dragged to reorder only when no search hides items and there are at least two.</summary>
    public bool CanReorderPasswords => _passwordSearch.Trim().Length == 0 && _allPasswords.Count > 1;

    /// <summary>Recovery rows can be dragged to reorder only when no search hides items and there are at least two.</summary>
    public bool CanReorderRecovery => _recoverySearch.Trim().Length == 0 && _allRecovery.Count > 1;

    /// <summary>Backup-code cards can be dragged to reorder only when no search hides items and there are at least two.</summary>
    public bool CanReorderBackupCodes => _backupCodeSearch.Trim().Length == 0 && _allBackupCodes.Count > 1;

    /// <summary>Vault has no accounts at all.</summary>
    public bool ShowAuthEmpty => _allAuth.Count == 0;

    /// <summary>Vault has accounts but the current search/filter hides them all.</summary>
    public bool ShowAuthNoResults => _allAuth.Count > 0 && AuthItems.Count == 0;

    public bool ShowPasswordsEmpty => _allPasswords.Count == 0;

    public bool ShowPasswordsNoResults => _allPasswords.Count > 0 && PasswordItems.Count == 0;

    public bool ShowRecoveryEmpty => _allRecovery.Count == 0;

    public bool ShowRecoveryNoResults => _allRecovery.Count > 0 && RecoveryItems.Count == 0;

    public bool ShowBackupCodesEmpty => _allBackupCodes.Count == 0;

    public bool ShowBackupCodesNoResults => _allBackupCodes.Count > 0 && BackupCodeItems.Count == 0;

    public bool HasExportAccounts => ExportAccounts.Count > 0;

    public bool HasExportPasswords => ExportPasswords.Count > 0;

    public bool HasExportRecovery => ExportRecovery.Count > 0;

    public bool HasExportBackupCodes => ExportBackupCodes.Count > 0;

    // ------------------------------- Auth code visibility -------------------------------
    /// <summary>Global eye toggle for the Authenticator page. Codes start hidden after unlock.</summary>
    public bool CodesVisible
    {
        get => _codesVisible;
        private set
        {
            if (_codesVisible == value)
            {
                return;
            }

            _codesVisible = value;
            foreach (var item in _allAuth)
            {
                item.SetCodesVisible(value);
            }

            OnPropertiesChanged(nameof(CodesVisible), nameof(IsCodesHidden), nameof(CodesToggleToolTip));
        }
    }

    public bool IsCodesHidden => !_codesVisible;

    public string CodesToggleToolTip => _codesVisible ? "Hide codes" : "Show codes";

    public void ToggleCodesVisible() => CodesVisible = !CodesVisible;

    public void ClearAuthFilters()
    {
        _authSearch = string.Empty;
        _authFilter = "all";
        OnPropertiesChanged(nameof(AuthSearch), nameof(AuthFilter), nameof(IsFilterAll), nameof(IsFilterTotp), nameof(IsFilterHotp));
        ApplyAuthFilter();
    }

    private void ApplyAuthFilter()
    {
        var query = _authSearch.Trim();
        AuthItems.Clear();
        foreach (var item in _allAuth)
        {
            if (_authFilter == "totp" && !item.IsTotp)
            {
                continue;
            }

            if (_authFilter == "hotp" && !item.IsHotp)
            {
                continue;
            }

            if (query.Length > 0 && !Matches(item.Title, query) && !Matches(item.Subtitle, query))
            {
                continue;
            }

            AuthItems.Add(item);
        }

        RaiseAuthState();
    }

    private void RaiseAuthState() =>
        OnPropertiesChanged(nameof(HasFilteredAuth), nameof(ShowAuthEmpty), nameof(ShowAuthNoResults), nameof(CanReorderAuth));

    // ------------------------------- Passwords -------------------------------
    public string PasswordSearch
    {
        get => _passwordSearch;
        set
        {
            if (SetProperty(ref _passwordSearch, value ?? string.Empty))
            {
                ApplyPasswordFilter();
            }
        }
    }

    private void ApplyPasswordFilter()
    {
        var query = _passwordSearch.Trim();
        PasswordItems.Clear();
        foreach (var item in _allPasswords)
        {
            if (query.Length > 0 && !Matches(item.Title, query) && !Matches(item.Subtitle, query))
            {
                continue;
            }

            PasswordItems.Add(item);
        }

        RaisePasswordState();
    }

    private void RaisePasswordState() =>
        OnPropertiesChanged(nameof(HasFilteredPasswords), nameof(ShowPasswordsEmpty), nameof(ShowPasswordsNoResults), nameof(CanReorderPasswords));

    // ------------------------------- Recovery -------------------------------
    public string RecoverySearch
    {
        get => _recoverySearch;
        set
        {
            if (SetProperty(ref _recoverySearch, value ?? string.Empty))
            {
                ApplyRecoveryFilter();
            }
        }
    }

    private void ApplyRecoveryFilter()
    {
        var query = _recoverySearch.Trim();
        RecoveryItems.Clear();
        foreach (var item in _allRecovery)
        {
            if (query.Length > 0
                && !Matches(item.Title, query)
                && !Matches(item.Subtitle, query)
                && !Matches(item.Entry.Account, query)
                && !Matches(item.Entry.FileName, query)
                && !Matches(item.Detail, query))
            {
                continue;
            }

            RecoveryItems.Add(item);
        }

        RaiseRecoveryState();
    }

    private void RaiseRecoveryState() =>
        OnPropertiesChanged(nameof(HasFilteredRecovery), nameof(ShowRecoveryEmpty), nameof(ShowRecoveryNoResults), nameof(CanReorderRecovery));

    // ------------------------------- Backup codes -------------------------------
    public string BackupCodeSearch
    {
        get => _backupCodeSearch;
        set
        {
            if (SetProperty(ref _backupCodeSearch, value ?? string.Empty))
            {
                ApplyBackupCodeFilter();
            }
        }
    }

    private void ApplyBackupCodeFilter()
    {
        var query = _backupCodeSearch.Trim();
        BackupCodeItems.Clear();
        foreach (var item in _allBackupCodes)
        {
            if (query.Length > 0
                && !Matches(item.Title, query)
                && !Matches(item.Subtitle, query)
                && !Matches(item.Entry.Account, query)
                && !Matches(item.Entry.SourceFileName, query)
                && !item.Entry.Codes.Any(code => Matches(code, query)))
            {
                continue;
            }

            BackupCodeItems.Add(item);
        }

        RaiseBackupCodeState();
    }

    private void RaiseBackupCodeState() =>
        OnPropertiesChanged(nameof(HasFilteredBackupCodes), nameof(ShowBackupCodesEmpty), nameof(ShowBackupCodesNoResults), nameof(CanReorderBackupCodes));

    private static bool Matches(string source, string query) =>
        source.Contains(query, StringComparison.OrdinalIgnoreCase);

    // ------------------------------- Reload / lock -------------------------------
    /// <summary>Rebuilds view models from the unlocked vault. Revealed passwords are always hidden again.</summary>
    public void Reload()
    {
        HideAllPasswordReveals();
        _allAuth.Clear();
        _allPasswords.Clear();
        _allRecovery.Clear();
        _allBackupCodes.Clear();
        AuthItems.Clear();
        PasswordItems.Clear();
        RecoveryItems.Clear();
        BackupCodeItems.Clear();

        var data = _app.Vault.Data;
        if (data is not null)
        {
            foreach (var entry in data.Authenticators)
            {
                var item = new AuthItemViewModel(entry);
                item.SetCodesVisible(_codesVisible);
                _allAuth.Add(item);
            }

            foreach (var entry in data.Passwords)
            {
                _allPasswords.Add(new PasswordItemViewModel(entry));
            }

            foreach (var entry in data.RecoveryEntries)
            {
                _allRecovery.Add(new RecoveryItemViewModel(entry));
            }

            foreach (var entry in data.BackupCodes)
            {
                _allBackupCodes.Add(new BackupCodeItemViewModel(entry));
            }
        }

        OnPropertiesChanged(
            nameof(AuthCount),
            nameof(PasswordCount),
            nameof(RecoveryCount),
            nameof(BackupCodeCount),
            nameof(HasAccounts),
            nameof(HasPasswords),
            nameof(HasRecoveryEntries),
            nameof(HasBackupCodes));
        ApplyAuthFilter();
        ApplyPasswordFilter();
        ApplyRecoveryFilter();
        ApplyBackupCodeFilter();
        RebuildExportLists();
    }

    /// <summary>Removes all plaintext view models when the vault locks.</summary>
    public void ClearSensitiveState()
    {
        CodesVisible = false;
        HideAllPasswordReveals();
        _allAuth.Clear();
        _allPasswords.Clear();
        _allRecovery.Clear();
        _allBackupCodes.Clear();
        AuthItems.Clear();
        PasswordItems.Clear();
        RecoveryItems.Clear();
        BackupCodeItems.Clear();
        ExportAccounts.Clear();
        ExportPasswords.Clear();
        ExportRecovery.Clear();
        ExportBackupCodes.Clear();
        _authSearch = string.Empty;
        _passwordSearch = string.Empty;
        _recoverySearch = string.Empty;
        _backupCodeSearch = string.Empty;
        _authFilter = "all";
        OnPropertiesChanged(
            nameof(AuthSearch),
            nameof(PasswordSearch),
            nameof(RecoverySearch),
            nameof(BackupCodeSearch),
            nameof(AuthFilter),
            nameof(IsFilterAll),
            nameof(IsFilterTotp),
            nameof(IsFilterHotp),
            nameof(AuthCount),
            nameof(PasswordCount),
            nameof(RecoveryCount),
            nameof(BackupCodeCount),
            nameof(HasAccounts),
            nameof(HasPasswords),
            nameof(HasRecoveryEntries),
            nameof(HasBackupCodes),
            nameof(HasExportAccounts),
            nameof(HasExportPasswords),
            nameof(HasExportRecovery),
            nameof(HasExportBackupCodes));
        RaiseAuthState();
        RaisePasswordState();
        RaiseRecoveryState();
        RaiseBackupCodeState();
        _page = PageAuth;
        RaisePageFlags();
    }

    public void HideAllPasswordReveals()
    {
        foreach (var item in _allPasswords)
        {
            item.Hide();
        }
    }

    private void RebuildExportLists()
    {
        ExportAccounts.Clear();
        ExportPasswords.Clear();
        ExportRecovery.Clear();
        ExportBackupCodes.Clear();
        var data = _app.Vault.Data;
        if (data is not null)
        {
            foreach (var entry in data.Authenticators)
            {
                ExportAccounts.Add(new SelectableAccountViewModel(entry));
            }

            foreach (var entry in data.Passwords)
            {
                ExportPasswords.Add(new SelectablePasswordViewModel(entry));
            }

            foreach (var entry in data.RecoveryEntries)
            {
                ExportRecovery.Add(new SelectableRecoveryViewModel(entry));
            }

            foreach (var entry in data.BackupCodes)
            {
                ExportBackupCodes.Add(new SelectableBackupCodeViewModel(entry));
            }
        }

        OnPropertiesChanged(
            nameof(HasExportAccounts),
            nameof(HasExportPasswords),
            nameof(HasExportRecovery),
            nameof(HasExportBackupCodes));
    }

    // ------------------------------- Timer -------------------------------
    public void Start()
    {
        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    public void Stop() => _timer.Stop();

    private void OnTick()
    {
        if (!_app.Vault.IsUnlocked)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var utcNow = now.UtcDateTime;
        foreach (var item in _allAuth)
        {
            item.Refresh(now);
            item.TickCopied(utcNow);
        }

        foreach (var item in _allPasswords)
        {
            item.TickCopied(utcNow);
        }

        foreach (var item in _allRecovery)
        {
            item.TickCopied(utcNow);
        }

        foreach (var item in _allBackupCodes)
        {
            item.TickCopied(utcNow);
            foreach (var row in item.Rows)
            {
                row.TickCopied(utcNow);
            }
        }
    }

    public void RefreshThemeVisuals()
    {
        foreach (var item in _allAuth)
        {
            item.RefreshRingBrush();
        }
    }
}
