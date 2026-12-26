using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Xuthenticator.App.Services;

namespace Xuthenticator.App;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private EventWaitHandle? _activateEvent;
    private EventWaitHandle? _exitEvent;
    private RegisteredWaitHandle? _activateRegistration;
    private RegisteredWaitHandle? _exitRegistration;
    private AppController? _controller;

    // Lifecycle diagnostics, opt-in through XUTHENTICATOR_DIAG=1. Writes only to <data-dir>\lifecycle.log.
    private static readonly bool DiagEnabled = string.Equals(
        Environment.GetEnvironmentVariable("XUTHENTICATOR_DIAG"), "1", StringComparison.Ordinal);
    private static string? _diagPath;

    internal static void Diag(string message)
    {
        if (!DiagEnabled || _diagPath is null)
        {
            return;
        }

        try
        {
            File.AppendAllText(_diagPath, $"{DateTime.Now:HH:mm:ss.fff} pid={Environment.ProcessId} tid={Environment.CurrentManagedThreadId} {message}\r\n");
        }
        catch (Exception)
        {
            // Diagnostics must never interfere with the app.
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args;
        var paths = AppPaths.Resolve(args);
        var startMinimized = AppPaths.HasFlag(args, "--minimized");
        var quitRequested = AppPaths.HasFlag(args, "--quit");
        if (DiagEnabled)
        {
            Directory.CreateDirectory(paths.DataDirectory);
            _diagPath = Path.Combine(paths.DataDirectory, "lifecycle.log");
            Diag("startup args=[" + string.Join(' ', args) + "] version=" + Environment.Version);
            AppDomain.CurrentDomain.UnhandledException += (_, ex) => Diag("AppDomain.UnhandledException: " + ex.ExceptionObject);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Diag("ProcessExit event");
        }

        // Single instance: a second launch wakes the running window instead of opening a second vault.
        _mutex = new Mutex(initiallyOwned: true, AppIdentity.MutexName, out var createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            // "--quit" asks the running instance to exit cleanly (used by Setup and the uninstaller);
            // any other second launch wakes the existing window.
            var targetEvent = quitRequested ? AppIdentity.ExitEventName : AppIdentity.ActivateEventName;
            try
            {
                using var existing = EventWaitHandle.OpenExisting(targetEvent);
                existing.Set();
            }
            catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException)
            {
                // The first instance is still starting; nothing else to do.
            }

            Shutdown(0);
            return;
        }

        if (quitRequested)
        {
            // Nothing to quit: launched with --quit while no other instance was running.
            Shutdown(0);
            return;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, AppIdentity.ActivateEventName);
        _activateRegistration = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            (_, _) => Dispatcher.BeginInvoke(new Action(() => _controller?.ShowMain())),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, AppIdentity.ExitEventName);
        _exitRegistration = ThreadPool.RegisterWaitForSingleObject(
            _exitEvent,
            (_, _) => Dispatcher.BeginInvoke(new Action(() => _controller?.Quit())),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        _controller = new AppController(paths, startMinimized);
        try
        {
            _controller.Initialize();
        }
        catch (Exception ex)
        {
            ShowFatal(ex);
            _controller.Dispose();
            _controller = null;
            Shutdown(1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        Diag("DispatcherUnhandledException: " + e.Exception);
        try
        {
            MessageBox.Show(
                $"{AppIdentity.DisplayName} hit an unexpected error:\n\n" + e.Exception.Message + $"\n\nYour vault stays encrypted on disk. If this keeps happening, restart {AppIdentity.DisplayName}.",
                AppIdentity.DisplayName,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch (Exception)
        {
            // Nothing more we can do.
        }
    }

    private static void ShowFatal(Exception ex)
    {
        try
        {
            MessageBox.Show(
                $"{AppIdentity.DisplayName} could not start:\n\n" + ex.Message,
                AppIdentity.DisplayName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch (Exception)
        {
            // Nothing more we can do.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Diag("OnExit code=" + e.ApplicationExitCode);
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        _activateRegistration?.Unregister(null);
        _activateRegistration = null;
        _exitRegistration?.Unregister(null);
        _exitRegistration = null;
        _controller?.Dispose();
        _controller = null;
        _activateEvent?.Dispose();
        _activateEvent = null;
        _exitEvent?.Dispose();
        _exitEvent = null;
        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // Owned by a different thread (should not happen); the OS releases it anyway.
                }
            }

            _mutex.Dispose();
            _mutex = null;
        }

        base.OnExit(e);
    }
}
