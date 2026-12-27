using System.Collections.ObjectModel;
using Xuthenticator.App.Services;
using Xuthenticator.Core.Security;

namespace Xuthenticator.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppController _app;
    private OptionItem _selectedAutoLock;
    private OptionItem _selectedClearClipboard;
    private bool _launchAtLogin;

    public SettingsViewModel(AppController app)
    {
        _app = app;
        AutoLockOptions =
        [
            new OptionItem("Never", 0),
            new OptionItem("After 1 minute", 1),
            new OptionItem("After 5 minutes", 5),
            new OptionItem("After 15 minutes", 15),
            new OptionItem("After 30 minutes", 30),
            new OptionItem("After 1 hour", 60),
        ];
        ClearClipboardOptions =
        [
            new OptionItem("After 15 seconds", 15),
            new OptionItem("After 30 seconds", 30),
            new OptionItem("After 1 minute", 60),
            new OptionItem("After 2 minutes", 120),
            new OptionItem("Never", 0),
        ];

        _selectedAutoLock = AutoLockOptions.FirstOrDefault(o => o.Value == app.Settings.AutoLockMinutes) ?? AutoLockOptions[2];
        _selectedClearClipboard = ClearClipboardOptions.FirstOrDefault(o => o.Value == app.Settings.ClearClipboardSeconds) ?? ClearClipboardOptions[1];
        _launchAtLogin = SafeIsStartupEnabled();
        RefreshIgnoredPromptApps();
        _app.Updates.StateChanged += OnUpdateStateChanged;
    }

    public sealed record OptionItem(string Label, int Value)
    {
        // The ComboBox template renders the selected item through a ContentPresenter without
        // DisplayMemberPath support, so make ToString() return the visible label.
        public override string ToString() => Label;
    }

    public IReadOnlyList<OptionItem> AutoLockOptions { get; }

    public IReadOnlyList<OptionItem> ClearClipboardOptions { get; }

    public string VersionText => "Version " + _app.Updates.CurrentVersionText;

    public string DataDirectory => _app.Paths.DataDirectory;

    public OptionItem SelectedAutoLock
    {
        get => _selectedAutoLock;
        set
        {
            if (value is null || ReferenceEquals(value, _selectedAutoLock))
            {
                return;
            }

            _selectedAutoLock = value;
            OnPropertyChanged();
            _app.Settings.AutoLockMinutes = value.Value;
            _app.SaveSettings();
        }
    }

    public OptionItem SelectedClearClipboard
    {
        get => _selectedClearClipboard;
        set
        {
            if (value is null || ReferenceEquals(value, _selectedClearClipboard))
            {
                return;
            }

            _selectedClearClipboard = value;
            OnPropertyChanged();
            _app.Settings.ClearClipboardSeconds = value.Value;
            _app.Clipboard.ClearAfterSeconds = value.Value;
            _app.SaveSettings();
        }
    }

    public bool ThemeIsDark
    {
        get => _app.Settings.Theme == ThemeService.Dark;
        set
        {
            if (value)
            {
                SetTheme(ThemeService.Dark);
            }
        }
    }

    public bool ThemeIsLight
    {
        get => _app.Settings.Theme == ThemeService.Light;
        set
        {
            if (value)
            {
                SetTheme(ThemeService.Light);
            }
        }
    }

    public bool ThemeIsSystem
    {
        get => _app.Settings.Theme == ThemeService.System;
        set
        {
            if (value)
            {
                SetTheme(ThemeService.System);
            }
        }
    }

    private void SetTheme(string mode)
    {
        if (_app.Settings.Theme == mode)
        {
            return;
        }

        _app.Settings.Theme = mode;
        _app.SaveSettings();
        _app.Theme.SetMode(mode);
        OnPropertiesChanged(nameof(ThemeIsDark), nameof(ThemeIsLight), nameof(ThemeIsSystem));
    }

    public bool LaunchAtLogin
    {
        get => _launchAtLogin;
        set
        {
            if (_launchAtLogin == value)
            {
                return;
            }

            try
            {
                _app.Startup.SetEnabled(value);
                _launchAtLogin = _app.Startup.IsEnabled();
                OnPropertyChanged();
                _app.Toast(_launchAtLogin ? $"{AppIdentity.DisplayName} will start minimized at sign-in" : "Launch at sign-in disabled", ToastKind.Success);
            }
            catch (Exception ex)
            {
                _launchAtLogin = SafeIsStartupEnabled();
                OnPropertyChanged();
                _app.Toast("Could not update the startup setting: " + ex.Message, ToastKind.Error);
            }
        }
    }

    public bool MinimizeToTray
    {
        get => _app.Settings.MinimizeToTray;
        set
        {
            if (_app.Settings.MinimizeToTray == value)
            {
                return;
            }

            _app.Settings.MinimizeToTray = value;
            _app.SaveSettings();
            OnPropertyChanged();
            _app.Toast(value ? $"Closing the window will keep {AppIdentity.DisplayName} in the tray" : $"Closing the window will quit {AppIdentity.DisplayName}", ToastKind.Info);
        }
    }

    // ------------------------------- Updates -------------------------------
    public bool AutoUpdateEnabled
    {
        get => _app.Settings.AutoUpdateEnabled;
        set
        {
            if (_app.Settings.AutoUpdateEnabled == value)
            {
                return;
            }

            _app.Settings.AutoUpdateEnabled = value;
            _app.SaveSettings();
            OnPropertyChanged();
            _app.OnAutoUpdateEnabledChanged(value);
            _app.Toast(value ? "Automatic updates enabled" : "Automatic updates disabled", ToastKind.Info);
        }
    }

    public string UpdateStatusText => _app.Updates.StatusText;

    public bool CanCheckForUpdates => !_app.Updates.IsBusy;

    public bool HasReadyUpdate => _app.Updates.HasReadyUpdate;

    private void OnUpdateStateChanged() =>
        OnPropertiesChanged(nameof(UpdateStatusText), nameof(CanCheckForUpdates), nameof(HasReadyUpdate));

    // ------------------------------- Password hints -------------------------------
    public bool PasswordHintsEnabled
    {
        get => _app.Settings.PasswordHintsEnabled;
        set
        {
            if (_app.Settings.PasswordHintsEnabled == value)
            {
                return;
            }

            _app.Settings.PasswordHintsEnabled = value;
            _app.SaveSettings();
            OnPropertyChanged();
        }
    }

    public string Hint1
    {
        get => GetHint(0);
        set => SetHint(0, value);
    }

    public string Hint2
    {
        get => GetHint(1);
        set => SetHint(1, value);
    }

    public string Hint3
    {
        get => GetHint(2);
        set => SetHint(2, value);
    }

    private string GetHint(int index)
    {
        var hints = _app.Settings.PasswordHints;
        return index < hints.Count ? hints[index] ?? string.Empty : string.Empty;
    }

    private void SetHint(int index, string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > SettingsService.MaxPasswordHintLength)
        {
            text = text[..SettingsService.MaxPasswordHintLength];
        }

        var hints = _app.Settings.PasswordHints;
        while (hints.Count < SettingsService.MaxPasswordHints)
        {
            hints.Add(string.Empty);
        }

        if (index >= SettingsService.MaxPasswordHints || hints[index] == text)
        {
            return;
        }

        hints[index] = text;
        OnPropertyChanged(index switch
        {
            0 => nameof(Hint1),
            1 => nameof(Hint2),
            _ => nameof(Hint3),
        });
        _app.SaveSettings();
    }

    // ------------------------------- Password prompts -------------------------------
    public bool PasswordPromptsEnabled
    {
        get => _app.Settings.PasswordPromptsEnabled;
        set
        {
            if (_app.Settings.PasswordPromptsEnabled == value)
            {
                return;
            }

            _app.Settings.PasswordPromptsEnabled = value;
            _app.SaveSettings();
            OnPropertyChanged();
            _app.RefreshPasswordPrompts();
            _app.Toast(value ? "Password prompts enabled" : "Password prompts disabled", ToastKind.Info);
        }
    }

    public ObservableCollection<string> IgnoredPromptApps { get; } = [];

    public bool HasIgnoredPromptApps => IgnoredPromptApps.Count > 0;

    public void RefreshIgnoredPromptApps()
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in _app.Settings.IgnoredPromptApps)
        {
            var name = SettingsService.NormalizePromptAppName(raw);
            if (name.Length > 0 && seen.Add(name))
            {
                names.Add(name);
            }
        }

        names.Sort(StringComparer.Ordinal);
        if (!IgnoredPromptApps.SequenceEqual(names, StringComparer.Ordinal))
        {
            IgnoredPromptApps.Clear();
            foreach (var name in names)
            {
                IgnoredPromptApps.Add(name);
            }
        }

        OnPropertyChanged(nameof(HasIgnoredPromptApps));
    }

    public void RemoveIgnoredPromptApp(string? appName)
    {
        var name = SettingsService.NormalizePromptAppName(appName);
        if (name.Length == 0)
        {
            return;
        }

        var removed = _app.Settings.IgnoredPromptApps.RemoveAll(
            a => string.Equals(SettingsService.NormalizePromptAppName(a), name, StringComparison.Ordinal)) > 0;
        if (!removed)
        {
            return;
        }

        _app.SaveSettings();
        RefreshIgnoredPromptApps();
        _app.RefreshPasswordPrompts();
        _app.Toast($"{name} can trigger password prompts again", ToastKind.Success);
    }

    public void Refresh()
    {
        _launchAtLogin = SafeIsStartupEnabled();
        _selectedAutoLock = AutoLockOptions.FirstOrDefault(o => o.Value == _app.Settings.AutoLockMinutes) ?? AutoLockOptions[2];
        _selectedClearClipboard = ClearClipboardOptions.FirstOrDefault(o => o.Value == _app.Settings.ClearClipboardSeconds) ?? ClearClipboardOptions[1];
        RefreshIgnoredPromptApps();
        OnPropertiesChanged(nameof(ThemeIsDark), nameof(ThemeIsLight), nameof(ThemeIsSystem), nameof(LaunchAtLogin),
            nameof(MinimizeToTray), nameof(SelectedAutoLock), nameof(SelectedClearClipboard), nameof(DataDirectory),
            nameof(PasswordHintsEnabled), nameof(Hint1), nameof(Hint2), nameof(Hint3),
            nameof(PasswordPromptsEnabled), nameof(HasIgnoredPromptApps),
            nameof(AutoUpdateEnabled), nameof(UpdateStatusText), nameof(CanCheckForUpdates), nameof(HasReadyUpdate));
    }

    private bool SafeIsStartupEnabled()
    {
        try
        {
            return _app.Startup.IsEnabled();
        }
        catch
        {
            return false;
        }
    }
}
