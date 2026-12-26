using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Xuthenticator.Core.ImportExport;
using Xuthenticator.Core.Models;

namespace Xuthenticator.App.Views;

public partial class TransferPage : UserControl
{
    private readonly AppController _app;
    private string _authResultFolder = string.Empty;
    private string _passwordResultFolder = string.Empty;
    private string _recoveryResultFolder = string.Empty;
    private string _backupCodesResultFolder = string.Empty;
    private string _backupFolder = string.Empty;

    public TransferPage(AppController app)
    {
        _app = app;
        InitializeComponent();
        ShowTab("auth");
    }

    private void ShowTab(string tab)
    {
        if (tab is not ("auth" or "passwords" or "recovery" or "backup-codes"))
        {
            tab = "auth";
        }

        AuthExportPanel.Visibility = tab == "auth" ? Visibility.Visible : Visibility.Collapsed;
        PasswordsExportPanel.Visibility = tab == "passwords" ? Visibility.Visible : Visibility.Collapsed;
        RecoveryExportPanel.Visibility = tab == "recovery" ? Visibility.Visible : Visibility.Collapsed;
        BackupCodesExportPanel.Visibility = tab == "backup-codes" ? Visibility.Visible : Visibility.Collapsed;
        AuthExportTab.IsChecked = tab == "auth";
        PasswordsExportTab.IsChecked = tab == "passwords";
        RecoveryExportTab.IsChecked = tab == "recovery";
        BackupCodesExportTab.IsChecked = tab == "backup-codes";
    }

    private void ExportTab_Click(object sender, RoutedEventArgs e)
    {
        ShowTab((sender as FrameworkElement)?.Tag as string ?? "auth");
    }

    // ------------------------------- Import / backup -------------------------------
    private void OpenImport_Click(object sender, RoutedEventArgs e) => _app.OpenImportWindow(backupMode: false);

    private void OpenRestore_Click(object sender, RoutedEventArgs e) => _app.OpenImportWindow(backupMode: true);

    private void CreateBackup_Click(object sender, RoutedEventArgs e)
    {
        var path = _app.ExportEncryptedBackup();
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        _backupFolder = Path.GetDirectoryName(path) ?? string.Empty;
        BackupResultText.Text = "Backup created: " + path;
        BackupResultPanel.Visibility = Visibility.Visible;
    }

    private void BackupOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_backupFolder.Length > 0)
        {
            _app.OpenFolder(_backupFolder);
        }
    }

    // ------------------------------- Account export -------------------------------
    private void AddAccountFromExport_Click(object sender, RoutedEventArgs e) => _app.OpenAuthEditor(null);

    private void SelectAllAccounts_Click(object sender, RoutedEventArgs e) => SetAccountsSelected(true);

    private void ClearAccounts_Click(object sender, RoutedEventArgs e) => SetAccountsSelected(false);

    private void SetAccountsSelected(bool selected)
    {
        foreach (var item in _app.Shell.ExportAccounts)
        {
            item.IsSelected = selected;
        }
    }

    private List<AuthEntry> SelectedAccounts() =>
        _app.Shell.ExportAccounts.Where(item => item.IsSelected).Select(item => item.Entry).ToList();

    private static string DefaultExportFolder()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Directory.Exists(documents) ? documents : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    }

    private string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            InitialDirectory = DefaultExportFolder(),
            Multiselect = false,
        };
        var owner = _app.GetDialogOwner();
        var picked = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        return picked == true ? dialog.FolderName : null;
    }

    private void PreviewQrPack_Click(object sender, RoutedEventArgs e)
    {
        var accounts = SelectedAccounts();
        if (accounts.Count == 0)
        {
            _app.Toast("Select at least one account to preview.", ToastKind.Info);
            return;
        }

        _app.ShowDialog(new QrPackWindow(_app, accounts));
    }

    private void ExportAuth_Click(object sender, RoutedEventArgs e)
    {
        var accounts = SelectedAccounts();
        if (accounts.Count == 0)
        {
            _app.Toast("Select at least one account to export.", ToastKind.Info);
            return;
        }

        var formats = AuthExportFormats.None;
        if (AuthFmtMigration.IsChecked == true)
        {
            formats |= AuthExportFormats.GoogleMigration;
        }

        if (AuthFmtJson.IsChecked == true)
        {
            formats |= AuthExportFormats.Json;
        }

        if (AuthFmtUris.IsChecked == true)
        {
            formats |= AuthExportFormats.UriList;
        }

        if (formats == AuthExportFormats.None)
        {
            _app.Toast("Select at least one export format.", ToastKind.Info);
            return;
        }

        var parent = PickFolder("Choose where to save the account export");
        if (parent is null)
        {
            return;
        }

        try
        {
            var folder = ExportService.CreateExportFolder(parent, "Accounts");
            var files = ExportService.ExportAccounts(folder, accounts, formats);
            _authResultFolder = folder;
            AuthResultText.Text = $"Exported {accounts.Count} {(accounts.Count == 1 ? "account" : "accounts")} · {files.Count} {(files.Count == 1 ? "file" : "files")} saved to {folder}";
            AuthResultPanel.Visibility = Visibility.Visible;
            _app.Toast(accounts.Count == 1 ? "Exported 1 account" : $"Exported {accounts.Count} accounts", ToastKind.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _app.Toast("The export could not be saved: " + ex.Message, ToastKind.Error);
        }
    }

    private void AuthOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_authResultFolder.Length > 0)
        {
            _app.OpenFolder(_authResultFolder);
        }
    }

    // ------------------------------- Password export -------------------------------
    private void AddPasswordFromExport_Click(object sender, RoutedEventArgs e) => _app.OpenPasswordEditor(null);

    private void SelectAllPasswords_Click(object sender, RoutedEventArgs e) => SetPasswordsSelected(true);

    private void ClearPasswords_Click(object sender, RoutedEventArgs e) => SetPasswordsSelected(false);

    private void SetPasswordsSelected(bool selected)
    {
        foreach (var item in _app.Shell.ExportPasswords)
        {
            item.IsSelected = selected;
        }
    }

    private List<PasswordEntry> SelectedPasswords() =>
        _app.Shell.ExportPasswords.Where(item => item.IsSelected).Select(item => item.Entry).ToList();

    private void ExportPasswords_Click(object sender, RoutedEventArgs e)
    {
        var passwords = SelectedPasswords();
        if (passwords.Count == 0)
        {
            _app.Toast("Select at least one password to export.", ToastKind.Info);
            return;
        }

        var formats = PasswordExportFormats.None;
        if (PasswordFmtCsv.IsChecked == true)
        {
            formats |= PasswordExportFormats.Csv;
        }

        if (PasswordFmtJson.IsChecked == true)
        {
            formats |= PasswordExportFormats.Json;
        }

        if (formats == PasswordExportFormats.None)
        {
            _app.Toast("Select at least one export format.", ToastKind.Info);
            return;
        }

        var parent = PickFolder("Choose where to save the password export");
        if (parent is null)
        {
            return;
        }

        try
        {
            var folder = ExportService.CreateExportFolder(parent, "Passwords");
            var files = ExportService.ExportPasswords(folder, passwords, formats);
            _passwordResultFolder = folder;
            PasswordResultText.Text = $"Exported {passwords.Count} {(passwords.Count == 1 ? "password" : "passwords")} · {files.Count} {(files.Count == 1 ? "file" : "files")} saved to {folder}";
            PasswordResultPanel.Visibility = Visibility.Visible;
            _app.Toast(passwords.Count == 1 ? "Exported 1 password" : $"Exported {passwords.Count} passwords", ToastKind.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _app.Toast("The export could not be saved: " + ex.Message, ToastKind.Error);
        }
    }

    private void PasswordOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_passwordResultFolder.Length > 0)
        {
            _app.OpenFolder(_passwordResultFolder);
        }
    }

    // ------------------------------- Recovery export -------------------------------
    private void AddRecoveryFromExport_Click(object sender, RoutedEventArgs e) => _app.OpenRecoveryEditor(null);

    private void SelectAllRecovery_Click(object sender, RoutedEventArgs e) => SetRecoverySelected(true);

    private void ClearRecovery_Click(object sender, RoutedEventArgs e) => SetRecoverySelected(false);

    private void SetRecoverySelected(bool selected)
    {
        foreach (var item in _app.Shell.ExportRecovery)
        {
            item.IsSelected = selected;
        }
    }

    private List<RecoveryEntry> SelectedRecovery() =>
        _app.Shell.ExportRecovery.Where(item => item.IsSelected).Select(item => item.Entry).ToList();

    private void ExportRecovery_Click(object sender, RoutedEventArgs e)
    {
        var entries = SelectedRecovery();
        if (entries.Count == 0)
        {
            _app.Toast("Select at least one recovery entry to export.", ToastKind.Info);
            return;
        }

        var formats = RecoveryExportFormats.None;
        if (RecoveryFmtJson.IsChecked == true)
        {
            formats |= RecoveryExportFormats.Json;
        }

        if (formats == RecoveryExportFormats.None)
        {
            _app.Toast("Select at least one export format.", ToastKind.Info);
            return;
        }

        var parent = PickFolder("Choose where to save the recovery export");
        if (parent is null)
        {
            return;
        }

        try
        {
            var folder = ExportService.CreateExportFolder(parent, "Recovery");
            var files = ExportService.ExportRecovery(folder, entries, formats);
            _recoveryResultFolder = folder;
            RecoveryResultText.Text = $"Exported {entries.Count} {(entries.Count == 1 ? "recovery entry" : "recovery entries")} · {files.Count} {(files.Count == 1 ? "file" : "files")} saved to {folder}";
            RecoveryResultPanel.Visibility = Visibility.Visible;
            _app.Toast(entries.Count == 1 ? "Exported 1 recovery entry" : $"Exported {entries.Count} recovery entries", ToastKind.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _app.Toast("The export could not be saved: " + ex.Message, ToastKind.Error);
        }
    }

    private void RecoveryOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_recoveryResultFolder.Length > 0)
        {
            _app.OpenFolder(_recoveryResultFolder);
        }
    }

    // ------------------------------- Backup codes export -------------------------------
    private void AddBackupCodesFromExport_Click(object sender, RoutedEventArgs e) => _app.OpenBackupCodeEditor(null);

    private void SelectAllBackupCodes_Click(object sender, RoutedEventArgs e) => SetBackupCodesSelected(true);

    private void ClearBackupCodes_Click(object sender, RoutedEventArgs e) => SetBackupCodesSelected(false);

    private void SetBackupCodesSelected(bool selected)
    {
        foreach (var item in _app.Shell.ExportBackupCodes)
        {
            item.IsSelected = selected;
        }
    }

    private List<BackupCodeEntry> SelectedBackupCodes() =>
        _app.Shell.ExportBackupCodes.Where(item => item.IsSelected).Select(item => item.Entry).ToList();

    private void ExportBackupCodes_Click(object sender, RoutedEventArgs e)
    {
        var entries = SelectedBackupCodes();
        if (entries.Count == 0)
        {
            _app.Toast("Select at least one backup codes entry to export.", ToastKind.Info);
            return;
        }

        var formats = BackupCodeExportFormats.None;
        if (BackupCodesFmtJson.IsChecked == true)
        {
            formats |= BackupCodeExportFormats.Json;
        }

        if (formats == BackupCodeExportFormats.None)
        {
            _app.Toast("Select at least one export format.", ToastKind.Info);
            return;
        }

        var parent = PickFolder("Choose where to save the backup codes export");
        if (parent is null)
        {
            return;
        }

        try
        {
            var folder = ExportService.CreateExportFolder(parent, "BackupCodes");
            var files = ExportService.ExportBackupCodes(folder, entries, formats);
            _backupCodesResultFolder = folder;
            BackupCodesResultText.Text = $"Exported {entries.Count} {(entries.Count == 1 ? "backup codes entry" : "backup codes entries")} · {files.Count} {(files.Count == 1 ? "file" : "files")} saved to {folder}";
            BackupCodesResultPanel.Visibility = Visibility.Visible;
            _app.Toast(entries.Count == 1 ? "Exported 1 backup codes entry" : $"Exported {entries.Count} backup codes entries", ToastKind.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _app.Toast("The export could not be saved: " + ex.Message, ToastKind.Error);
        }
    }

    private void BackupCodesOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_backupCodesResultFolder.Length > 0)
        {
            _app.OpenFolder(_backupCodesResultFolder);
        }
    }
}
