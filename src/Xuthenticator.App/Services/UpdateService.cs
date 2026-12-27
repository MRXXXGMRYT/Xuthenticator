using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;
using Xuthenticator.Core.Updates;

namespace Xuthenticator.App.Services;

public enum UpdateState
{
    Idle,
    Checking,
    UpToDate,
    Downloading,
    Ready,
    Installing,
    Error,
}

/// <summary>
/// Checks the GitHub "latest release" feed, downloads the Windows installer to a temporary folder and verifies its
/// SHA-256 against the release's SHA256SUMS.txt before offering it for installation. The vault, settings and
/// backups are never touched: the installer upgrades the program files in place and keeps the data folder.
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/MRXXXGMRYT/Xuthenticator/releases/latest";
    public const string ApiUrlEnvironmentVariable = "XUTHENTICATOR_UPDATE_API_URL";

    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);

    private readonly HttpClient _http;
    private readonly Dispatcher? _dispatcher;
    private readonly string _tempDirectory;
    private readonly object _ctsLock = new();
    private CancellationTokenSource? _requestCts;
    private string? _readyInstallerPath;
    private string _availableVersion = string.Empty;
    private bool _disposed;

    public UpdateService()
    {
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        CurrentVersion = ReadCurrentVersion();
        StatusText = $"Version {CurrentVersionText}";
        _tempDirectory = Path.Combine(Path.GetTempPath(), AppIdentity.Name + "-update");
        CleanupStaleFiles();

        _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppIdentity.Name}/{CurrentVersionText}");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    /// <summary>Version of the running executable (three-part, e.g. 1.3.0).</summary>
    public Version CurrentVersion { get; }

    public string CurrentVersionText => UpdateManifest.FormatVersion(CurrentVersion);

    public UpdateState State { get; private set; } = UpdateState.Idle;

    /// <summary>Short status line shown in Settings, e.g. "Version 1.3.0" or "You're up to date · Version 1.3.0".</summary>
    public string StatusText { get; private set; }

    /// <summary>Formatted version of the newer release that was found (empty when none).</summary>
    public string AvailableVersion => _availableVersion;

    public ReleaseInfo? AvailableRelease { get; private set; }

    /// <summary>Full path of the verified installer downloaded for the ready update, or null.</summary>
    public string? ReadyInstallerPath => _readyInstallerPath;

    public bool IsBusy => State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing;

    public bool HasReadyUpdate => State == UpdateState.Ready && !string.IsNullOrEmpty(_readyInstallerPath);

    /// <summary>Raised on the UI thread after <see cref="State"/> or <see cref="StatusText"/> changes.</summary>
    public event Action? StateChanged;

    /// <summary>
    /// Checks for the latest release and, when newer, downloads and verifies its installer. Returns true when a
    /// verified installer is ready to install. Never throws for network, feed or verification problems; those set
    /// <see cref="State"/> to Error and <see cref="StatusText"/> to a user-facing message.
    /// </summary>
    public async Task<bool> CheckAsync(bool manual)
    {
        if (_disposed || IsBusy || HasReadyUpdate)
        {
            return HasReadyUpdate;
        }

        var cts = new CancellationTokenSource();
        lock (_ctsLock)
        {
            if (_disposed)
            {
                cts.Dispose();
                return false;
            }

            _requestCts = cts;
        }

        var downloading = false;
        string? partPath = null;
        try
        {
            SetState(UpdateState.Checking, "Checking for updates…");

            using var metadataTimeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            metadataTimeout.CancelAfter(MetadataTimeout);

            string json;
            using (var request = new HttpRequestMessage(HttpMethod.Get, ResolveApiUrl()))
            using (var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, metadataTimeout.Token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                json = await response.Content.ReadAsStringAsync(metadataTimeout.Token).ConfigureAwait(false);
            }

            var release = UpdateManifest.ParseLatestRelease(json);
            if (release is null)
            {
                Fail("Could not read the latest release information.");
                return false;
            }

            if (!UpdateManifest.IsNewer(release.Version, CurrentVersion))
            {
                MarkUpToDate();
                return false;
            }

            var installer = UpdateManifest.FindInstallerAsset(release);
            if (installer is null)
            {
                Fail("The latest release does not include a Windows installer.");
                return false;
            }

            var checksumAsset = UpdateManifest.FindAsset(release, UpdateManifest.ChecksumsFileName);
            if (checksumAsset is null)
            {
                Fail("The latest release is missing its checksum file.");
                return false;
            }

            string checksumsText;
            using (var checksumRequest = new HttpRequestMessage(HttpMethod.Get, checksumAsset.DownloadUrl))
            using (var checksumResponse = await _http.SendAsync(checksumRequest, HttpCompletionOption.ResponseHeadersRead, metadataTimeout.Token).ConfigureAwait(false))
            {
                checksumResponse.EnsureSuccessStatusCode();
                checksumsText = await checksumResponse.Content.ReadAsStringAsync(metadataTimeout.Token).ConfigureAwait(false);
            }

            var expectedHash = UpdateManifest.ExpectedChecksum(UpdateManifest.ParseChecksums(checksumsText), installer.Name);
            if (string.IsNullOrEmpty(expectedHash))
            {
                Fail("The update file could not be verified.");
                return false;
            }

            var installerName = Path.GetFileName(installer.Name);
            if (installerName.Length == 0 || installerName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                Fail("The latest release does not include a Windows installer.");
                return false;
            }

            var versionText = UpdateManifest.FormatVersion(release.Version);
            downloading = true;
            SetState(UpdateState.Downloading, $"Downloading update v{versionText}…");

            using var downloadTimeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            downloadTimeout.CancelAfter(DownloadTimeout);

            Directory.CreateDirectory(_tempDirectory);
            var finalPath = Path.Combine(_tempDirectory, installerName);
            partPath = finalPath + ".part";
            DeleteFileQuietly(partPath);

            string actualHash;
            using (var downloadRequest = new HttpRequestMessage(HttpMethod.Get, installer.DownloadUrl))
            using (var downloadResponse = await _http.SendAsync(downloadRequest, HttpCompletionOption.ResponseHeadersRead, downloadTimeout.Token).ConfigureAwait(false))
            {
                downloadResponse.EnsureSuccessStatusCode();
                await using var input = await downloadResponse.Content.ReadAsStreamAsync(downloadTimeout.Token).ConfigureAwait(false);
                await using var output = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                while (true)
                {
                    var read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), downloadTimeout.Token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    hasher.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), downloadTimeout.Token).ConfigureAwait(false);
                }

                await output.FlushAsync(downloadTimeout.Token).ConfigureAwait(false);
                actualHash = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
            }

            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                DeleteFileQuietly(partPath);
                Fail("The update file failed verification.");
                return false;
            }

            File.Move(partPath, finalPath, overwrite: true);
            partPath = null;
            MarkReady(release, versionText, finalPath);
            return true;
        }
        catch (OperationCanceledException)
        {
            DeleteFileQuietly(partPath);
            if (_disposed)
            {
                return false;
            }

            Fail(downloading
                ? "The update download timed out. Check your connection and try again."
                : "The update check timed out. Check your connection and try again.");
            return false;
        }
        catch (Exception)
        {
            DeleteFileQuietly(partPath);
            if (_disposed)
            {
                return false;
            }

            Fail(downloading
                ? "Could not download the update. Check your connection and try again."
                : "Could not check for updates. Check your connection and try again.");
            return false;
        }
        finally
        {
            lock (_ctsLock)
            {
                if (ReferenceEquals(_requestCts, cts))
                {
                    _requestCts = null;
                }
            }

            cts.Dispose();
        }
    }

    /// <summary>Records that the installer was launched and the installer is taking over.</summary>
    public void MarkInstalling() => SetState(UpdateState.Installing, "Installing update…");

    /// <summary>Reports that the verified installer could not be launched; the user can check again to retry.</summary>
    public void ReportInstallError(string message)
    {
        UpdateStateOnUi(() =>
        {
            DeleteFileQuietly(_readyInstallerPath);
            _readyInstallerPath = null;
            _availableVersion = string.Empty;
            AvailableRelease = null;
            State = UpdateState.Error;
            StatusText = string.IsNullOrWhiteSpace(message) ? "The update could not be started." : message;
        });
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        lock (_ctsLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            cts = _requestCts;
            _requestCts = null;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The check completed at the same moment.
        }

        cts?.Dispose();
        _http.Dispose();
    }

    private static Version ReadCurrentVersion()
    {
        var assembly = typeof(UpdateService).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var parsed = UpdateManifest.ParseVersion(informational);
        if (parsed is not null)
        {
            return parsed;
        }

        var version = assembly.GetName().Version;
        return version is null
            ? new Version(1, 0, 0)
            : new Version(Math.Max(version.Major, 0), Math.Max(version.Minor, 0), Math.Max(version.Build, 0));
    }

    private static string ResolveApiUrl()
    {
        var overrideUrl = Environment.GetEnvironmentVariable(ApiUrlEnvironmentVariable)?.Trim();
        if (Uri.TryCreate(overrideUrl, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            return uri.AbsoluteUri;
        }

        return LatestReleaseApiUrl;
    }

    private void SetState(UpdateState state, string statusText)
    {
        UpdateStateOnUi(() =>
        {
            State = state;
            StatusText = statusText;
        });
    }

    private void MarkUpToDate()
    {
        UpdateStateOnUi(() =>
        {
            _availableVersion = string.Empty;
            AvailableRelease = null;
            _readyInstallerPath = null;
            State = UpdateState.UpToDate;
            StatusText = $"You're up to date · Version {CurrentVersionText}";
        });
    }

    private void MarkReady(ReleaseInfo release, string versionText, string installerPath)
    {
        UpdateStateOnUi(() =>
        {
            _availableVersion = versionText;
            AvailableRelease = release;
            _readyInstallerPath = installerPath;
            State = UpdateState.Ready;
            StatusText = $"Version {versionText} is ready to install.";
        });
    }

    private void Fail(string message)
    {
        UpdateStateOnUi(() =>
        {
            _availableVersion = string.Empty;
            AvailableRelease = null;
            _readyInstallerPath = null;
            State = UpdateState.Error;
            StatusText = message;
        });
    }

    /// <summary>Applies a state change on the UI thread and raises <see cref="StateChanged"/> there too.</summary>
    private void UpdateStateOnUi(Action apply)
    {
        void Apply()
        {
            if (_disposed)
            {
                return;
            }

            apply();
            StateChanged?.Invoke();
        }

        if (_dispatcher is null || _dispatcher.CheckAccess())
        {
            Apply();
            return;
        }

        try
        {
            _dispatcher.Invoke(Apply);
        }
        catch (Exception ex) when (ex is TaskCanceledException or InvalidOperationException)
        {
            // The dispatcher is shutting down; nothing is left to notify.
        }
    }

    private void CleanupStaleFiles()
    {
        try
        {
            if (!Directory.Exists(_tempDirectory))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(_tempDirectory))
            {
                DeleteFileQuietly(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort; a locked stale installer is removed on a later launch.
        }
    }

    private static void DeleteFileQuietly(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort cleanup.
        }
    }
}
