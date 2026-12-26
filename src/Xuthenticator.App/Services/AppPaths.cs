using System.IO;

namespace Xuthenticator.App.Services;

/// <summary>
/// Resolves where the vault and non-secret preferences live.
/// Defaults to %LOCALAPPDATA%\{AppIdentity.DataDirectoryName} (Xuthenticator, or XuthenticatorTest for test builds).
/// Overridable with --data-dir &lt;path&gt; or the flavor's data-dir environment variable.
/// </summary>
public sealed class AppPaths
{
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

        var envDir = Environment.GetEnvironmentVariable(AppIdentity.DataDirEnvVar);
        if (!string.IsNullOrWhiteSpace(envDir))
        {
            return new AppPaths(envDir);
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }

        return new AppPaths(Path.Combine(localAppData, AppIdentity.DataDirectoryName));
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
