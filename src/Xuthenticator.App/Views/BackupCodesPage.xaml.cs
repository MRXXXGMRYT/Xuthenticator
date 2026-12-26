using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Xuthenticator.App.ViewModels;

namespace Xuthenticator.App.Views;

public partial class BackupCodesPage : UserControl
{
    private readonly AppController _app;

    public BackupCodesPage(AppController app)
    {
        _app = app;
        InitializeComponent();
    }

    public void FocusSearch()
    {
        if (!IsVisible)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (IsVisible)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            }
        }));
    }

    private static BackupCodeItemViewModel? ItemFrom(object sender) => (sender as FrameworkElement)?.Tag as BackupCodeItemViewModel;

    private static BackupCodeRowViewModel? RowFrom(object sender) => (sender as FrameworkElement)?.Tag as BackupCodeRowViewModel;

    private void AddBackupCodes_Click(object sender, RoutedEventArgs e) => _app.OpenBackupCodeEditor(null);

    private void GoImport_Click(object sender, RoutedEventArgs e) => _app.Shell.Navigate(ShellViewModel.PageTransfer);

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        _app.Shell.BackupCodeSearch = string.Empty;
        FocusSearch();
    }

    private void CopyRemaining_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is null || item.Rows.Count == 0)
        {
            return;
        }

        var text = string.Join(Environment.NewLine, item.Rows.Select(row => row.Code));
        _app.CopySecret(text, "Backup codes copied");
        item.MarkCopied();
    }

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        var row = RowFrom(sender);
        if (row is null)
        {
            return;
        }

        _app.CopySecret(row.Code, "Backup code copied");
        row.MarkCopied();
    }

    private async void RemoveCode_Click(object sender, RoutedEventArgs e)
    {
        var row = RowFrom(sender);
        if (row is null)
        {
            return;
        }

        await _app.RemoveBackupCodeAsync(row.EntryId, row.Code);
    }

    private void EditBackupCodes_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            _app.OpenBackupCodeEditor(item.Entry);
        }
    }

    private async void DeleteBackupCodes_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            await _app.ConfirmDeleteBackupCodesAsync(item.Entry);
        }
    }
}
