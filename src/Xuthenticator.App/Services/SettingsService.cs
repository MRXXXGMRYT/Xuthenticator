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
}

public sealed class SettingsService
{
    public static readonly int[] AllowedAutoLockMinutes = [0, 1, 5, 15, 30, 60];
    public static readonly int[] AllowedClipboardSeconds = [0, 15, 30, 60, 120];

    public const int MaxPasswordHints = 3;
    public const int MaxPasswordHintLength = 32;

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
