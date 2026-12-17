using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Xuthenticator.Core.Security;

namespace Xuthenticator.App.Views;

/// <summary>
/// Options for <see cref="PasswordPromptWindow"/>. When <see cref="OnSubmit"/> is set, the dialog stays open until it returns null.
/// </summary>
public sealed class PasswordPromptOptions
{
    public string Title { get; set; } = "Enter password";

    public string Description { get; set; } = string.Empty;

    public string FieldLabel { get; set; } = "PASSWORD";

    public string ConfirmLabel { get; set; } = "CONFIRM PASSWORD";

    public string Placeholder { get; set; } = "Enter password";

    public string ConfirmPlaceholder { get; set; } = "Type it again";

    public string SubmitLabel { get; set; } = "Continue";

    public bool RequireConfirm { get; set; }

    public bool EnforcePolicy { get; set; }

    public bool ShowStrength { get; set; }

    /// <summary>Performs the protected action. Return an error message to keep the dialog open, or null on success.</summary>
    public Func<string, Task<string?>>? OnSubmit { get; set; }
}

/// <summary>
/// Modal password prompt used for encrypted backups, backup restores and other protected actions.
/// The dialog assigns its own owner so it also centers correctly when opened from the tray while the main window is hidden.
/// </summary>
public partial class PasswordPromptWindow : Window
{
    private readonly PasswordPromptOptions _options;
    private bool _busy;
    private bool _allowClose;

    public PasswordPromptWindow(AppController app, PasswordPromptOptions options)
    {
        ArgumentNullException.ThrowIfNull(app);
        _options = options ?? throw new ArgumentNullException(nameof(options));
        InitializeComponent();

        var owner = app.GetDialogOwner(this);
        if (owner is not null)
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        TitleText.Text = options.Title;
        DescriptionText.Text = options.Description;
        DescriptionText.Visibility = string.IsNullOrWhiteSpace(options.Description) ? Visibility.Collapsed : Visibility.Visible;
        FieldLabelText.Text = options.FieldLabel;
        ConfirmLabelText.Text = options.ConfirmLabel;
        PasswordBox.Placeholder = options.Placeholder;
        ConfirmBox.Placeholder = options.ConfirmPlaceholder;
        SubmitButtonText.Text = options.SubmitLabel;
        ConfirmPanel.Visibility = options.RequireConfirm ? Visibility.Visible : Visibility.Collapsed;
        Strength.Visibility = options.ShowStrength ? Visibility.Visible : Visibility.Collapsed;
        if (!options.ShowStrength)
        {
            Strength.Margin = new Thickness(0);
        }

        PasswordBox.TextChanged += (_, _) =>
        {
            if (options.ShowStrength)
            {
                Strength.Password = PasswordBox.Text;
            }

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
                PasswordBox.FocusInput();
            }
        }));
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        await SubmitAsync();
    }

    private async Task SubmitAsync()
    {
        if (_busy)
        {
            return;
        }

        var password = PasswordBox.Text;
        if (_options.EnforcePolicy)
        {
            if (!PasswordPolicy.TryValidateMasterPassword(password, out var policyError))
            {
                ShowError(policyError);
                PasswordBox.FocusInput();
                return;
            }
        }
        else if (password.Length == 0)
        {
            ShowError("Enter the password.");
            PasswordBox.FocusInput();
            return;
        }

        if (_options.RequireConfirm && !string.Equals(password, ConfirmBox.Text, StringComparison.Ordinal))
        {
            ShowError("The passwords do not match. Type the same password twice.");
            ConfirmBox.FocusInput();
            return;
        }

        if (_options.OnSubmit is null)
        {
            _allowClose = true;
            DialogResult = true;
            return;
        }

        SetBusy(true);
        HideError();
        try
        {
            var error = await _options.OnSubmit(password);
            if (!string.IsNullOrEmpty(error))
            {
                ShowError(error);
                PasswordBox.FocusInput();
                return;
            }

            ClearFields();
            _allowClose = true;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowError(string.IsNullOrWhiteSpace(ex.Message) ? "The action could not be completed." : ex.Message);
            PasswordBox.FocusInput();
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        PasswordBox.IsEnabled = !busy;
        ConfirmBox.IsEnabled = !busy;
        SubmitButton.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        SubmitButtonText.Text = busy ? "Working…" : _options.SubmitLabel;
    }

    private void ClearFields()
    {
        PasswordBox.Clear();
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

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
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
