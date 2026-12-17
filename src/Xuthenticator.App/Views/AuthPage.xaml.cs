using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Xuthenticator.App.ViewModels;

namespace Xuthenticator.App.Views;

public partial class AuthPage : UserControl
{
    private readonly AppController _app;

    public AuthPage(AppController app)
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
            if (IsVisible && IsVisibleInTree())
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            }
        }));
    }

    private bool IsVisibleInTree()
    {
        DependencyObject? current = this;
        while (current is not null)
        {
            if (current is UIElement element && element.Visibility != Visibility.Visible)
            {
                return false;
            }

            current = System.Windows.Media.VisualTreeHelper.GetParent(current) ?? (current as FrameworkElement)?.Parent;
        }

        return true;
    }

    private void AddAuth_Click(object sender, RoutedEventArgs e) => _app.OpenAuthEditor(null);

    private void GoImport_Click(object sender, RoutedEventArgs e) => _app.Shell.Navigate(ShellViewModel.PageTransfer);

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        _app.Shell.ClearAuthFilters();
        FocusSearch();
    }

    private static AuthItemViewModel? ItemFrom(object sender) => (sender as FrameworkElement)?.Tag as AuthItemViewModel;

    private void ToggleCodes_Click(object sender, RoutedEventArgs e) => _app.Shell.ToggleCodesVisible();

    private void CodeButton_MouseEnter(object sender, MouseEventArgs e) => ItemFrom(sender)?.SetHoverRevealed(true);

    private void CodeButton_MouseLeave(object sender, MouseEventArgs e) => ItemFrom(sender)?.SetHoverRevealed(false);

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is null)
        {
            return;
        }

        _app.CopySecret(item.RawCode, "Code copied");
        item.MarkCopied();
    }

    private async void NextHotp_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is null)
        {
            return;
        }

        if (sender is Button button)
        {
            button.IsEnabled = false;
            try
            {
                await _app.NextHotpAsync(item);
            }
            finally
            {
                button.IsEnabled = true;
            }
        }
        else
        {
            await _app.NextHotpAsync(item);
        }
    }

    private void EditAuth_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            _app.OpenAuthEditor(item.Entry);
        }
    }

    private void ShowQr_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            _app.OpenQrWindow(item.Entry);
        }
    }

    private async void DeleteAuth_Click(object sender, RoutedEventArgs e)
    {
        var item = ItemFrom(sender);
        if (item is not null)
        {
            await _app.ConfirmDeleteAuthAsync(item.Entry);
        }
    }
}
