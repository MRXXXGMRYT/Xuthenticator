using System.IO;

namespace Xuthenticator.App.Services;

/// <summary>
/// Resolves where the vault and non-secret preferences live.
/// Defaults to %LOCALAPPDATA%\Xuthenticator. Overridable with --data-dir &lt;path&gt; or XUTHENTICATOR_DATA_DIR.
/// </summary>
public sealed class AppPaths
{
    public const string MutexName = "Xuthenticator.SingleInstance";
    public const string ActivateEventName = "Xuthenticator.Activate";
    public const string ExitEventName = "Xuthenticator.Exit";
    public const string DataDirEnvVar = "XUTHENTICATOR_DATA_DIR";

    private AppPaths(string dataDirectory)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);
    }

    public string DataDirectory { get; }

    public string SettingsPath => Path.Combine(DataDirectory, "settings.json");

    public static AppPaths Resolve(string[] args)
    {
        var overrideDir = GetOptionValue(args, "--data-dir");
        if (!string.IsNullOrWhiteSpace(overrideDir))
        {
            return new AppPaths(overrideDir);
        }

        var envDir = Environment.GetEnvironmentVariable(DataDirEnvVar);
        if (!string.IsNullOrWhiteSpace(envDir))
        {
            return new AppPaths(envDir);
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }

        return new AppPaths(Path.Combine(localAppData, "Xuthenticator"));
    }

    public static bool HasFlag(string[] args, string flag) =>
        args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    public static string? GetOptionValue(string[] args, string option)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.Equals(arg, option, StringComparison.OrdinalIgnoreCase))
            {
                return i + 1 < args.Length ? args[i + 1] : null;
            }

            if (arg.StartsWith(option + "=", StringComparison.OrdinalIgnoreCase))
            {
                return arg[(option.Length + 1)..];
            }
        }

        return null;
    }
}
