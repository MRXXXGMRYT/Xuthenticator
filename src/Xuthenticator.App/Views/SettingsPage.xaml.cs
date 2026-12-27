using System.Windows;
using System.Windows.Controls;

namespace Xuthenticator.App.Views;

public partial class SettingsPage : UserControl
{
    public const string ProjectUrl = "https://github.com/MRXXXGMRYT/Xuthenticator";
    public const string LucideUrl = "https://lucide.dev";
    public const string SimpleIconsUrl = "https://simpleicons.org";

    private readonly AppController _app;

    public SettingsPage(AppController app)
    {
        _app = app;
        InitializeComponent();
        DataContext = app.Shell;
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e) => _app.OpenChangePassword();

    private void RemoveIgnoredApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string appName })
        {
            _app.Shell.Settings.RemoveIgnoredPromptApp(appName);
        }
    }

    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _app.CheckForUpdatesAsync(manual: true);
        }
        catch (Exception ex)
        {
            _app.Toast("Could not check for updates: " + ex.Message, ToastKind.Error);
        }
    }

    private void InstallUpdate_Click(object sender, RoutedEventArgs e) => _app.InstallUpdateAndRestart();

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e) => _app.OpenFolder(_app.Paths.DataDirectory);

    private void OpenLucide_Click(object sender, RoutedEventArgs e) => _app.OpenUrl(LucideUrl);

    private void OpenSimpleIcons_Click(object sender, RoutedEventArgs e) => _app.OpenUrl(SimpleIconsUrl);

    private void OpenGitHub_Click(object sender, RoutedEventArgs e) => _app.OpenUrl(ProjectUrl);
}
