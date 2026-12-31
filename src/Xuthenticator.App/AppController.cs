using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Xuthenticator.App.Services;
using Xuthenticator.App.ViewModels;
using Xuthenticator.App.Views;
using Xuthenticator.Core.Icons;
using Xuthenticator.Core.ImportExport;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;
using Xuthenticator.Core.Security;
using Xuthenticator.Core.Services;

namespace Xuthenticator.App;

public enum ToastKind
{
    Info,
    Success,
    Error,
}

public enum ViewKind
{
    Onboarding,
    Lock,
    Shell,
}

public enum PendingAction
{
    None,
    OpenAuthAdd,
    OpenPasswordAdd,
    ShowAuth,
    ShowPasswords,
}

/// <summary>
/// Application brain: owns the vault session, settings, theme, tray, auto-lock, dialogs and atomic edits.
/// All members are expected to be used from the UI thread.
/// </summary>
public sealed class AppController : IDisposable
{
    /// <summary>How long the tray "Unlock for 30 seconds" action keeps password-field prompts active.</summary>
    public const int TemporaryUnlockSeconds = 30;

    private readonly SettingsService _settingsService;
    private readonly bool _startMinimized;
    private readonly DispatcherTimer _tickTimer;
    private readonly DispatcherTimer _updateTimer;
    private PasswordFieldPromptService? _passwordPrompts;
    private PendingAction _pending = PendingAction.None;
    private bool _isTemporaryUnlock;
    private bool _temporaryUnlockPromptOpen;
    private DateTime _temporaryUnlockUntilUtc;
    private DateTime _lastActivityUtc;
    private CursorPoint _lastCursor;
    private bool _inputHooked;
    private bool _systemEventsHooked;
    private bool _disposed;

    public AppController(AppPaths paths, bool startMinimized)
    {
        Paths = paths;
        _startMinimized = startMinimized;
        _settingsService = new SettingsService(paths.SettingsPath);
        Settings = _settingsService.Load();
        Vault = new VaultService(paths.DataDirectory);
        Theme = new ThemeService();
        Startup = new StartupService();
        Clipboard = new ClipboardService { ClearAfterSeconds = Settings.ClearClipboardSeconds };
        Fetcher = new QrImageFetcher();
        Updates = new UpdateService();
        Shell = new ShellViewModel(this);

        _tickTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _tickTimer.Tick += (_, _) => OnTick();

        _updateTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(8),
        };
        _updateTimer.Tick += OnUpdateTimerTick;
    }

    public AppPaths Paths { get; }

    public VaultService Vault { get; }

    public AppSettings Settings { get; private set; }

    public ThemeService Theme { get; }

    public StartupService Startup { get; }

    public ClipboardService Clipboard { get; }

    public QrImageFetcher Fetcher { get; }

    public UpdateService Updates { get; }

    public ShellViewModel Shell { get; }

    public MainWindow? MainWindow { get; private set; }

    public TrayService? Tray { get; private set; }

    public ViewKind View { get; private set; } = ViewKind.Onboarding;

    public bool IsQuitting { get; private set; }

    /// <summary>Human-readable reason for the most recent failed dialog action.</summary>
    public string LastError { get; private set; } = string.Empty;

    /// <summary>True when the most recent unlock attempt failed because the master password was incorrect.</summary>
    public bool LastUnlockWasWrongPassword { get; private set; }

    public bool IsUnlocked => Vault.IsUnlocked;

    /// <summary>
    /// True while the tray "Unlock for 30 seconds" action is active: password-field prompts are armed and the
    /// vault holds its decrypted data, but the shell is not loaded and the main window stays closed until it expires.
    /// </summary>
    public bool IsTemporaryUnlock => _isTemporaryUnlock;

    /// <summary>True while the "Unlock for 30 seconds" master-password dialog is open.</summary>
    public bool IsTemporaryUnlockPromptOpen => _temporaryUnlockPromptOpen;

    public int TemporaryUnlockRemainingSeconds
    {
        get
        {
            if (!_isTemporaryUnlock)
            {
                return 0;
            }

            var remaining = _temporaryUnlockUntilUtc - DateTime.UtcNow;
            return remaining <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(remaining.TotalSeconds);
        }
    }

    /// <summary>Raised whenever <see cref="View"/> changes (onboarding, lock or unlocked shell).</summary>
    public event Action? StateChanged;

    // ------------------------------- Startup / shutdown -------------------------------
    public void Initialize()
    {
        Theme.Initialize(Settings.Theme);
        Theme.ThemeChanged += OnThemeChanged;
        Clipboard.SecretCleared += OnClipboardSecretCleared;

        _lastCursor = GetCursorPoint();
        _lastActivityUtc = DateTime.UtcNow;
        _tickTimer.Start();

        MainWindow = new MainWindow(this);
        Tray = new TrayService(this);
        Tray.UpdateState();
        _passwordPrompts = new PasswordFieldPromptService(this);

        InputManager.Current.PreProcessInput += OnPreProcessInput;
        _inputHooked = true;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _systemEventsHooked = true;

        if (!Vault.VaultExists)
        {
            // A fresh install always shows the onboarding, even when launched with --minimized.
            SetView(ViewKind.Onboarding);
            MainWindow.Show();
            MainWindow.Activate();
        }
        else if (_startMinimized)
        {
            // Start quietly in the tray on the lock screen.
            SetView(ViewKind.Lock);
        }
        else
        {
            SetView(ViewKind.Lock);
            MainWindow.Show();
            MainWindow.Activate();
        }

        _passwordPrompts.Refresh();
        _updateTimer.Start();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tickTimer.Stop();
        _updateTimer.Stop();
        Updates.Dispose();
        if (_inputHooked)
        {
            InputManager.Current.PreProcessInput -= OnPreProcessInput;
            _inputHooked = false;
        }

        if (_systemEventsHooked)
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _systemEventsHooked = false;
        }

        Theme.ThemeChanged -= OnThemeChanged;
        Clipboard.SecretCleared -= OnClipboardSecretCleared;
        var passwordPrompts = _passwordPrompts;
        _passwordPrompts = null;
        passwordPrompts?.Dispose();
        Tray?.Dispose();
        Tray = null;
        Theme.Dispose();
        Clipboard.ClearIfOwned(raiseEvent: false);
        Shell.Stop();
        Vault.Lock();
        Vault.Dispose();
    }

    private void OnThemeChanged()
    {
        if (Vault.IsUnlocked)
        {
            Shell.RefreshThemeVisuals();
        }
    }

    private void OnClipboardSecretCleared()
    {
        if (MainWindow is { IsVisible: true })
        {
            Toast("Clipboard cleared", ToastKind.Info);
        }
    }

    private void SetView(ViewKind view)
    {
        View = view;
        StateChanged?.Invoke();
        Tray?.UpdateState();
    }

    // ------------------------------- Window / tray -------------------------------
    public void ShowMain()
    {
        if (MainWindow is null)
        {
            return;
        }

        // Any normal app interaction ends the tray-only temporary unlock; the window opens on the lock screen.
        LockTemporaryUnlock();

        if (!MainWindow.IsVisible)
        {
            MainWindow.Show();
        }

        if (MainWindow.WindowState == WindowState.Minimized)
        {
            MainWindow.WindowState = WindowState.Normal;
        }

        MainWindow.Activate();
        MainWindow.FocusActiveView();
    }

    public void HideMain() => MainWindow?.Hide();

    /// <summary>Called when the user closes the main window (title bar button, Alt+F4, taskbar).</summary>
    public void HandleWindowClose()
    {
        if (IsQuitting)
        {
            return;
        }

        if (Settings.MinimizeToTray)
        {
            MinimizeToTray();
        }
        else
        {
            Quit();
        }
    }

    public void MinimizeToTray()
    {
        if (MainWindow is null || IsQuitting)
        {
            return;
        }

        MainWindow.Hide();
        if (!Settings.TrayHintShown)
        {
            Settings.TrayHintShown = true;
            SaveSettings();
            Tray?.ShowBalloon("Still running in the tray. Click the tray icon to reopen Xuthenticator, add accounts, get codes or quit.", ToastKind.Info);
        }
    }

    public void Quit()
    {
        if (IsQuitting)
        {
            return;
        }

        IsQuitting = true;
        App.Diag("Quit called\n" + Environment.StackTrace);
        _updateTimer.Stop();
        Updates.Dispose();
        var passwordPrompts = _passwordPrompts;
        _passwordPrompts = null;
        passwordPrompts?.Dispose();
        CloseSecondaryWindows();
        _tickTimer.Stop();
        Shell.Stop();
        Clipboard.ClearIfOwned(raiseEvent: false);
        Vault.Lock();
        Shell.ClearSensitiveState();
        Tray?.Dispose();
        Tray = null;
        MainWindow?.Close();
        Application.Current?.Shutdown();
    }

    private void CloseSecondaryWindows()
    {
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        foreach (var window in app.Windows.OfType<Window>().Where(w => !ReferenceEquals(w, MainWindow) && w.IsVisible).ToList())
        {
            try
            {
                window.Close();
            }
            catch (InvalidOperationException)
            {
                // A dialog that is already closing.
            }
        }
    }

    /// <summary>Returns the best owner for a modal dialog: the active dialog, else the visible main window, else none.</summary>
    public Window? GetDialogOwner(Window? exclude = null)
    {
        var app = Application.Current;
        if (app is not null)
        {
            foreach (var window in app.Windows.OfType<Window>())
            {
                if (!ReferenceEquals(window, exclude) && !ReferenceEquals(window, MainWindow) && window.IsVisible && window.IsActive)
                {
                    return window;
                }
            }
        }

        return MainWindow is { IsVisible: true } ? MainWindow : null;
    }

    public bool? ShowDialog(Window dialog)
    {
        var owner = GetDialogOwner(dialog);
        if (owner is not null)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        return dialog.ShowDialog();
    }

    /// <summary>
    /// Tray action: asks for the master password and then arms password-field prompts only for 30 seconds.
    /// The main window is never shown and the normal unlocked shell is not loaded.
    /// </summary>
    public void TrayUnlockTemporarily()
    {
        if (IsQuitting || _temporaryUnlockPromptOpen || _isTemporaryUnlock || Vault.IsUnlocked || !Vault.VaultExists)
        {
            return;
        }

        if (!Settings.PasswordPromptsEnabled)
        {
            Tray?.ShowBalloon("Password prompts are off. Turn on password prompts in Settings to use the 30-second unlock.", ToastKind.Info);
            return;
        }

        var prompt = new PasswordPromptWindow(this, new PasswordPromptOptions
        {
            Title = "Unlock for 30 seconds",
            Description = "Unlocks password-field prompts for 30 seconds. The app window stays closed and access ends automatically.",
            FieldLabel = "MASTER PASSWORD",
            Placeholder = "Master password",
            SubmitLabel = "Unlock 30 seconds",
            OnSubmit = TryTemporaryUnlockAsync,
        });

        _temporaryUnlockPromptOpen = true;
        Tray?.UpdateState();
        try
        {
            prompt.ShowDialog();
        }
        finally
        {
            _temporaryUnlockPromptOpen = false;
            Tray?.UpdateState();
        }
    }

    private Task<string?> TryTemporaryUnlockAsync(string password) => UnlockTemporarilyAsync(password);

    /// <summary>
    /// Verifies the master password and arms password-field prompts for 30 seconds only. Used by the tray
    /// "Unlock for 30 seconds" action and by the floating unlock prompt shown when a password field gets focus
    /// while the vault is locked. The normal unlocked shell is not loaded and the main window stays closed.
    /// </summary>
    public async Task<string?> UnlockTemporarilyAsync(string password)
    {
        if (IsQuitting || !Vault.VaultExists || _isTemporaryUnlock || Vault.IsUnlocked)
        {
            return "The vault cannot be unlocked right now.";
        }

        LastError = string.Empty;
        LastUnlockWasWrongPassword = false;
        if (string.IsNullOrEmpty(password))
        {
            return "Enter your master password.";
        }

        try
        {
            await Vault.UnlockAsync(password);
        }
        catch (VaultAuthenticationException)
        {
            LastError = "Incorrect master password. Check Caps Lock and try again.";
            LastUnlockWasWrongPassword = true;
            return LastError;
        }
        catch (VaultFormatException ex)
        {
            return "The vault could not be opened: " + ex.Message;
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            return "The vault could not be opened: " + ex.Message;
        }

        _isTemporaryUnlock = true;
        _temporaryUnlockUntilUtc = DateTime.UtcNow.AddSeconds(TemporaryUnlockSeconds);
        _lastActivityUtc = DateTime.UtcNow;
        _lastCursor = GetCursorPoint();
        Tray?.UpdateState();
        _passwordPrompts?.Refresh();
        return null;
    }

    private void LockTemporaryUnlock()
    {
        if (_isTemporaryUnlock)
        {
            LockVault(revealWindow: false);
        }
    }

    private void ClearTemporaryUnlock()
    {
        _isTemporaryUnlock = false;
        _temporaryUnlockUntilUtc = DateTime.MinValue;
    }

    // Tray menu actions. While locked, the action is remembered and executed right after unlocking.
    public void TrayAddAuthenticator()
    {
        LockTemporaryUnlock();
        if (Vault.IsUnlocked)
        {
            HideMain();
            OpenAuthEditor(null);
        }
        else
        {
            _pending = PendingAction.OpenAuthAdd;
            ShowMain();
        }
    }

    public void TrayAddPassword()
    {
        LockTemporaryUnlock();
        if (Vault.IsUnlocked)
        {
            HideMain();
            OpenPasswordEditor(null);
        }
        else
        {
            _pending = PendingAction.OpenPasswordAdd;
            ShowMain();
        }
    }

    public void TrayGetCode()
    {
        LockTemporaryUnlock();
        if (Vault.IsUnlocked)
        {
            ShowMain();
            Shell.Navigate(ShellViewModel.PageAuth);
        }
        else
        {
            _pending = PendingAction.ShowAuth;
            ShowMain();
        }
    }

    public void TrayViewPasswords()
    {
        LockTemporaryUnlock();
        if (Vault.IsUnlocked)
        {
            ShowMain();
            Shell.Navigate(ShellViewModel.PagePasswords);
        }
        else
        {
            _pending = PendingAction.ShowPasswords;
            ShowMain();
        }
    }

    private void ExecutePendingAction()
    {
        var pending = _pending;
        _pending = PendingAction.None;
        switch (pending)
        {
            case PendingAction.OpenAuthAdd:
                HideMain();
                OpenAuthEditor(null);
                break;
            case PendingAction.OpenPasswordAdd:
                HideMain();
                OpenPasswordEditor(null);
                break;
            case PendingAction.ShowAuth:
                ShowMain();
                Shell.Navigate(ShellViewModel.PageAuth);
                break;
            case PendingAction.ShowPasswords:
                ShowMain();
                Shell.Navigate(ShellViewModel.PagePasswords);
                break;
        }
    }

    // ------------------------------- Vault session -------------------------------
    public async Task<bool> CreateVaultAsync(string password)
    {
        LastError = string.Empty;
        try
        {
            await Vault.CreateAsync(password);
        }
        catch (ArgumentException ex)
        {
            LastError = ex.Message;
            return false;
        }
        catch (InvalidOperationException ex)
        {
            LastError = ex.Message;
            return false;
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            LastError = "The vault could not be created: " + ex.Message;
            return false;
        }

        ResetActivity();
        Shell.Reload();
        Shell.Navigate(ShellViewModel.PageAuth);
        SetView(ViewKind.Shell);
        _passwordPrompts?.Refresh();
        return true;
    }

    public async Task<bool> UnlockAsync(string password)
    {
        LastError = string.Empty;
        LastUnlockWasWrongPassword = false;
        if (string.IsNullOrEmpty(password))
        {
            LastError = "Enter your master password.";
            return false;
        }

        try
        {
            await Vault.UnlockAsync(password);
        }
        catch (VaultAuthenticationException)
        {
            LastError = "Incorrect master password. Check Caps Lock and try again.";
            LastUnlockWasWrongPassword = true;
            return false;
        }
        catch (VaultFormatException ex)
        {
            LastError = "The vault could not be opened: " + ex.Message;
            return false;
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            LastError = "The vault could not be opened: " + ex.Message;
            return false;
        }

        ClearTemporaryUnlock();
        ResetActivity();
        Shell.Reload();
        Shell.Navigate(ShellViewModel.PageAuth);
        SetView(ViewKind.Shell);
        _passwordPrompts?.Refresh();
        ExecutePendingAction();
        return true;
    }

    public void LockVault(bool revealWindow = true)
    {
        if (MainWindow is null || IsQuitting)
        {
            return;
        }

        ClearTemporaryUnlock();
        _passwordPrompts?.Deactivate();
        CloseSecondaryWindows();
        if (Vault.IsUnlocked)
        {
            Clipboard.ClearIfOwned(raiseEvent: false);
            Vault.Lock();
        }

        _pending = PendingAction.None;
        Shell.Stop();
        Shell.ClearSensitiveState();
        SetView(Vault.VaultExists ? ViewKind.Lock : ViewKind.Onboarding);

        if (revealWindow)
        {
            if (!MainWindow.IsVisible)
            {
                ShowMain();
            }
            else if (MainWindow.WindowState == WindowState.Minimized)
            {
                MainWindow.WindowState = WindowState.Normal;
                MainWindow.Activate();
            }
        }

        // While locked, the prompt service keeps watching: clicking a password field in another app offers
        // the floating master-password window instead of the fill card.
        _passwordPrompts?.Refresh();
    }

    public async Task<string?> ChangeMasterPasswordAsync(string currentPassword, string newPassword)
    {
        try
        {
            await Vault.VerifyPasswordAsync(currentPassword);
        }
        catch (VaultAuthenticationException)
        {
            return "Current password is incorrect.";
        }
        catch (VaultFormatException ex)
        {
            return "The vault could not be read: " + ex.Message;
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            return "The vault could not be read: " + ex.Message;
        }

        var data = Vault.Data;
        if (data is null)
        {
            return "The vault is locked.";
        }

        try
        {
            await Vault.ChangePasswordAsync(newPassword, data);
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            return "The new password could not be saved: " + ex.Message;
        }

        ResetActivity();
        Toast("Master password changed", ToastKind.Success);
        return null;
    }

    // ------------------------------- Auto-lock -------------------------------
    private void ResetActivity()
    {
        _lastActivityUtc = DateTime.UtcNow;
        _lastCursor = GetCursorPoint();
    }

    private void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        if (!Vault.IsUnlocked || _isTemporaryUnlock)
        {
            return;
        }

        if (e.StagingItem.Input is KeyboardEventArgs or MouseButtonEventArgs or MouseWheelEventArgs)
        {
            _lastActivityUtc = DateTime.UtcNow;
        }
    }

    private void OnTick()
    {
        if (!Vault.IsUnlocked || IsQuitting || _temporaryUnlockPromptOpen)
        {
            // Auto-lock never runs while the 30-second prompt is verifying the master password.
            return;
        }

        var now = DateTime.UtcNow;
        if (_isTemporaryUnlock)
        {
            // Temporary unlock is a fixed 30-second window: cursor movement or input never extends it.
            if (now >= _temporaryUnlockUntilUtc)
            {
                LockVault(revealWindow: false);
                return;
            }

            _lastCursor = GetCursorPoint();
            _lastActivityUtc = now;
            Tray?.UpdateState();
            return;
        }

        var cursor = GetCursorPoint();
        if (cursor != _lastCursor)
        {
            _lastCursor = cursor;
            _lastActivityUtc = now;
        }

        var minutes = Settings.AutoLockMinutes;
        if (minutes > 0 && now - _lastActivityUtc >= TimeSpan.FromMinutes(minutes))
        {
            // Lock silently: never pop the window open from the tray or restore it from minimized.
            LockVault(revealWindow: false);
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock
            or SessionSwitchReason.SessionLogoff
            or SessionSwitchReason.ConsoleDisconnect
            or SessionSwitchReason.RemoteDisconnect)
        {
            if (Vault.IsUnlocked)
            {
                LockVault(revealWindow: false);
            }
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend && Vault.IsUnlocked)
        {
            LockVault(revealWindow: false);
        }
    }

    // ------------------------------- Mutations -------------------------------
    public async Task<bool> SaveAuthAsync(AuthEntry candidate, bool isNew)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            LastError = "The vault is locked.";
            return false;
        }

        AuthEntryValidator.Normalize(candidate);
        if (!AuthEntryValidator.TryValidate(candidate, out var validationError))
        {
            LastError = validationError;
            return false;
        }

        var snapshot = data.Authenticators.Select(a => a.Clone()).ToList();
        var now = DateTimeOffset.UtcNow;
        try
        {
            if (isNew)
            {
                candidate.Id = Guid.NewGuid();
                candidate.CreatedUtc = now;
                candidate.UpdatedUtc = now;
                data.Authenticators.Add(candidate);
            }
            else
            {
                var index = data.Authenticators.FindIndex(a => a.Id == candidate.Id);
                if (index < 0)
                {
                    LastError = "This account no longer exists.";
                    return false;
                }

                candidate.CreatedUtc = data.Authenticators[index].CreatedUtc;
                candidate.UpdatedUtc = now;
                data.Authenticators[index] = candidate;
            }

            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            data.Authenticators.Clear();
            data.Authenticators.AddRange(snapshot);
            LastError = "The vault could not be saved: " + ex.Message;
            return false;
        }

        ResetActivity();
        Shell.Reload();
        Toast(isNew ? "Authenticator added" : "Authenticator updated", ToastKind.Success);
        return true;
    }

    public async Task<bool> DeleteAuthAsync(Guid id)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            return false;
        }

        var snapshot = data.Authenticators.Select(a => a.Clone()).ToList();
        var removed = data.Authenticators.RemoveAll(a => a.Id == id) > 0;
        if (!removed)
        {
            return false;
        }

        try
        {
            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            data.Authenticators.Clear();
            data.Authenticators.AddRange(snapshot);
            LastError = "The vault could not be saved: " + ex.Message;
            Toast(LastError, ToastKind.Error);
            return false;
        }

        ResetActivity();
        Shell.Reload();
        Toast("Authenticator deleted", ToastKind.Success);
        return true;
    }

    /// <summary>
    /// Moves an authenticator card to <paramref name="insertIndex"/>, a gap index (0..count) in the current order
    /// before the drag started, and persists the new order atomically.
    /// </summary>
    public async Task<bool> ReorderAuthAsync(Guid id, int insertIndex)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            return false;
        }

        var list = data.Authenticators;
        var oldIndex = list.FindIndex(a => a.Id == id);
        if (oldIndex < 0)
        {
            return false;
        }

        insertIndex = Math.Clamp(insertIndex, 0, list.Count);
        var newIndex = insertIndex > oldIndex ? insertIndex - 1 : insertIndex;
        if (newIndex == oldIndex)
        {
            return false;
        }

        var snapshot = list.Select(a => a.Clone()).ToList();
        var moved = list[oldIndex];
        list.RemoveAt(oldIndex);
        list.Insert(newIndex, moved);
        try
        {
            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            list.Clear();
            list.AddRange(snapshot);
            LastError = "The vault could not be saved: " + ex.Message;
            Toast(LastError, ToastKind.Error);
            return false;
        }

        ResetActivity();
        Shell.Reload();
        return true;
    }

    /// <summary>
    /// Moves a password row to <paramref name="insertIndex"/>, a gap index (0..count) in the current order
    /// before the drag started, and persists the new order atomically.
    /// </summary>
    public async Task<bool> ReorderPasswordAsync(Guid id, int insertIndex)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            return false;
        }

        var list = data.Passwords;
        var oldIndex = list.FindIndex(p => p.Id == id);
        if (oldIndex < 0)
        {
            return false;
        }

        insertIndex = Math.Clamp(insertIndex, 0, list.Count);
        var newIndex = insertIndex > oldIndex ? insertIndex - 1 : insertIndex;
        if (newIndex == oldIndex)
        {
            return false;
        }

        var snapshot = list.Select(p => p.Clone()).ToList();
        var moved = list[oldIndex];
        list.RemoveAt(oldIndex);
        list.Insert(newIndex, moved);
        try
        {
            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            list.Clear();
            list.AddRange(snapshot);
            LastError = "The vault could not be saved: " + ex.Message;
            Toast(LastError, ToastKind.Error);
            return false;
        }

        ResetActivity();
        Shell.Reload();
        return true;
    }

    /// <summary>
    /// Moves a recovery entry to <paramref name="insertIndex"/>, a gap index (0..count) in the current order
    /// before the drag started, and persists the new order atomically.
    /// </summary>
    public async Task<bool> ReorderRecoveryAsync(Guid id, int insertIndex)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            return false;
        }

        var list = data.RecoveryEntries;
        var oldIndex = list.FindIndex(r => r.Id == id);
        if (oldIndex < 0)
        {
            return false;
        }

        insertIndex = Math.Clamp(insertIndex, 0, list.Count);
        var newIndex = insertIndex > oldIndex ? insertIndex - 1 : insertIndex;
        if (newIndex == oldIndex)
        {
            return false;
        }

        var snapshot = list.Select(r => r.Clone()).ToList();
        var moved = list[oldIndex];
        list.RemoveAt(oldIndex);
        list.Insert(newIndex, moved);
        try
        {
            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            list.Clear();
            list.AddRange(snapshot);
            LastError = "The vault could not be saved: " + ex.Message;
            Toast(LastError, ToastKind.Error);
            return false;
        }

        ResetActivity();
        Shell.Reload();
        return true;
    }

    /// <summary>
    /// Moves a backup-codes card to <paramref name="insertIndex"/>, a gap index (0..count) in the current order
    /// before the drag started, and persists the new order atomically.
    /// </summary>
    public async Task<bool> ReorderBackupCodeAsync(Guid id, int insertIndex)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            return false;
        }

        var list = data.BackupCodes;
        var oldIndex = list.FindIndex(b => b.Id == id);
        if (oldIndex < 0)
        {
            return false;
        }

        insertIndex = Math.Clamp(insertIndex, 0, list.Count);
        var newIndex = insertIndex > oldIndex ? insertIndex - 1 : insertIndex;
        if (newIndex == oldIndex)
        {
            return false;
        }

        var snapshot = list.Select(b => b.Clone()).ToList();
        var moved = list[oldIndex];
        list.RemoveAt(oldIndex);
        list.Insert(newIndex, moved);
        try
        {
            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            list.Clear();
            list.AddRange(snapshot);
            LastError = "The vault could not be saved: " + ex.Message;
            Toast(LastError, ToastKind.Error);
            return false;
        }

        ResetActivity();
        Shell.Reload();
        return true;
    }

    public async Task<bool> NextHotpAsync(AuthItemViewModel item)
    {
        var data = Vault.Data;
        if (data is null)
        {
            return false;
        }

        var entry = data.Authenticators.FirstOrDefault(a => a.Id == item.Id);
        if (entry is null || entry.Kind != OtpKind.Hotp)
        {
            return false;
        }

        var previousCounter = entry.Counter;
        var previousUpdated = entry.UpdatedUtc;
        entry.Counter = previousCounter + 1;
        entry.UpdatedUtc = DateTimeOffset.UtcNow;
        try
        {
            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            entry.Counter = previousCounter;
            entry.UpdatedUtc = previousUpdated;
            Toast("Could not save the new counter: " + ex.Message, ToastKind.Error);
            return false;
        }

        ResetActivity();
        item.RefreshHotp();
        return true;
    }

    public async Task<bool> SavePasswordAsync(PasswordEntry candidate, bool isNew)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            LastError = "The vault is locked.";
            return false;
        }

        candidate.Name = (candidate.Name ?? string.Empty).Trim();
        candidate.Account = (candidate.Account ?? string.Empty).Trim();
        candidate.Password ??= string.Empty;
        candidate.Icon = IconValue.Normalize(candidate.Icon);

        if (candidate.Name.Length > 128)
        {
            LastError = "Name must be 128 characters or fewer.";
            return false;
        }

        if (candidate.Account.Length == 0)
        {
            LastError = "Account is required.";
            return false;
        }

        if (candidate.Account.Length > 256)
        {
            LastError = "Account must be 256 characters or fewer.";
            return false;
        }

        if (candidate.Password.Length == 0)
        {
            LastError = "Password is required.";
            return false;
        }

        if (candidate.Password.Length > 1024)
        {
            LastError = "Password must be 1024 characters or fewer.";
            return false;
        }

        var snapshot = data.Passwords.Select(p => p.Clone()).ToList();
        var now = DateTimeOffset.UtcNow;
        try
        {
            if (isNew)
            {
                candidate.Id = Guid.NewGuid();
                candidate.CreatedUtc = now;
                candidate.UpdatedUtc = now;
                data.Passwords.Add(candidate);
            }
            else
            {
                var index = data.Passwords.FindIndex(p => p.Id == candidate.Id);
                if (index < 0)
                {
                    LastError = "This password no longer exists.";
                    return false;
                }

                candidate.CreatedUtc = data.Passwords[index].CreatedUtc;
                candidate.UpdatedUtc = now;
                data.Passwords[index] = candidate;
            }

            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            data.Passwords.Clear();
            data.Passwords.AddRange(snapshot);
            LastError = "The vault could not be saved: " + ex.Message;
            return false;
        }

        ResetActivity();
        Shell.Reload();
        Toast(isNew ? "Password saved" : "Password updated", ToastKind.Success);
        return true;
    }

    public async Task<bool> DeletePasswordAsync(Guid id)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            return false;
        }

        var snapshot = data.Passwords.Select(p => p.Clone()).ToList();
        var removed = data.Passwords.RemoveAll(p => p.Id == id) > 0;
        if (!removed)
        {
            return false;
        }

        try
        {
            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            data.Passwords.Clear();
            data.Passwords.AddRange(snapshot);
            LastError = "The vault could not be saved: " + ex.Message;
            Toast(LastError, ToastKind.Error);
            return false;
        }

        ResetActivity();
        Shell.Reload();
        Toast("Password deleted", ToastKind.Success);
        return true;
    }

    // ------------------------------- Recovery -------------------------------
    public async Task<bool> SaveRecoveryAsync(RecoveryEntry candidate, bool isNew)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            LastError = "The vault is locked.";
            return false;
        }

        RecoveryContentService.Normalize(candidate);
        if (!RecoveryContentService.TryValidate(candidate, out var validationError))
        {
            LastError = validationError;
            return false;
        }

        var snapshot = data.RecoveryEntries.Select(r => r.Clone()).ToList();
        var now = DateTimeOffset.UtcNow;
        try
        {
            if (isNew)
            {
                candidate.Id = Guid.NewGuid();
                candidate.CreatedUtc = now;
                candidate.UpdatedUtc = now;
                data.RecoveryEntries.Add(candidate);
            }
            else
            {
                var index = data.RecoveryEntries.FindIndex(r => r.Id == candidate.Id);
                if (index < 0)
                {
                    LastError = "This recovery entry no longer exists.";
                    return false;
                }

                candidate.CreatedUtc = data.RecoveryEntries[index].CreatedUtc;
                candidate.UpdatedUtc = now;
                data.RecoveryEntries[index] = candidate;
            }

            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            data.RecoveryEntries.Clear();
            data.RecoveryEntries.AddRange(snapshot);
            LastError = "The vault could not be saved: " + ex.Message;
            return false;
        }

        ResetActivity();
        Shell.Reload();
        Toast(isNew ? "Recovery saved" : "Recovery updated", ToastKind.Success);
        return true;
    }

    public async Task<bool> DeleteRecoveryAsync(Guid id)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            return false;
        }

        var snapshot = data.RecoveryEntries.Select(r => r.Clone()).ToList();
        var removed = data.RecoveryEntries.RemoveAll(r => r.Id == id) > 0;
        if (!removed)
        {
            return false;
        }

        try
        {
            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            data.RecoveryEntries.Clear();
            data.RecoveryEntries.AddRange(snapshot);
            LastError = "The vault could not be saved: " + ex.Message;
            Toast(LastError, ToastKind.Error);
            return false;
        }

        ResetActivity();
        Shell.Reload();
        Toast("Recovery deleted", ToastKind.Success);
        return true;
    }

    /// <summary>Saves the stored recovery file (or the manual text as a .txt file) to a location the user picks.</summary>
    public void GetRecoveryFile(RecoveryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var data = Vault.Data;
        if (data is null)
        {
            return;
        }

        var current = data.RecoveryEntries.FirstOrDefault(r => r.Id == entry.Id) ?? entry;
        var fileName = RecoveryContentService.GetDownloadFileName(current);
        var extension = Path.GetExtension(fileName);
        var hasExtension = extension.Length > 1;
        var save = new SaveFileDialog
        {
            Title = "Save recovery file",
            FileName = fileName,
            Filter = hasExtension
                ? $"{extension.TrimStart('.').ToUpperInvariant()} file (*{extension})|*{extension}|All files (*.*)|*.*"
                : "All files (*.*)|*.*",
            DefaultExt = hasExtension ? extension.TrimStart('.') : string.Empty,
            AddExtension = hasExtension,
            OverwritePrompt = true,
        };

        var owner = GetDialogOwner();
        var picked = owner is not null ? save.ShowDialog(owner) : save.ShowDialog();
        if (picked != true || string.IsNullOrWhiteSpace(save.FileName))
        {
            return;
        }

        try
        {
            if (current.FileData is { Length: > 0 })
            {
                File.WriteAllBytes(save.FileName, current.FileData);
            }
            else
            {
                var text = RecoveryContentService.NormalizeText(current.TextContent);
                File.WriteAllText(save.FileName, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            ResetActivity();
            Toast("File saved", ToastKind.Success);
        }
        catch (Exception ex) when (IsStorageError(ex) || ex is ArgumentException or System.Security.SecurityException)
        {
            Toast("Could not save the file: " + ex.Message, ToastKind.Error);
        }
    }

    // ------------------------------- Backup codes -------------------------------
    public async Task<bool> SaveBackupCodesAsync(BackupCodeEntry candidate, bool isNew)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            LastError = "The vault is locked.";
            return false;
        }

        BackupCodeService.Normalize(candidate);
        if (!BackupCodeService.TryValidate(candidate, out var validationError))
        {
            LastError = validationError;
            return false;
        }

        var snapshot = data.BackupCodes.Select(b => b.Clone()).ToList();
        var now = DateTimeOffset.UtcNow;
        try
        {
            if (isNew)
            {
                candidate.Id = Guid.NewGuid();
                candidate.CreatedUtc = now;
                candidate.UpdatedUtc = now;
                data.BackupCodes.Add(candidate);
            }
            else
            {
                var index = data.BackupCodes.FindIndex(b => b.Id == candidate.Id);
                if (index < 0)
                {
                    LastError = "This backup codes entry no longer exists.";
                    return false;
                }

                candidate.CreatedUtc = data.BackupCodes[index].CreatedUtc;
                candidate.UpdatedUtc = now;
                data.BackupCodes[index] = candidate;
            }

            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            data.BackupCodes.Clear();
            data.BackupCodes.AddRange(snapshot);
            LastError = "The vault could not be saved: " + ex.Message;
            return false;
        }

        ResetActivity();
        Shell.Reload();
        Toast(isNew ? "Backup codes saved" : "Backup codes updated", ToastKind.Success);
        return true;
    }

    public async Task<bool> DeleteBackupCodesAsync(Guid id)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            return false;
        }

        var snapshot = data.BackupCodes.Select(b => b.Clone()).ToList();
        var removed = data.BackupCodes.RemoveAll(b => b.Id == id) > 0;
        if (!removed)
        {
            return false;
        }

        try
        {
            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            data.BackupCodes.Clear();
            data.BackupCodes.AddRange(snapshot);
            LastError = "The vault could not be saved: " + ex.Message;
            Toast(LastError, ToastKind.Error);
            return false;
        }

        ResetActivity();
        Shell.Reload();
        Toast("Backup codes deleted", ToastKind.Success);
        return true;
    }

    /// <summary>Removes one used backup code from an entry and saves immediately. No confirmation dialog.</summary>
    public async Task<bool> RemoveBackupCodeAsync(Guid entryId, string code)
    {
        LastError = string.Empty;
        var data = Vault.Data;
        if (data is null)
        {
            LastError = "The vault is locked.";
            return false;
        }

        var entry = data.BackupCodes.FirstOrDefault(b => b.Id == entryId);
        if (entry is null || string.IsNullOrEmpty(code))
        {
            return false;
        }

        var snapshot = new List<string>(entry.Codes);
        var previousUpdated = entry.UpdatedUtc;
        if (!entry.Codes.Remove(code))
        {
            return false;
        }

        entry.UpdatedUtc = DateTimeOffset.UtcNow;
        try
        {
            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            entry.Codes.Clear();
            entry.Codes.AddRange(snapshot);
            entry.UpdatedUtc = previousUpdated;
            LastError = "The vault could not be saved: " + ex.Message;
            Toast(LastError, ToastKind.Error);
            return false;
        }

        ResetActivity();
        Shell.Reload();
        Toast("Backup code removed", ToastKind.Success);
        return true;
    }

    public async Task<(int Imported, string Error)> ImportAsync(IReadOnlyList<AuthEntry> accounts, IReadOnlyList<PasswordEntry> passwords,
        IReadOnlyList<RecoveryEntry> recovery, IReadOnlyList<BackupCodeEntry> backupCodes)
    {
        var data = Vault.Data;
        if (data is null)
        {
            return (0, "The vault is locked.");
        }

        var accountsSnapshot = data.Authenticators.Select(a => a.Clone()).ToList();
        var passwordsSnapshot = data.Passwords.Select(p => p.Clone()).ToList();
        var recoverySnapshot = data.RecoveryEntries.Select(r => r.Clone()).ToList();
        var backupCodesSnapshot = data.BackupCodes.Select(b => b.Clone()).ToList();
        var added = 0;
        try
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var source in accounts)
            {
                var entry = source.Clone(newId: true);
                AuthEntryValidator.Normalize(entry);
                if (!AuthEntryValidator.TryValidate(entry, out var error))
                {
                    throw new ArgumentException(error);
                }

                entry.CreatedUtc = now;
                entry.UpdatedUtc = now;
                data.Authenticators.Add(entry);
                added++;
            }

            foreach (var source in passwords)
            {
                var entry = source.Clone(newId: true);
                entry.Name = (entry.Name ?? string.Empty).Trim();
                entry.Account = (entry.Account ?? string.Empty).Trim();
                entry.Icon = IconValue.Normalize(entry.Icon);
                if (entry.Account.Length == 0 || string.IsNullOrEmpty(entry.Password))
                {
                    continue;
                }

                entry.CreatedUtc = now;
                entry.UpdatedUtc = now;
                data.Passwords.Add(entry);
                added++;
            }

            foreach (var source in recovery)
            {
                var entry = source.Clone(newId: true);
                RecoveryContentService.Normalize(entry);
                if (!RecoveryContentService.TryValidate(entry, out var error))
                {
                    throw new ArgumentException("Recovery: " + error);
                }

                entry.CreatedUtc = now;
                entry.UpdatedUtc = now;
                data.RecoveryEntries.Add(entry);
                added++;
            }

            foreach (var source in backupCodes)
            {
                var entry = source.Clone(newId: true);
                BackupCodeService.Normalize(entry);
                if (entry.Codes.Count == 0)
                {
                    // A set with no remaining codes cannot be saved; skip it like empty passwords.
                    continue;
                }

                if (!BackupCodeService.TryValidate(entry, out var error))
                {
                    throw new ArgumentException("Backup codes: " + error);
                }

                entry.CreatedUtc = now;
                entry.UpdatedUtc = now;
                data.BackupCodes.Add(entry);
                added++;
            }

            if (added == 0)
            {
                return (0, "Select at least one item to import.");
            }

            await Vault.SaveAsync(data);
        }
        catch (Exception ex) when (ex is ArgumentException || IsStorageError(ex))
        {
            data.Authenticators.Clear();
            data.Authenticators.AddRange(accountsSnapshot);
            data.Passwords.Clear();
            data.Passwords.AddRange(passwordsSnapshot);
            data.RecoveryEntries.Clear();
            data.RecoveryEntries.AddRange(recoverySnapshot);
            data.BackupCodes.Clear();
            data.BackupCodes.AddRange(backupCodesSnapshot);
            return (0, "The import could not be saved: " + ex.Message);
        }

        ResetActivity();
        Shell.Reload();
        Toast(added == 1 ? "Imported 1 item" : $"Imported {added} items", ToastKind.Success);
        return (added, string.Empty);
    }

    public void SaveSettings() => _settingsService.Save(Settings);

    // ------------------------------- Password-field prompts -------------------------------
    /// <summary>Re-evaluates the OS-wide password prompt after unlock, settings changes or excluded-app edits.</summary>
    public void RefreshPasswordPrompts() => _passwordPrompts?.Refresh();

    /// <summary>Adds an app (process name or path) to the excluded list so its password fields never prompt.</summary>
    public void ExcludePasswordPromptApp(string processName)
    {
        var name = SettingsService.NormalizePromptAppName(processName);
        if (name.Length == 0)
        {
            return;
        }

        var list = Settings.IgnoredPromptApps;
        if (list.Any(a => string.Equals(SettingsService.NormalizePromptAppName(a), name, StringComparison.Ordinal)))
        {
            return;
        }

        if (list.Count >= SettingsService.MaxIgnoredPromptApps)
        {
            Toast($"You can exclude up to {SettingsService.MaxIgnoredPromptApps} apps. Remove one in Settings first.", ToastKind.Error);
            return;
        }

        list.Add(name);
        SaveSettings();
        Shell.Settings.RefreshIgnoredPromptApps();
        _passwordPrompts?.Refresh();
        Toast($"Password prompts are off for {name}", ToastKind.Success);
    }

    // ------------------------------- Updates -------------------------------
    private void OnUpdateTimerTick(object? sender, EventArgs e)
    {
        // First tick runs shortly after startup; later checks run every six hours.
        if (_updateTimer.Interval < TimeSpan.FromHours(1))
        {
            _updateTimer.Interval = TimeSpan.FromHours(6);
        }

        if (Settings.AutoUpdateEnabled)
        {
            _ = AutoCheckUpdatesAsync();
        }
    }

    private async Task AutoCheckUpdatesAsync()
    {
        if (IsQuitting || !Settings.AutoUpdateEnabled || Updates.IsBusy || Updates.HasReadyUpdate)
        {
            return;
        }

        try
        {
            await CheckForUpdatesAsync(manual: false);
        }
        catch
        {
            // Automatic checks never interrupt the user.
        }
    }

    /// <summary>Checks GitHub for the latest release and downloads it when newer. Manual checks always report a result.</summary>
    public async Task CheckForUpdatesAsync(bool manual)
    {
        if (IsQuitting)
        {
            return;
        }

        if (Updates.HasReadyUpdate)
        {
            if (manual)
            {
                ToastReadyUpdate(ToastKind.Success);
            }

            return;
        }

        if (Updates.IsBusy)
        {
            return;
        }

        bool ready;
        try
        {
            ready = await Updates.CheckAsync(manual);
        }
        catch (Exception ex)
        {
            Updates.ReportInstallError("Could not check for updates: " + ex.Message);
            ready = false;
        }

        if (IsQuitting)
        {
            return;
        }

        if (ready)
        {
            if (manual)
            {
                ToastReadyUpdate(ToastKind.Success);
            }
            else if (MainWindow is { IsVisible: true })
            {
                Toast($"Update v{Updates.AvailableVersion} is ready. Open Settings to install it.", ToastKind.Info);
            }
            else
            {
                ToastReadyUpdate(ToastKind.Info);
            }

            return;
        }

        if (!manual)
        {
            return;
        }

        if (Updates.State == UpdateState.UpToDate)
        {
            Toast("You're up to date", ToastKind.Success);
        }
        else if (Updates.State == UpdateState.Error)
        {
            Toast(Updates.StatusText, ToastKind.Error);
        }
    }

    private void ToastReadyUpdate(ToastKind kind) =>
        Toast($"Update v{Updates.AvailableVersion} is ready to install.", kind);

    /// <summary>Called when the "Automatic updates" switch changes; enabling runs a check right away.</summary>
    public void OnAutoUpdateEnabledChanged(bool enabled)
    {
        if (enabled && !IsQuitting && !Updates.IsBusy && !Updates.HasReadyUpdate)
        {
            _ = AutoCheckUpdatesAsync();
        }
    }

    /// <summary>
    /// Launches the downloaded, SHA-256 verified installer silently and quits so it can replace the program files.
    /// The installer reopens the app (normal or minimized) and leaves the encrypted vault and settings untouched.
    /// </summary>
    public void InstallUpdateAndRestart()
    {
        if (IsQuitting)
        {
            return;
        }

        var installer = Updates.ReadyInstallerPath;
        if (Updates.State != UpdateState.Ready || string.IsNullOrEmpty(installer) || !File.Exists(installer))
        {
            Updates.ReportInstallError("The update file is missing. Check for updates again.");
            Toast(Updates.StatusText, ToastKind.Error);
            return;
        }

        if (AppIdentity.IsTestBuild &&
            !string.Equals(Environment.GetEnvironmentVariable("XUTHENTICATOR_ALLOW_TEST_UPDATE"), "1", StringComparison.Ordinal))
        {
            Updates.ReportInstallError("Installing updates is disabled in the test build.");
            Toast(Updates.StatusText, ToastKind.Error);
            return;
        }

        var relaunch = MainWindow is { IsVisible: true } ? "normal" : "minimized";
        var arguments = $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH={relaunch}";
        try
        {
            var startInfo = new ProcessStartInfo(installer, arguments)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(installer) ?? string.Empty,
            };
            var process = Process.Start(startInfo);
            if (process is null)
            {
                Updates.ReportInstallError("The update could not be started.");
                Toast(Updates.StatusText, ToastKind.Error);
                return;
            }

            process.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Updates.ReportInstallError("The update could not be started: " + ex.Message);
            Toast(Updates.StatusText, ToastKind.Error);
            return;
        }

        Updates.MarkInstalling();
        Quit();
    }

    // ------------------------------- Clipboard / toasts -------------------------------
    public void CopySecret(string? text, string successMessage = "Copied to clipboard")
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        if (!Clipboard.Copy(text, sensitive: true))
        {
            Toast("The clipboard is busy. Try again.", ToastKind.Error);
            return;
        }

        var seconds = Clipboard.ClearAfterSeconds;
        Toast(seconds > 0 ? $"{successMessage} · clears in {seconds}s" : successMessage, ToastKind.Success);
    }

    public void Toast(string message, ToastKind kind = ToastKind.Info)
    {
        if (string.IsNullOrEmpty(message))
        {
            return;
        }

        if (MainWindow is { IsVisible: true })
        {
            MainWindow.ShowToast(message, kind);
        }
        else
        {
            Tray?.ShowBalloon(message, kind);
        }
    }

    // ------------------------------- Dialogs -------------------------------
    public void OpenAuthEditor(AuthEntry? existing) => ShowDialog(new AuthEditorWindow(this, existing));

    public void OpenPasswordEditor(PasswordEntry? existing) => ShowDialog(new PasswordEditorWindow(this, existing));

    public void OpenRecoveryEditor(RecoveryEntry? existing) => ShowDialog(new RecoveryEditorWindow(this, existing));

    public void OpenBackupCodeEditor(BackupCodeEntry? existing) => ShowDialog(new BackupCodeEditorWindow(this, existing));

    public void OpenQrWindow(AuthEntry entry) => ShowDialog(new QrWindow(this, entry));

    public void OpenImportWindow(bool backupMode = false) => ShowDialog(new ImportWindow(this, backupMode));

    public void OpenChangePassword() => ShowDialog(new ChangePasswordWindow(this));

    public async Task ConfirmDeleteAuthAsync(AuthEntry entry)
    {
        var confirmed = DeleteConfirmWindow.Ask(GetDialogOwner(), "Delete authenticator");
        if (confirmed)
        {
            await DeleteAuthAsync(entry.Id);
        }
    }

    public async Task ConfirmDeletePasswordAsync(PasswordEntry entry)
    {
        var confirmed = DeleteConfirmWindow.Ask(GetDialogOwner(), "Delete password");
        if (confirmed)
        {
            await DeletePasswordAsync(entry.Id);
        }
    }

    public async Task ConfirmDeleteRecoveryAsync(RecoveryEntry entry)
    {
        var confirmed = DeleteConfirmWindow.Ask(GetDialogOwner(), "Delete recovery entry");
        if (confirmed)
        {
            await DeleteRecoveryAsync(entry.Id);
        }
    }

    public async Task ConfirmDeleteBackupCodesAsync(BackupCodeEntry entry)
    {
        var confirmed = DeleteConfirmWindow.Ask(GetDialogOwner(), "Delete backup codes");
        if (confirmed)
        {
            await DeleteBackupCodesAsync(entry.Id);
        }
    }

    /// <summary>Asks for a backup password and writes an encrypted .xbackup file. Returns the saved path or null.</summary>
    public string? ExportEncryptedBackup()
    {
        var data = Vault.Data;
        if (data is null)
        {
            return null;
        }

        var save = new SaveFileDialog
        {
            Title = "Save encrypted backup",
            Filter = "Xuthenticator encrypted backup (*.xbackup)|*.xbackup",
            FileName = $"Xuthenticator-Backup-{DateTime.Now:yyyyMMdd}.xbackup",
            DefaultExt = ".xbackup",
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (save.ShowDialog(GetDialogOwner()) != true)
        {
            return null;
        }

        var path = save.FileName;
        var prompt = new PasswordPromptWindow(this, new PasswordPromptOptions
        {
            Title = "Encrypt backup",
            Description = "Choose a password to encrypt this backup of all accounts, passwords, recovery entries and backup codes. You will need it to restore the file, and it cannot be recovered.",
            FieldLabel = "Backup password",
            SubmitLabel = "Create backup",
            RequireConfirm = true,
            EnforcePolicy = true,
            ShowStrength = true,
            OnSubmit = async password =>
            {
                try
                {
                    await Task.Run(() => VaultService.ExportBackupAsync(path, password, data));
                    return null;
                }
                catch (ArgumentException ex)
                {
                    return ex.Message;
                }
                catch (Exception ex) when (IsStorageError(ex))
                {
                    return "The backup could not be saved: " + ex.Message;
                }
            },
        });

        if (prompt.ShowDialog() != true)
        {
            return null;
        }

        Toast("Encrypted backup created", ToastKind.Success);
        return path;
    }

    public void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Toast("Could not open the folder: " + ex.Message, ToastKind.Error);
        }
    }

    public void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Toast("Could not open the link: " + ex.Message, ToastKind.Error);
        }
    }

    private static bool IsStorageError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidOperationException or CryptographicException or NotSupportedException;

    // ------------------------------- Cursor tracking -------------------------------
    private readonly struct CursorPoint(int x, int y) : IEquatable<CursorPoint>
    {
        private readonly int _x = x;
        private readonly int _y = y;

        public bool Equals(CursorPoint other) => _x == other._x && _y == other._y;

        public override bool Equals(object? obj) => obj is CursorPoint other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_x, _y);

        public static bool operator ==(CursorPoint left, CursorPoint right) => left.Equals(right);

        public static bool operator !=(CursorPoint left, CursorPoint right) => !left.Equals(right);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    private static CursorPoint GetCursorPoint() =>
        GetCursorPos(out var point) ? new CursorPoint(point.X, point.Y) : default;
}
