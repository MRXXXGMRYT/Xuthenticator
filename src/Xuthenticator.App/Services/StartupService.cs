using System.IO;
using Microsoft.Win32;

namespace Xuthenticator.App.Services;

/// <summary>
/// Manages the per-user "launch at sign-in" entry:
/// HKCU\Software\Microsoft\Windows\CurrentVersion\Run\{AppIdentity.StartupValueName} (Xuthenticator or XuthenticatorTest).
/// The app starts with --minimized so it appears only in the system tray. No administrator rights are needed.
/// </summary>
public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = AppIdentity.StartupValueName;

    private readonly string _executablePath;

    public StartupService(string? executablePath = null)
    {
        _executablePath = executablePath ?? Environment.ProcessPath ?? throw new InvalidOperationException("Cannot resolve the executable path.");
    }

    public string ExecutablePath => _executablePath;

    public string Command => $"\"{_executablePath}\" --minimized";

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
                        ?? throw new InvalidOperationException("The Windows startup registry key could not be opened.");
        if (enabled)
        {
            key.SetValue(ValueName, Command, RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
