using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Xuthenticator.App.ViewModels;

namespace Xuthenticator.App.Views;

public partial class RecoveryPage : UserControl
{
    private readonly AppController _app;

    public RecoveryPage(AppController app)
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

    private static RecoveryItemViewModel? ItemFrom(object sender) => (sender as FrameworkElement)?.Tag as RecoveryItemViewModel;

    private void AddRecovery_Click(object sender, RoutedEventArgs e) => _app.OpenRecoveryEditor(null);

    private void GoImport_Click(object sender, RoutedEventArgs e) => _app.Shell.Navigate(ShellViewModel.PageTransfer);

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        _app.Shell.RecoverySearch = string.Empty;
        FocusSearch();
    }

    private void GetFile_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            _app.GetRecoveryFile(item.Entry);
        }
    }

    private void CopyText_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is null || !item.Entry.HasText)
        {
            return;
        }

        _app.CopySecret(item.Entry.TextContent, "Recovery text copied");
        item.MarkCopied();
    }

    private void EditRecovery_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            _app.OpenRecoveryEditor(item.Entry);
        }
    }

    private async void DeleteRecovery_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            await _app.ConfirmDeleteRecoveryAsync(item.Entry);
        }
    }
}
