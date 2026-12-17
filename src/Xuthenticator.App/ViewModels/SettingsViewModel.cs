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
    }

    public sealed record OptionItem(string Label, int Value)
    {
        // The ComboBox template renders the selected item through a ContentPresenter without
        // DisplayMemberPath support, so make ToString() return the visible label.
        public override string ToString() => Label;
    }

    public IReadOnlyList<OptionItem> AutoLockOptions { get; }

    public IReadOnlyList<OptionItem> ClearClipboardOptions { get; }

    public string VersionText => "Version 1.0.0";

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
                _app.Toast(_launchAtLogin ? "Xuthenticator will start minimized at sign-in" : "Launch at sign-in disabled", ToastKind.Success);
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
            _app.Toast(value ? "Closing the window will keep Xuthenticator in the tray" : "Closing the window will quit Xuthenticator", ToastKind.Info);
        }
    }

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

    public void Refresh()
    {
        _launchAtLogin = SafeIsStartupEnabled();
        _selectedAutoLock = AutoLockOptions.FirstOrDefault(o => o.Value == _app.Settings.AutoLockMinutes) ?? AutoLockOptions[2];
        _selectedClearClipboard = ClearClipboardOptions.FirstOrDefault(o => o.Value == _app.Settings.ClearClipboardSeconds) ?? ClearClipboardOptions[1];
        OnPropertiesChanged(nameof(ThemeIsDark), nameof(ThemeIsLight), nameof(ThemeIsSystem), nameof(LaunchAtLogin),
            nameof(MinimizeToTray), nameof(SelectedAutoLock), nameof(SelectedClearClipboard), nameof(DataDirectory),
            nameof(PasswordHintsEnabled), nameof(Hint1), nameof(Hint2), nameof(Hint3));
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
