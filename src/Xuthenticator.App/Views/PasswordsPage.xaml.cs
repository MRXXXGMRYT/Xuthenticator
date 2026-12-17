using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Xuthenticator.App.ViewModels;

namespace Xuthenticator.App.Views;

public partial class PasswordsPage : UserControl
{
    private readonly AppController _app;

    public PasswordsPage(AppController app)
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

    private static PasswordItemViewModel? ItemFrom(object sender) => (sender as FrameworkElement)?.Tag as PasswordItemViewModel;

    private void AddPassword_Click(object sender, RoutedEventArgs e) => _app.OpenPasswordEditor(null);

    private void GoImport_Click(object sender, RoutedEventArgs e) => _app.Shell.Navigate(ShellViewModel.PageTransfer);

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        _app.Shell.PasswordSearch = string.Empty;
        FocusSearch();
    }

    private void ToggleReveal_Click(object sender, RoutedEventArgs e)
    {
        ItemFrom(sender)?.ToggleReveal();
    }

    private void CopyPassword_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is null)
        {
            return;
        }

        _app.CopySecret(item.Entry.Password, "Password copied");
        item.MarkCopied();
    }

    private void EditPassword_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            _app.OpenPasswordEditor(item.Entry);
        }
    }

    private async void DeletePassword_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            await _app.ConfirmDeletePasswordAsync(item.Entry);
        }
    }
}
