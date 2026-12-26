using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Threading;
using Xuthenticator.App.ViewModels;
using Xuthenticator.App.Views;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Services;

namespace Xuthenticator.App.Services;

/// <summary>Physical-pixel rectangle, as reported by UI Automation and used by Win32 window placement.</summary>
public readonly record struct PixelBounds(int X, int Y, int Width, int Height);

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
    PixelBounds Bounds);

/// <summary>
/// Optional OS-wide password-field prompt. While the vault is unlocked and the feature is enabled, it listens
/// for Windows UI Automation focus changes, verifies with a fresh UI Automation query that the focused element
/// really is a password field (and not in this process or an excluded app), and shows a compact non-activating
/// card with matching saved logins. Filling sends keystrokes with SendInput only: no keyboard hook, no process
/// injection, no clipboard use and no keystroke logging.
/// Chromium/Edge can delay or drop focus events, so events are debounced and a low-frequency poll re-verifies
/// the current focused element while active.
/// </summary>
public sealed class PasswordFieldPromptService : IDisposable
{
    private const int DebounceMilliseconds = 140;
    private const int PollMilliseconds = 500;

    private readonly AppController _app;
    private readonly Dispatcher _dispatcher;
    private readonly AutomationFocusChangedEventHandler _focusHandler;
    private readonly DispatcherTimer _debounceTimer;
    private readonly DispatcherTimer _pollTimer;
    private readonly object _uiaQueueGate = new();
    private Task _uiaQueue = Task.CompletedTask;

    private PasswordFieldPromptWindow? _window;
    private PasswordPromptTarget? _target;
    private PasswordPromptTarget? _suppressedTarget;
    private PasswordPromptTarget? _displayedTarget;
    private Guid[] _displayedIds = [];
    private bool _active;
    private bool _probeInFlight;
    private bool _probeDirty;
    private bool _filling;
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
    /// Re-evaluates whether prompts should be active (vault unlocked and setting enabled) and probes immediately
    /// when already active. Safe to call after unlock, settings changes and excluded-app edits.
    /// </summary>
    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        var shouldBeActive = _app.IsUnlocked && _app.Settings.PasswordPromptsEnabled;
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
        _suppressedTarget = null;
        QueueFocusHandler(register: true);
        _pollTimer.Start();
        RequestProbe();
    }

    /// <summary>Stops watching and hides the card (called when locking, disabling the setting or quitting).</summary>
    public void Deactivate()
    {
        if (!_active)
        {
            return;
        }

        _active = false;
        _probeGeneration++;
        _probeDirty = false;
        _debounceTimer.Stop();
        _pollTimer.Stop();
        _target = null;
        _suppressedTarget = null;
        HidePromptWindow();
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

        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in _app.Settings.IgnoredPromptApps)
        {
            var name = SettingsService.NormalizePromptAppName(raw);
            if (name.Length > 0)
            {
                excluded.Add(name);
            }
        }

        _ = ProbeAndApplyAsync(generation, excluded);
    }

    private async Task ProbeAndApplyAsync(int generation, HashSet<string> excluded)
    {
        PasswordPromptTarget? target;
        try
        {
            target = await Task.Run(() => ProbeTarget(excluded));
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

    private static PasswordPromptTarget? ProbeTarget(HashSet<string> excluded)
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
            if (rect.IsEmpty || rect.Width < 1 || rect.Height < 1 ||
                double.IsNaN(rect.X) || double.IsNaN(rect.Y) || double.IsNaN(rect.Width) || double.IsNaN(rect.Height) ||
                double.IsInfinity(rect.X) || double.IsInfinity(rect.Y) || double.IsInfinity(rect.Width) || double.IsInfinity(rect.Height))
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

            return new PasswordPromptTarget(
                hwnd,
                (int)foregroundPid,
                processName,
                ReadWindowTitle(hwnd),
                current.Name ?? string.Empty,
                current.AutomationId ?? string.Empty,
                current.ClassName ?? string.Empty,
                new IntPtr(current.NativeWindowHandle),
                bounds);
        }
        catch (Exception)
        {
            // The focused element can disappear at any moment; treat any failure as "not a password field".
            return null;
        }
    }

    private static string ReadWindowTitle(IntPtr hwnd)
    {
        var builder = new StringBuilder(512);
        var length = GetWindowText(hwnd, builder, builder.Capacity);
        return length > 0 ? builder.ToString().Trim() : string.Empty;
    }

    // ------------------------------- Prompt state -------------------------------
    private void ApplyProbeResult(PasswordPromptTarget? target)
    {
        if (_filling)
        {
            return;
        }

        if (target is null)
        {
            _suppressedTarget = null;
            _target = null;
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

        var data = _app.Vault.Data;
        if (data is null || data.Passwords.Count == 0)
        {
            _target = target;
            HidePromptWindow();
            return;
        }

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
            _target = target;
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
            _target = target;
            HidePromptWindow();
            return;
        }

        _target = target;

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

    private async void OnEntryChosen(PasswordFieldPromptItem item)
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
        var ok = false;
        var error = "Could not fill the password. Click the field and try again.";
        try
        {
            (ok, error) = await Task.Run(() => SyntheticInput.TryFill(target, password));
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
