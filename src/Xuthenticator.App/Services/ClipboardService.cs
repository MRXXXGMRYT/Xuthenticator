using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Xuthenticator.App.Services;

/// <summary>
/// Copies values to the Windows clipboard and clears copied secrets again after a delay,
/// but only if the clipboard still contains exactly what Xuthenticator put there.
/// </summary>
public sealed class ClipboardService
{
    private readonly DispatcherTimer _timer;
    private string? _trackedSecret;
    private DateTime _clearAtUtc;

    public ClipboardService()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => CheckExpiry();
    }

    /// <summary>Seconds before copied secrets are cleared. 0 disables automatic clearing.</summary>
    public int ClearAfterSeconds { get; set; } = 30;

    /// <summary>Raised on the UI thread after a tracked secret was cleared from the clipboard.</summary>
    public event Action? SecretCleared;

    public bool Copy(string? text, bool sensitive = true)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var copied = false;
        for (var attempt = 0; attempt < 6 && !copied; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                copied = true;
            }
            catch (Exception ex) when (ex is COMException or ExternalException)
            {
                // Another process is using the clipboard; retry briefly.
                Thread.Sleep(40);
            }
        }

        if (!copied)
        {
            return false;
        }

        if (sensitive)
        {
            Track(text);
        }

        return true;
    }

    private void Track(string secret)
    {
        var seconds = ClearAfterSeconds;
        if (seconds <= 0)
        {
            _trackedSecret = null;
            _timer.Stop();
            return;
        }

        _trackedSecret = secret;
        _clearAtUtc = DateTime.UtcNow.AddSeconds(seconds);
        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    private void CheckExpiry()
    {
        if (_trackedSecret is null)
        {
            _timer.Stop();
            return;
        }

        if (DateTime.UtcNow >= _clearAtUtc)
        {
            ClearIfOwned(raiseEvent: true);
        }
    }

    /// <summary>Clears the clipboard immediately when it still holds the last copied secret.</summary>
    public void ClearIfOwned(bool raiseEvent = false)
    {
        var secret = _trackedSecret;
        _trackedSecret = null;
        _timer.Stop();
        if (secret is null)
        {
            return;
        }

        var cleared = false;
        try
        {
            if (Clipboard.ContainsText() && string.Equals(Clipboard.GetText(), secret, StringComparison.Ordinal))
            {
                Clipboard.Clear();
                cleared = true;
            }
        }
        catch (Exception ex) when (ex is COMException or ExternalException)
        {
            // Clipboard is busy; nothing else we can safely do.
        }

        if (cleared && raiseEvent)
        {
            SecretCleared?.Invoke();
        }
    }
}
