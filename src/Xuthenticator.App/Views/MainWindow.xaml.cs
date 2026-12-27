using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Xuthenticator.App.Controls;
using Xuthenticator.App.Services;

namespace Xuthenticator.App.Views;

public partial class MainWindow : Window
{
    private readonly AppController _app;
    private readonly OnboardingView _onboarding;
    private readonly LockView _lock;
    private readonly ShellView _shell;
    private readonly DispatcherTimer _toastTimer;
    private int _toastGeneration;

    public MainWindow(AppController app)
    {
        _app = app;
        InitializeComponent();
        Title = AppIdentity.DisplayName;
        TitleBarText.Text = AppIdentity.DisplayName;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2800) };
        _toastTimer.Tick += ToastTimer_Tick;

        _onboarding = new OnboardingView(app);
        _lock = new LockView(app);
        _shell = new ShellView(app);

        _app.StateChanged += OnAppStateChanged;
        StateChanged += OnWindowStateChanged;
        Closing += OnClosing;
        Closed += (_, _) => App.Diag("MainWindow.Closed");
        PreviewKeyDown += OnPreviewKeyDown;

        UpdateView();
    }

    private void OnAppStateChanged()
    {
        UpdateView();
        if (_app.View == ViewKind.Lock)
        {
            _lock.FocusPassword();
        }
        else if (_app.View == ViewKind.Onboarding)
        {
            _onboarding.FocusPassword();
        }
    }

    private void UpdateView()
    {
        switch (_app.View)
        {
            case ViewKind.Onboarding:
                RootContent.Content = _onboarding;
                _onboarding.FocusPassword();
                break;
            case ViewKind.Lock:
                _lock.Reset();
                RootContent.Content = _lock;
                _lock.FocusPassword();
                break;
            case ViewKind.Shell:
                RootContent.Content = _shell;
                _shell.OnActivated();
                break;
        }

        LockButton.Visibility = _app.View == ViewKind.Shell ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Called by the controller when the window is shown from the tray or reactivated.</summary>
    public void FocusActiveView()
    {
        switch (_app.View)
        {
            case ViewKind.Onboarding:
                _onboarding.FocusPassword();
                break;
            case ViewKind.Lock:
                _lock.FocusPassword();
                break;
            case ViewKind.Shell:
                _shell.FocusActivePage();
                break;
        }
    }

    // ------------------------------- Toast -------------------------------
    public void ShowToast(string message, ToastKind kind)
    {
        _toastGeneration++;
        var generation = _toastGeneration;

        ToastText.Text = message;
        switch (kind)
        {
            case ToastKind.Success:
                ToastIcon.Kind = "circle-check";
                ToastIcon.SetResourceReference(LucideIcon.ForegroundProperty, "ToastSuccessBrush");
                break;
            case ToastKind.Error:
                ToastIcon.Kind = "octagon-alert";
                ToastIcon.SetResourceReference(LucideIcon.ForegroundProperty, "ToastDangerBrush");
                break;
            default:
                ToastIcon.Kind = "info";
                ToastIcon.SetResourceReference(LucideIcon.ForegroundProperty, "ToastForegroundBrush");
                break;
        }

        ToastHost.Visibility = Visibility.Visible;
        ToastHost.BeginAnimation(OpacityProperty, null);
        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };
        ToastHost.BeginAnimation(OpacityProperty, fadeIn);

        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromMilliseconds(kind == ToastKind.Error ? 3800 : 2800);
        _toastTimer.Start();
        _ = generation;
    }

    private void ToastTimer_Tick(object? sender, EventArgs e)
    {
        _toastTimer.Stop();
        var generation = _toastGeneration;
        var current = ToastHost.Opacity;
        if (double.IsNaN(current) || current <= 0)
        {
            current = 1;
        }

        var fadeOut = new DoubleAnimation(current, 0, TimeSpan.FromMilliseconds(200));
        fadeOut.Completed += (_, _) =>
        {
            if (generation == _toastGeneration)
            {
                ToastHost.Visibility = Visibility.Collapsed;
            }
        };
        ToastHost.BeginAnimation(OpacityProperty, fadeOut);
    }

    // ------------------------------- Title bar -------------------------------
    private void LockButton_Click(object sender, RoutedEventArgs e) => _app.LockVault();

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseButton_Click(object sender, RoutedEventArgs e) => _app.HandleWindowClose();

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_app.IsQuitting)
        {
            return;
        }

        e.Cancel = true;
        _app.HandleWindowClose();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootBorder.Margin = new Thickness(7);
            RootBorder.BorderThickness = new Thickness(0);
            MaximizeIcon.Kind = "copy";
            MaximizeButton.ToolTip = "Restore down";
        }
        else
        {
            RootBorder.Margin = new Thickness(0);
            RootBorder.BorderThickness = new Thickness(1);
            MaximizeIcon.Kind = "square";
            MaximizeButton.ToolTip = "Maximize";
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control && _app.View == ViewKind.Shell)
        {
            e.Handled = true;
            _app.LockVault();
        }
    }
}
