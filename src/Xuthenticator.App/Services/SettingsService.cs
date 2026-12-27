using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Xuthenticator.App.Services;

/// <summary>
/// Non-secret preferences. Secrets never live here; they exist only inside the encrypted vault.
/// </summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "dark";

    /// <summary>Minutes of inactivity before locking. 0 disables auto-lock.</summary>
    public int AutoLockMinutes { get; set; } = 5;

    /// <summary>Seconds before copied secrets are removed from the clipboard. 0 disables auto-clear.</summary>
    public int ClearClipboardSeconds { get; set; } = 30;

    /// <summary>Keep running in the tray when the main window is closed.</summary>
    public bool MinimizeToTray { get; set; } = true;

    public bool TrayHintShown { get; set; }

    /// <summary>Show optional master-password hints on the lock screen after incorrect attempts.</summary>
    public bool PasswordHintsEnabled { get; set; }

    /// <summary>
    /// Up to three one-line hints (each at most 32 characters). Stored in plain text in settings.json so they can
    /// be displayed on the lock screen before the vault is unlocked. Never put the master password itself here.
    /// </summary>
    public List<string> PasswordHints { get; set; } = ["", "", ""];

    /// <summary>
    /// Offer saved passwords in a non-activating card when a password field in another app gains focus.
    /// Off by default; only active while the vault is unlocked.
    /// </summary>
    public bool PasswordPromptsEnabled { get; set; }

    /// <summary>
    /// Normalized process names (lowercase, no path or .exe) that never trigger the password prompt.
    /// Only app names the user explicitly excluded are stored here.
    /// </summary>
    public List<string> IgnoredPromptApps { get; set; } = [];

    /// <summary>Check GitHub for the latest release and download it automatically when a newer version exists.</summary>
    public bool AutoUpdateEnabled { get; set; } = true;
}

public sealed class SettingsService
{
    public static readonly int[] AllowedAutoLockMinutes = [0, 1, 5, 15, 30, 60];
    public static readonly int[] AllowedClipboardSeconds = [0, 15, 30, 60, 120];

    public const int MaxPasswordHints = 3;
    public const int MaxPasswordHintLength = 32;
    public const int MaxIgnoredPromptApps = 50;
    public const int MaxIgnoredPromptAppLength = 64;

    /// <summary>Trims an app/process name or path to a comparable lowercase process name without ".exe".</summary>
    public static string NormalizePromptAppName(string? raw)
    {
        var value = (raw ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return string.Empty;
        }

        var slash = Math.Max(value.LastIndexOf('\\'), value.LastIndexOf('/'));
        if (slash >= 0 && slash < value.Length - 1)
        {
            value = value[(slash + 1)..];
        }

        value = value.Trim().ToLowerInvariant();
        if (value.EndsWith(".exe", StringComparison.Ordinal))
        {
            value = value[..^4];
        }

        value = value.Trim();
        if (value.Length > MaxIgnoredPromptAppLength)
        {
            value = value[..MaxIgnoredPromptAppLength].Trim();
        }

        return value;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly string _path;

    public SettingsService(string path)
    {
        _path = path;
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var json = File.ReadAllText(_path);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    Normalize(loaded);
                    return loaded;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Fall back to defaults when the file is unreadable or corrupted.
        }

        return new AppSettings();
    }

    public bool Save(AppSettings settings)
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void Normalize(AppSettings settings)
    {
        settings.Theme = (settings.Theme ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "light" => "light",
            "system" => "system",
            _ => "dark",
        };

        if (!AllowedAutoLockMinutes.Contains(settings.AutoLockMinutes))
        {
            settings.AutoLockMinutes = 5;
        }

        if (!AllowedClipboardSeconds.Contains(settings.ClearClipboardSeconds))
        {
            settings.ClearClipboardSeconds = 30;
        }

        settings.PasswordHints = NormalizeHints(settings.PasswordHints);
        settings.IgnoredPromptApps = NormalizePromptApps(settings.IgnoredPromptApps);
    }

    private static List<string> NormalizePromptApps(List<string>? apps)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (apps is not null)
        {
            foreach (var raw in apps)
            {
                if (result.Count >= MaxIgnoredPromptApps)
                {
                    break;
                }

                var name = NormalizePromptAppName(raw);
                if (name.Length > 0 && seen.Add(name))
                {
                    result.Add(name);
                }
            }
        }

        return result;
    }

    private static List<string> NormalizeHints(List<string>? hints)
    {
        var result = new List<string>(MaxPasswordHints);
        if (hints is not null)
        {
            foreach (var raw in hints)
            {
                if (result.Count >= MaxPasswordHints)
                {
                    break;
                }

                var text = (raw ?? string.Empty).Trim();
                if (text.Length > MaxPasswordHintLength)
                {
                    text = text[..MaxPasswordHintLength].TrimEnd();
                }

                result.Add(text);
            }
        }

        while (result.Count < MaxPasswordHints)
        {
            result.Add(string.Empty);
        }

        return result;
    }
}
