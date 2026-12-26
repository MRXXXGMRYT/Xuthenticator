using System.Windows;
using System.Windows.Controls;

namespace Xuthenticator.App.Views;

public partial class ShellView : UserControl
{
    private readonly AppController _app;
    private readonly AuthPage _authPage;
    private readonly PasswordsPage _passwordsPage;
    private readonly RecoveryPage _recoveryPage;
    private readonly BackupCodesPage _backupCodesPage;
    private readonly TransferPage _transferPage;
    private readonly SettingsPage _settingsPage;

    public ShellView(AppController app)
    {
        _app = app;
        InitializeComponent();
        DataContext = app.Shell;

        _authPage = new AuthPage(app);
        _passwordsPage = new PasswordsPage(app);
        _recoveryPage = new RecoveryPage(app);
        _backupCodesPage = new BackupCodesPage(app);
        _transferPage = new TransferPage(app);
        _settingsPage = new SettingsPage(app);

        AuthHost.Content = _authPage;
        PasswordsHost.Content = _passwordsPage;
        RecoveryHost.Content = _recoveryPage;
        BackupCodesHost.Content = _backupCodesPage;
        TransferHost.Content = _transferPage;
        SettingsHost.Content = _settingsPage;
    }

    /// <summary>Called whenever the shell becomes the active view (unlock or first show).</summary>
    public void OnActivated()
    {
        _app.Shell.Start();
        FocusActivePage();
    }

    /// <summary>Moves keyboard focus to the active page's primary input without stealing it from a dialog.</summary>
    public void FocusActivePage()
    {
        if (_app.Shell.IsAuthPage)
        {
            _authPage.FocusSearch();
        }
        else if (_app.Shell.IsPasswordsPage)
        {
            _passwordsPage.FocusSearch();
        }
        else if (_app.Shell.IsRecoveryPage)
        {
            _recoveryPage.FocusSearch();
        }
        else if (_app.Shell.IsBackupCodesPage)
        {
            _backupCodesPage.FocusSearch();
        }
    }

    private void LockButton_Click(object sender, RoutedEventArgs e) => _app.LockVault();
}
