using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Xuthenticator.Core.Security;

namespace Xuthenticator.App.Views;

public partial class OnboardingView : UserControl
{
    private readonly AppController _app;
    private bool _busy;

    public OnboardingView(AppController app)
    {
        _app = app;
        InitializeComponent();

        PasswordBox.TextChanged += (_, _) =>
        {
            Strength.Password = PasswordBox.Text;
            HideError();
        };
        ConfirmBox.TextChanged += (_, _) => HideError();
    }

    public void FocusPassword()
    {
        if (!IsVisible || _busy)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (IsVisible && !_busy)
            {
                PasswordBox.FocusInput();
            }
        }));
    }

    private async void CreateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var password = PasswordBox.Text;
        var confirm = ConfirmBox.Text;

        if (!PasswordPolicy.TryValidateMasterPassword(password, out var error))
        {
            ShowError(error);
            PasswordBox.FocusInput();
            return;
        }

        if (!string.Equals(password, confirm, StringComparison.Ordinal))
        {
            ShowError("The passwords do not match. Type the same password twice.");
            ConfirmBox.FocusInput();
            return;
        }

        SetBusy(true);
        HideError();
        try
        {
            var created = await _app.CreateVaultAsync(password);
            if (!created)
            {
                ShowError(string.IsNullOrEmpty(_app.LastError) ? "The vault could not be created." : _app.LastError);
                PasswordBox.FocusInput();
                return;
            }

            PasswordBox.Clear();
            ConfirmBox.Clear();
            Strength.Password = string.Empty;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        CreateButton.IsEnabled = !busy;
        PasswordBox.IsEnabled = !busy;
        ConfirmBox.IsEnabled = !busy;
        CreateButtonText.Text = busy ? "Encrypting vault…" : "Create vault";
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorPanel.Visibility = Visibility.Visible;
    }

    private void HideError()
    {
        if (ErrorPanel.Visibility != Visibility.Collapsed)
        {
            ErrorPanel.Visibility = Visibility.Collapsed;
            ErrorText.Text = string.Empty;
        }
    }
}
