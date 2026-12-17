using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Xuthenticator.Core.Security;

namespace Xuthenticator.App.Views;

public partial class ChangePasswordWindow : Window
{
    private readonly AppController _app;
    private bool _busy;
    private bool _allowClose;

    public ChangePasswordWindow(AppController app)
    {
        _app = app;
        InitializeComponent();

        CurrentBox.TextChanged += (_, _) => HideError();
        NewBox.TextChanged += (_, _) =>
        {
            Strength.Password = NewBox.Text;
            HideError();
        };
        ConfirmBox.TextChanged += (_, _) => HideError();

        Loaded += (_, _) => FocusFirst();
        Closing += OnClosing;
        Closed += (_, _) => ClearFields();
    }

    private void FocusFirst()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (IsVisible && !_busy)
            {
                CurrentBox.FocusInput();
            }
        }));
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var current = CurrentBox.Text;
        var next = NewBox.Text;
        var confirm = ConfirmBox.Text;

        if (current.Length == 0)
        {
            ShowError("Enter your current master password.");
            CurrentBox.FocusInput();
            return;
        }

        if (!PasswordPolicy.TryValidateMasterPassword(next, out var policyError))
        {
            ShowError(policyError);
            NewBox.FocusInput();
            return;
        }

        if (string.Equals(current, next, StringComparison.Ordinal))
        {
            ShowError("Choose a new password that is different from your current one.");
            NewBox.FocusInput();
            return;
        }

        if (!string.Equals(next, confirm, StringComparison.Ordinal))
        {
            ShowError("The new passwords do not match. Type the same password twice.");
            ConfirmBox.FocusInput();
            return;
        }

        SetBusy(true);
        HideError();
        try
        {
            var error = await _app.ChangeMasterPasswordAsync(current, next);
            if (!string.IsNullOrEmpty(error))
            {
                ShowError(error);
                if (error.Contains("Current password", StringComparison.OrdinalIgnoreCase))
                {
                    CurrentBox.FocusInput();
                }
                else
                {
                    NewBox.FocusInput();
                }

                return;
            }

            ClearFields();
            _allowClose = true;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowError(string.IsNullOrWhiteSpace(ex.Message) ? "The master password could not be changed." : ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        CurrentBox.IsEnabled = !busy;
        NewBox.IsEnabled = !busy;
        ConfirmBox.IsEnabled = !busy;
        SaveButton.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        SaveButtonText.Text = busy ? "Re-encrypting vault…" : "Change password";
    }

    private void ClearFields()
    {
        CurrentBox.Clear();
        NewBox.Clear();
        ConfirmBox.Clear();
        Strength.Password = string.Empty;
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

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_busy && !_allowClose)
        {
            e.Cancel = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy)
        {
            Close();
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // The mouse button was released before the drag started.
            }
        }
    }
}
