using System.IO;
using System.Security;
using System.Windows;
using Microsoft.Win32;

namespace Xuthenticator.App.Services;

/// <summary>
/// Applies the Dark / Light / System theme by swapping the palette ResourceDictionary.
/// Every control uses DynamicResource brushes, so all open windows update immediately.
/// </summary>
public sealed class ThemeService : IDisposable
{
    public const string Dark = "dark";
    public const string Light = "light";
    public const string System = "system";

    private bool _initialized;
    private bool _disposed;

    public string Mode { get; private set; } = Dark;

    /// <summary>True when the effective palette is light (either chose Light, or System resolves to light).</summary>
    public bool IsLightEffective { get; private set; }

    public event Action? ThemeChanged;

    public void Initialize(string mode)
    {
        Mode = Normalize(mode);
        if (!_initialized)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _initialized = true;
        }

        Apply();
    }

    public void SetMode(string mode)
    {
        Mode = Normalize(mode);
        Apply();
    }

    public static string Normalize(string? mode) => (mode ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        Light => Light,
        System => System,
        _ => Dark,
    };

    public static bool IsWindowsLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value != 0;
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            // Treat unknown as dark, matching Windows defaults.
        }

        return false;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (Mode != System)
        {
            return;
        }

        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
        {
            Application.Current?.Dispatcher.BeginInvoke(new Action(Apply));
        }
    }

    private void Apply()
    {
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var light = Mode == Light || (Mode == System && IsWindowsLightTheme());
        var source = new Uri(light ? "Theme/Light.xaml" : "Theme/Dark.xaml", UriKind.Relative);
        var dictionaries = app.Resources.MergedDictionaries;
        var replacement = new ResourceDictionary { Source = source };

        var index = -1;
        for (var i = 0; i < dictionaries.Count; i++)
        {
            var current = dictionaries[i].Source?.OriginalString ?? string.Empty;
            if (current.EndsWith("Dark.xaml", StringComparison.OrdinalIgnoreCase) ||
                current.EndsWith("Light.xaml", StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }

        if (index >= 0)
        {
            dictionaries[index] = replacement;
        }
        else
        {
            dictionaries.Insert(0, replacement);
        }

        IsLightEffective = light;
        ThemeChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_initialized)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }
    }
}
