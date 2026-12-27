using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using Xuthenticator.App.ViewModels;
using Xuthenticator.App.Views;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Services;

namespace Xuthenticator.App.Services;

/// <summary>Physical-pixel rectangle, as reported by UI Automation and used by Win32 window placement.</summary>
public readonly record struct PixelBounds(int X, int Y, int Width, int Height);

/// <summary>Non-secret snapshot of a second editable field (account / username / email) next to the password field.</summary>
internal sealed record PromptFieldInfo(string Name, string AutomationId, string ClassName, IntPtr Handle, PixelBounds Bounds);

/// <summary>Verified non-secret snapshot of a focused password field in another process.</summary>
internal sealed record PasswordPromptTarget(
    IntPtr WindowHandle,
    int ProcessId,
    string ProcessName,
    string WindowTitle,
    string FieldName,
    string FieldAutomationId,
    string FieldClassName,
    IntPtr FieldHandle,
    PixelBounds Bounds,
    PromptFieldInfo? AccountField = null);

/// <summary>
/// Optional OS-wide password-field prompt. While the feature is enabled it listens for Windows UI Automation focus
/// changes, verifies with a fresh UI Automation query that the focused element really is a password field (and not
/// in this process or an excluded app), and:
/// - while the vault is locked, shows a small floating master-password window next to the field; unlocking arms
///   password prompts for 30 seconds only (the main window stays closed);
/// - while the vault is unlocked, shows a compact non-activating card with matching saved logins.
/// Filling sends keystrokes with SendInput only: no keyboard hook, no process injection, no clipboard use and no
/// keystroke logging. Chromium/Edge can delay or drop focus events, so events are debounced and a low-frequency
/// poll re-verifies the current focused element.
/// </summary>
public sealed class PasswordFieldPromptService : IDisposable
{
    private const int DebounceMilliseconds = 140;
    private const int PollMilliseconds = 500;

    private static readonly string[] AccountExcludeKeywords =
    [
        "search", "filter", "captcha", "verif", "otp", "one-time", "onetime", "passcode", "promo", "coupon",
    ];

    private static readonly string[] AccountHintKeywords =
    [
        "user", "email", "login", "account", "phone", "mobile", "identifier", "username",
    ];

    private readonly AppController _app;
    private readonly Dispatcher _dispatcher;
    private readonly AutomationFocusChangedEventHandler _focusHandler;
    private readonly DispatcherTimer _debounceTimer;
    private readonly DispatcherTimer _pollTimer;
    private readonly object _uiaQueueGate = new();
    private Task _uiaQueue = Task.CompletedTask;

    private PasswordFieldPromptWindow? _window;
    private PasswordFieldUnlockWindow? _unlockWindow;
    private PasswordPromptTarget? _target;
    private PasswordPromptTarget? _suppressedTarget;
    private PasswordPromptTarget? _displayedTarget;
    private PasswordPromptTarget? _unlockTarget;
    private Guid[] _displayedIds = [];
    private bool _active;
    private bool _probeInFlight;
    private bool _probeDirty;
    private bool _filling;
    private bool _unlockInProgress;
    private bool _knownNoPasswords;
    private bool _disposed;
    private int _probeGeneration;
    private int _focusSignalPending;

    public PasswordFieldPromptService(AppController app)
    {
        _app = app;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _focusHandler = OnAutomationFocusChanged;

        _debounceTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(DebounceMilliseconds),
        };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            RequestProbe();
        };

        _pollTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(PollMilliseconds),
        };
        _pollTimer.Tick += (_, _) => RequestProbe();
    }

    public bool IsActive => _active;

    /// <summary>
    /// Re-evaluates whether prompts should be watching (setting enabled, vault exists, app not quitting) and probes
    /// immediately when already active. Safe to call after unlock, lock, settings changes and excluded-app edits.
    /// </summary>
    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        var shouldBeActive = _app.Settings.PasswordPromptsEnabled && _app.Vault.VaultExists && !_app.IsQuitting;
        if (shouldBeActive == _active)
        {
            if (_active)
            {
                RequestProbe();
            }

            return;
        }

        if (shouldBeActive)
        {
            Activate();
        }
        else
        {
            Deactivate();
        }
    }

    private void Activate()
    {
        if (_active || _disposed)
        {
            return;
        }

        _active = true;
        QueueFocusHandler(register: true);
        _pollTimer.Start();
        RequestProbe();
    }

    /// <summary>
    /// Stops watching and hides the floating windows. The field the user was last on is remembered as suppressed so
    /// a lock or temporary-unlock expiry never instantly re-prompts on the same still-focused field.
    /// </summary>
    public void Deactivate()
    {
        if (!_active)
        {
            return;
        }

        var current = _target ?? _displayedTarget ?? _unlockTarget;
        if (current is not null)
        {
            _suppressedTarget = current;
        }

        _active = false;
        _probeGeneration++;
        _probeDirty = false;
        _debounceTimer.Stop();
        _pollTimer.Stop();
        _target = null;
        _unlockTarget = null;
        HidePromptWindow();
        HideUnlockWindow();
        QueueFocusHandler(register: false);
    }

    /// <summary>
    /// Registers or unregisters the UI Automation focus-changed handler on a background thread, serialized in
    /// call order. Calling Add/RemoveAutomationFocusChangedEventHandler on the UI thread can deadlock: the UIA
    /// client waits for its event callbacks, while UIA provider callbacks for this process' own windows marshal
    /// back to the same UI thread. The polling timer keeps working even if focus events are unavailable.
    /// </summary>
    private void QueueFocusHandler(bool register)
    {
        lock (_uiaQueueGate)
        {
            _uiaQueue = _uiaQueue.ContinueWith(
                _ => UpdateFocusHandler(register),
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
        }
    }

    private void UpdateFocusHandler(bool register)
    {
        try
        {
            if (register)
            {
                Automation.AddAutomationFocusChangedEventHandler(_focusHandler);
            }
            else
            {
                Automation.RemoveAutomationFocusChangedEventHandler(_focusHandler);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or UnauthorizedAccessException)
        {
            // UI Automation focus events are unavailable; the polling timer still catches focused fields.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Deactivate();
        _disposed = true;
        _probeGeneration++;

        if (_window is not null)
        {
            var window = _window;
            _window = null;
            window.EntryChosen -= OnEntryChosen;
            window.Dismissed -= OnDismissed;
            window.ExcludeRequested -= OnExcludeRequested;
            window.Closed -= OnWindowClosed;
            try
            {
                window.Close();
            }
            catch (InvalidOperationException)
            {
                // The window is already closing.
            }
        }

        if (_unlockWindow is not null)
        {
            CloseUnlockWindowCore();
        }
    }

    // ------------------------------- UI Automation events -------------------------------
    private void OnAutomationFocusChanged(object sender, AutomationFocusChangedEventArgs e)
    {
        // This runs on a UI Automation event thread: do no work here, just coalesce and marshal to the UI thread.
        if (_disposed || !_active)
        {
            return;
        }

        if (Interlocked.Exchange(ref _focusSignalPending, 1) != 0)
        {
            return;
        }

        try
        {
            if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            {
                Interlocked.Exchange(ref _focusSignalPending, 0);
                return;
            }

            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(OnFocusSignal));
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException)
        {
            Interlocked.Exchange(ref _focusSignalPending, 0);
        }
    }

    private void OnFocusSignal()
    {
        Interlocked.Exchange(ref _focusSignalPending, 0);
        if (_disposed || !_active)
        {
            return;
        }

        // Focus events from browsers can arrive late or out of order; debounce, then verify the live focus.
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    // ------------------------------- Probing -------------------------------
    private void RequestProbe()
    {
        if (_disposed || !_active)
        {
            return;
        }

        if (_probeInFlight)
        {
            _probeDirty = true;
            return;
        }

        StartProbe();
    }

    private void StartProbe()
    {
        _probeInFlight = true;
        var generation = ++_probeGeneration;
        var previous = _target;

        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in _app.Settings.IgnoredPromptApps)
        {
            var name = SettingsService.NormalizePromptAppName(raw);
            if (name.Length > 0)
            {
                excluded.Add(name);
            }
        }

        _ = ProbeAndApplyAsync(generation, excluded, previous);
    }

    private async Task ProbeAndApplyAsync(int generation, HashSet<string> excluded, PasswordPromptTarget? previous)
    {
        PasswordPromptTarget? target;
        try
        {
            target = await Task.Run(() => ProbeTarget(excluded, previous));
        }
        catch (Exception)
        {
            target = null;
        }

        _probeInFlight = false;
        if (_disposed)
        {
            return;
        }

        if (generation != _probeGeneration || !_active)
        {
            // Stale result (deactivated or superseded). Run a fresh probe if one was requested meanwhile.
            if (_active && _probeDirty)
            {
                _probeDirty = false;
                StartProbe();
            }

            return;
        }

        try
        {
            ApplyProbeResult(target);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            // A transient UI Automation failure must never break the app; the next poll retries.
        }

        if (_active && !_disposed && _probeDirty)
        {
            _probeDirty = false;
            StartProbe();
        }
    }

    private static PasswordPromptTarget? ProbeTarget(HashSet<string> excluded, PasswordPromptTarget? previous)
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                return null;
            }

            _ = GetWindowThreadProcessId(hwnd, out var foregroundPid);
            if (foregroundPid == 0 || foregroundPid == (uint)Environment.ProcessId)
            {
                return null;
            }

            var element = AutomationElement.FocusedElement;
            if (element is null)
            {
                return null;
            }

            var current = element.Current;
            if (!current.IsPassword || current.IsOffscreen || current.ProcessId == Environment.ProcessId)
            {
                return null;
            }

            var rect = current.BoundingRectangle;
            if (!IsValidRect(rect))
            {
                return null;
            }

            var processName = string.Empty;
            try
            {
                using var process = Process.GetProcessById((int)foregroundPid);
                processName = process.ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                processName = string.Empty;
            }

            var normalized = SettingsService.NormalizePromptAppName(processName);
            if (normalized.Length == 0 || excluded.Contains(normalized))
            {
                return null;
            }

            var bounds = new PixelBounds(
                (int)Math.Round(rect.X),
                (int)Math.Round(rect.Y),
                (int)Math.Round(rect.Width),
                (int)Math.Round(rect.Height));

            var target = new PasswordPromptTarget(
                hwnd,
                (int)foregroundPid,
                processName,
                ReadWindowTitle(hwnd),
                current.Name ?? string.Empty,
                current.AutomationId ?? string.Empty,
                current.ClassName ?? string.Empty,
                new IntPtr(current.NativeWindowHandle),
                bounds);

            PromptFieldInfo? account = null;
            if (previous is not null && IsSameField(previous, target))
            {
                if (previous.AccountField is not null)
                {
                    var old = previous.AccountField.Bounds;
                    var shifted = new PixelBounds(
                        old.X + (bounds.X - previous.Bounds.X),
                        old.Y + (bounds.Y - previous.Bounds.Y),
                        old.Width,
                        old.Height);
                    account = previous.AccountField with { Bounds = shifted };
                }
            }
            else
            {
                account = DetectAccountField(element, bounds);
            }

            return target with { AccountField = account };
        }
        catch (Exception)
        {
            // The focused element can disappear at any moment; treat any failure as "not a password field".
            return null;
        }
    }

    private static bool IsValidRect(Rect rect) =>
        !rect.IsEmpty && rect.Width >= 1 && rect.Height >= 1 &&
        !double.IsNaN(rect.X) && !double.IsNaN(rect.Y) && !double.IsNaN(rect.Width) && !double.IsNaN(rect.Height) &&
        !double.IsInfinity(rect.X) && !double.IsInfinity(rect.Y) && !double.IsInfinity(rect.Width) && !double.IsInfinity(rect.Height);

    /// <summary>
    /// Finds the editable account/username/email field that usually sits just above a password field.
    /// Detection is geometric and label-based only; nothing is read from or written to the field here.
    /// </summary>
    private static PromptFieldInfo? DetectAccountField(AutomationElement passwordElement, PixelBounds passwordBounds)
    {
        try
        {
            var walker = TreeWalker.ControlViewWalker;
            var parent = walker.GetParent(passwordElement);
            if (parent is null)
            {
                return null;
            }

            PromptFieldInfo? best = null;
            var bestScore = double.NegativeInfinity;
            var child = walker.GetFirstChild(parent);
            var guard = 0;
            while (child is not null && guard++ < 512)
            {
                try
                {
                    if (!Automation.Compare(child, passwordElement))
                    {
                        var candidate = EvaluateAccountCandidate(child, passwordBounds, out var score);
                        if (candidate is not null && score > bestScore)
                        {
                            best = candidate;
                            bestScore = score;
                        }
                    }
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
                {
                    // The element went away while enumerating; skip it.
                }

                try
                {
                    child = walker.GetNextSibling(child);
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
                {
                    break;
                }
            }

            return best;
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
        {
            return null;
        }
    }

    private static PromptFieldInfo? EvaluateAccountCandidate(AutomationElement element, PixelBounds passwordBounds, out double score)
    {
        score = double.NegativeInfinity;
        AutomationElement.AutomationElementInformation current;
        try
        {
            current = element.Current;
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
        {
            return null;
        }

        if (current.IsPassword || !current.IsEnabled || !current.IsKeyboardFocusable || current.IsOffscreen)
        {
            return null;
        }

        if (!current.ControlType.Equals(ControlType.Edit))
        {
            return null;
        }

        var rect = current.BoundingRectangle;
        if (!IsValidRect(rect))
        {
            return null;
        }

        var name = current.Name ?? string.Empty;
        var automationId = current.AutomationId ?? string.Empty;
        var helpText = current.HelpText ?? string.Empty;
        var haystack = (name + " " + automationId + " " + helpText).ToLowerInvariant();
        foreach (var keyword in AccountExcludeKeywords)
        {
            if (haystack.Contains(keyword, StringComparison.Ordinal))
            {
                return null;
            }
        }

        var gap = passwordBounds.Y - (rect.Y + rect.Height);
        if (gap < -8 || gap > Math.Max(280, passwordBounds.Height * 6))
        {
            return null;
        }

        if (rect.Width < passwordBounds.Width * 0.45 || rect.Width > passwordBounds.Width * 1.80)
        {
            return null;
        }

        var maxWidth = Math.Max(rect.Width, passwordBounds.Width);
        var passwordCenter = passwordBounds.X + passwordBounds.Width / 2.0;
        var accountCenter = rect.X + rect.Width / 2.0;
        if (Math.Abs(accountCenter - passwordCenter) > maxWidth * 0.35)
        {
            return null;
        }

        var candidateScore = -gap;
        foreach (var hint in AccountHintKeywords)
        {
            if (haystack.Contains(hint, StringComparison.Ordinal))
            {
                candidateScore += 200;
                break;
            }
        }

        if (Math.Abs(rect.Width - passwordBounds.Width) <= Math.Max(12, passwordBounds.Width * 0.1))
        {
            candidateScore += 30;
        }

        score = candidateScore;
        return new PromptFieldInfo(
            name,
            automationId,
            current.ClassName ?? string.Empty,
            new IntPtr(current.NativeWindowHandle),
            new PixelBounds(
                (int)Math.Round(rect.X),
                (int)Math.Round(rect.Y),
                (int)Math.Round(rect.Width),
                (int)Math.Round(rect.Height)));
    }

    private static string ReadWindowTitle(IntPtr hwnd)
    {
        var builder = new StringBuilder(512);
        var length = GetWindowText(hwnd, builder, builder.Capacity);
        return length > 0 ? builder.ToString().Trim() : string.Empty;
    }

    // ------------------------------- Prompt state -------------------------------
    private void RefreshKnownPasswords()
    {
        if (!_app.Vault.IsUnlocked)
        {
            return;
        }

        var data = _app.Vault.Data;
        if (data is null)
        {
            return;
        }

        _knownNoPasswords = data.Passwords.Count == 0;
    }

    private void ApplyProbeResult(PasswordPromptTarget? target)
    {
        if (_filling || _unlockInProgress || _unlockWindow is { IsVisible: true })
        {
            return;
        }

        if (target is null)
        {
            _suppressedTarget = null;
            _target = null;
            _unlockTarget = null;
            HidePromptWindow();
            return;
        }

        if (_suppressedTarget is not null)
        {
            if (IsSameField(_suppressedTarget, target))
            {
                // Stay hidden for this field until focus leaves it, even if the page scrolls or title changes.
                _target = target;
                HidePromptWindow();
                return;
            }

            _suppressedTarget = null;
        }

        if (!_app.Vault.IsUnlocked)
        {
            _target = target;
            if (_knownNoPasswords)
            {
                HidePromptWindow();
                return;
            }

            ShowUnlockWindow(target);
            return;
        }

        RefreshKnownPasswords();
        PresentUnlocked(target);
    }

    /// <summary>Shows the non-activating fill card for an unlocked vault, or hides it when there is nothing to offer.</summary>
    private void PresentUnlocked(PasswordPromptTarget target)
    {
        _target = target;
        _unlockTarget = null;

        var data = _app.Vault.Data;
        if (data is null || data.Passwords.Count == 0)
        {
            if (data is not null)
            {
                _knownNoPasswords = true;
            }

            HidePromptWindow();
            return;
        }

        _knownNoPasswords = false;

        var candidates = new List<PasswordPromptCandidate>(data.Passwords.Count);
        var byId = new Dictionary<Guid, PasswordEntry>(data.Passwords.Count);
        foreach (var entry in data.Passwords)
        {
            candidates.Add(new PasswordPromptCandidate(entry.Id, entry.Name, entry.Account));
            byId[entry.Id] = entry;
        }

        var ranked = PasswordPromptMatcher.Rank(
            candidates,
            new PasswordPromptContext(target.WindowTitle, target.ProcessName, target.FieldName, target.FieldAutomationId));
        if (ranked.Count == 0)
        {
            HidePromptWindow();
            return;
        }

        var ids = new Guid[ranked.Count];
        var items = new List<PasswordFieldPromptItem>(ranked.Count);
        for (var i = 0; i < ranked.Count; i++)
        {
            var candidate = ranked[i];
            ids[i] = candidate.Id;
            if (byId.TryGetValue(candidate.Id, out var entry))
            {
                items.Add(new PasswordFieldPromptItem(entry.Id, entry.Name, entry.Account, entry.Icon));
            }
        }

        if (items.Count == 0)
        {
            HidePromptWindow();
            return;
        }

        var sameFieldShown = _window is { IsVisible: true } &&
            _displayedTarget is not null &&
            IsSameField(_displayedTarget, target);
        var sameItems = sameFieldShown && _displayedIds.AsSpan().SequenceEqual(ids);
        if (sameFieldShown && sameItems)
        {
            var previous = _displayedTarget!;
            _displayedTarget = target;
            if (!string.Equals(previous.WindowTitle, target.WindowTitle, StringComparison.Ordinal) ||
                !string.Equals(previous.ProcessName, target.ProcessName, StringComparison.Ordinal))
            {
                _window!.Present(target.WindowTitle, target.ProcessName, items, target.Bounds);
            }
            else if (previous.Bounds != target.Bounds)
            {
                _window!.Reposition(target.Bounds);
            }

            return;
        }

        var window = EnsureWindow();
        _displayedTarget = target;
        _displayedIds = ids;
        window.Present(target.WindowTitle, target.ProcessName, items, target.Bounds);
    }

    private static bool IsSameField(PasswordPromptTarget a, PasswordPromptTarget b)
    {
        if (a.WindowHandle != b.WindowHandle || a.ProcessId != b.ProcessId)
        {
            return false;
        }

        var hasIdentity = a.FieldAutomationId.Length > 0 || a.FieldName.Length > 0 ||
            b.FieldAutomationId.Length > 0 || b.FieldName.Length > 0;
        if (hasIdentity)
        {
            return string.Equals(a.FieldAutomationId, b.FieldAutomationId, StringComparison.Ordinal) &&
                string.Equals(a.FieldName, b.FieldName, StringComparison.Ordinal);
        }

        return Math.Abs(a.Bounds.X - b.Bounds.X) <= 24 &&
            Math.Abs(a.Bounds.Y - b.Bounds.Y) <= 24 &&
            Math.Abs(a.Bounds.Width - b.Bounds.Width) <= 24 &&
            Math.Abs(a.Bounds.Height - b.Bounds.Height) <= 24;
    }

    private PasswordFieldPromptWindow EnsureWindow()
    {
        if (_window is null)
        {
            var window = new PasswordFieldPromptWindow();
            window.EntryChosen += OnEntryChosen;
            window.Dismissed += OnDismissed;
            window.ExcludeRequested += OnExcludeRequested;
            window.Closed += OnWindowClosed;
            _window = window;
        }

        return _window;
    }

    private void HidePromptWindow()
    {
        _displayedTarget = null;
        _displayedIds = [];
        _window?.HidePrompt();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (ReferenceEquals(sender, _window))
        {
            _window = null;
            _displayedTarget = null;
            _displayedIds = [];
        }
    }

    // ------------------------------- Floating unlock window -------------------------------
    private PasswordFieldUnlockWindow EnsureUnlockWindow()
    {
        if (_unlockWindow is null)
        {
            var window = new PasswordFieldUnlockWindow();
            window.SubmitHandler = OnUnlockSubmittedAsync;
            window.Dismissed += OnUnlockDismissed;
            window.Closed += OnUnlockWindowClosed;
            _unlockWindow = window;
        }

        return _unlockWindow;
    }

    private void ShowUnlockWindow(PasswordPromptTarget target)
    {
        HidePromptWindow();
        var window = EnsureUnlockWindow();
        _unlockTarget = target;
        window.Present(target.WindowTitle, target.ProcessName, target.Bounds);
    }

    private void HideUnlockWindow()
    {
        if (_unlockWindow is not null)
        {
            _unlockWindow.ClearAndHide();
        }
    }

    private void CloseUnlockWindowCore()
    {
        var unlock = _unlockWindow;
        if (unlock is null)
        {
            return;
        }

        _unlockWindow = null;
        unlock.SubmitHandler = null;
        unlock.Dismissed -= OnUnlockDismissed;
        unlock.Closed -= OnUnlockWindowClosed;
        try
        {
            unlock.Close();
        }
        catch (InvalidOperationException)
        {
            // The window is already closing.
        }
    }

    private void OnUnlockDismissed()
    {
        if (_disposed)
        {
            return;
        }

        var target = _unlockTarget ?? _target;
        if (target is not null)
        {
            _suppressedTarget = target;
        }

        _unlockTarget = null;
        _target = null;
        HideUnlockWindow();
        RequestProbe();
    }

    private void OnUnlockWindowClosed(object? sender, EventArgs e)
    {
        if (ReferenceEquals(sender, _unlockWindow))
        {
            _unlockWindow = null;
        }
    }

    private async Task<string?> OnUnlockSubmittedAsync(string password)
    {
        if (_disposed || !_active || _unlockInProgress)
        {
            return "The vault cannot be unlocked right now.";
        }

        var target = _unlockTarget ?? _target;
        if (target is null)
        {
            return "Click the password field again and try once more.";
        }

        _unlockInProgress = true;
        try
        {
            var error = await _app.UnlockTemporarilyAsync(password);
            if (!string.IsNullOrEmpty(error))
            {
                return error;
            }

            if (_disposed || !_active)
            {
                HideUnlockWindow();
                return null;
            }

            // Get the floating window out of the way before returning focus to the other app.
            HideUnlockWindow();
            _unlockTarget = null;
            _suppressedTarget = null;

            try
            {
                await Task.Run(() => SyntheticInput.RestoreFocus(target));
            }
            catch (Exception)
            {
                // Focus restoration is best-effort; the fill step re-verifies focus before typing.
            }

            if (_disposed || !_active)
            {
                return null;
            }

            // Discard any probe that started while the unlock window was in front and present the fill card now.
            _probeGeneration++;
            _probeDirty = false;
            RefreshKnownPasswords();
            PresentUnlocked(target);
            RequestProbe();
            return null;
        }
        finally
        {
            _unlockInProgress = false;
        }
    }

    // ------------------------------- User actions -------------------------------
    private void OnDismissed()
    {
        if (_target is not null)
        {
            _suppressedTarget = _target;
        }

        _target = null;
        HidePromptWindow();
    }

    private void OnExcludeRequested()
    {
        var target = _target;
        if (target is null)
        {
            return;
        }

        _suppressedTarget = target;
        _target = null;
        HidePromptWindow();
        _app.ExcludePasswordPromptApp(target.ProcessName);
    }

    private async void OnEntryChosen(PasswordFieldPromptItem item, bool passwordOnly)
    {
        if (_disposed || !_active || _filling)
        {
            return;
        }

        var target = _target;
        var data = _app.Vault.Data;
        if (target is null || data is null)
        {
            return;
        }

        var entry = data.Passwords.FirstOrDefault(p => p.Id == item.Id);
        if (entry is null || string.IsNullOrEmpty(entry.Password))
        {
            _window?.ShowError("This saved password is no longer available.");
            return;
        }

        _filling = true;
        _window?.SetBusy(true);
        var password = entry.Password;
        var account = !passwordOnly && !string.IsNullOrWhiteSpace(entry.Account) && target.AccountField is not null
            ? entry.Account
            : null;
        var ok = false;
        var error = "Could not fill the password. Click the field and try again.";
        try
        {
            (ok, error) = await Task.Run(() => SyntheticInput.TryFill(target, password, account));
        }
        catch (Exception)
        {
            ok = false;
        }
        finally
        {
            _filling = false;
        }

        if (_disposed || !_active)
        {
            return;
        }

        if (ok)
        {
            // Keep the card hidden for this field until focus moves elsewhere, so it never nags after a fill.
            _suppressedTarget = target;
            _target = null;
            HidePromptWindow();
            return;
        }

        _window?.SetBusy(false);
        _window?.ShowError(string.IsNullOrWhiteSpace(error)
            ? "Could not fill the password. Click the field and try again."
            : error);
    }

    // ------------------------------- Win32 -------------------------------
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);
}
