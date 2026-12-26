using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Xuthenticator.App.Controls;
using Xuthenticator.Core.Icons;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;

namespace Xuthenticator.App.Views;

public partial class AuthEditorWindow : Window
{
    private readonly AppController _app;
    private readonly AuthEntry? _existing;
    private readonly bool _isNew;
    private string _icon = IconValue.Default;
    private bool _busy;
    private bool _allowClose;

    public AuthEditorWindow(AppController app, AuthEntry? existing)
    {
        _app = app;
        _existing = existing;
        _isNew = existing is null;
        InitializeComponent();

        TitleText.Text = _isNew ? "Add authenticator" : "Edit authenticator";
        SaveButtonText.Text = _isNew ? "Add account" : "Save changes";
        DescriptionText.Text = _isNew
            ? "Enter the setup key from your service. Xuthenticator generates fresh codes on this PC and never uploads the key."
            : "Update this account's details. Leave the key as it is unless the service issued a new one.";

        if (existing is not null)
        {
            NameBox.Text = existing.Name;
            AccountBox.Text = existing.Account;
            SecretBox.Text = existing.Secret;
            KindTotp.IsChecked = existing.Kind == OtpKind.Totp;
            KindHotp.IsChecked = existing.Kind == OtpKind.Hotp;
            Digits6.IsChecked = existing.Digits == 6;
            Digits8.IsChecked = existing.Digits == 8;
            Period15.IsChecked = existing.Period == 15;
            Period30.IsChecked = existing.Period == 30;
            Period60.IsChecked = existing.Period == 60;
            if (existing.Period is not (15 or 30 or 60))
            {
                Period30.IsChecked = true;
            }

            AlgorithmCombo.SelectedIndex = existing.Algorithm switch
            {
                OtpAlgorithm.Sha256 => 1,
                OtpAlgorithm.Sha512 => 2,
                _ => 0,
            };
            CounterBox.Text = existing.Counter.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            KindTotp.IsChecked = true;
            Digits6.IsChecked = true;
            Period30.IsChecked = true;
            AlgorithmCombo.SelectedIndex = 0;
            CounterBox.Text = "0";
        }

        _icon = IconValue.Normalize(existing?.Icon);
        UpdateIconEditor();
        UpdateKindPanels();

        NameBox.TextChanged += (_, _) => HideError();
        AccountBox.TextChanged += (_, _) => HideError();
        SecretBox.TextChanged += (_, _) => HideError();
        CounterBox.TextChanged += (_, _) => HideError();

        Loaded += (_, _) => FocusFirst();
        Closing += OnClosing;
        Closed += (_, _) => SecretBox.Clear();
    }

    private void FocusFirst()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!IsVisible || _busy)
            {
                return;
            }

            if (_isNew)
            {
                NameBox.Focus();
            }
            else
            {
                AccountBox.Focus();
                AccountBox.SelectAll();
            }
        }));
    }

    private void UpdateIconEditor()
    {
        IconPreview.Value = _icon;
        IconLabel.Text = IconText.Describe(_icon);
    }

    private void ChooseIcon_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var picker = new IconPickerWindow(_app, _icon);
        if (picker.ShowDialog() == true)
        {
            _icon = IconValue.Normalize(picker.SelectedIcon);
            UpdateIconEditor();
            HideError();
        }
    }

    private void UpdateKindPanels()
    {
        var isTotp = KindTotp.IsChecked == true;
        PeriodPanel.Visibility = isTotp ? Visibility.Visible : Visibility.Collapsed;
        CounterPanel.Visibility = isTotp ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Kind_Click(object sender, RoutedEventArgs e)
    {
        UpdateKindPanels();
        HideError();
    }

    private void Option_Click(object sender, RoutedEventArgs e)
    {
        HideError();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(UpdateKindPanels));
    }

    private long ReadCounter() =>
        long.TryParse((CounterBox.Text ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private void CounterMinus_Click(object sender, RoutedEventArgs e)
    {
        var value = ReadCounter();
        CounterBox.Text = (value > 0 ? value - 1 : 0).ToString(CultureInfo.InvariantCulture);
        CounterBox.CaretIndex = CounterBox.Text.Length;
    }

    private void CounterPlus_Click(object sender, RoutedEventArgs e)
    {
        var value = ReadCounter();
        CounterBox.Text = (value < long.MaxValue ? value + 1 : long.MaxValue).ToString(CultureInfo.InvariantCulture);
        CounterBox.CaretIndex = CounterBox.Text.Length;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var kind = KindHotp.IsChecked == true ? OtpKind.Hotp : OtpKind.Totp;
        var counter = 0L;
        if (kind == OtpKind.Hotp &&
            !long.TryParse((CounterBox.Text ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out counter))
        {
            ShowError("Counter must be a whole number of 0 or more.");
            CounterBox.Focus();
            CounterBox.SelectAll();
            return;
        }

        var candidate = _existing is not null ? _existing.Clone() : new AuthEntry();
        candidate.Name = NameBox.Text;
        candidate.Account = AccountBox.Text;
        candidate.Secret = SecretBox.Text;
        candidate.Kind = kind;
        candidate.Algorithm = AlgorithmCombo.SelectedIndex switch
        {
            1 => OtpAlgorithm.Sha256,
            2 => OtpAlgorithm.Sha512,
            _ => OtpAlgorithm.Sha1,
        };
        candidate.Digits = Digits8.IsChecked == true ? 8 : 6;
        candidate.Period = Period15.IsChecked == true ? 15 : Period60.IsChecked == true ? 60 : 30;
        candidate.Counter = kind == OtpKind.Hotp ? counter : 0;
        candidate.Icon = _icon;

        AuthEntryValidator.Normalize(candidate);
        if (!AuthEntryValidator.TryValidate(candidate, out var validationError))
        {
            ShowError(validationError);
            FocusForError(validationError);
            return;
        }

        SetBusy(true);
        HideError();
        try
        {
            var saved = await _app.SaveAuthAsync(candidate, _isNew);
            if (!saved)
            {
                ShowError(string.IsNullOrEmpty(_app.LastError) ? "The account could not be saved." : _app.LastError);
                return;
            }

            SecretBox.Clear();
            _allowClose = true;
            DialogResult = true;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void FocusForError(string error)
    {
        if (error.Contains("Account", StringComparison.OrdinalIgnoreCase))
        {
            AccountBox.Focus();
            AccountBox.SelectAll();
        }
        else if (error.Contains("Name", StringComparison.OrdinalIgnoreCase))
        {
            NameBox.Focus();
            NameBox.SelectAll();
        }
        else if (error.Contains("Counter", StringComparison.OrdinalIgnoreCase))
        {
            CounterBox.Focus();
            CounterBox.SelectAll();
        }
        else
        {
            SecretBox.FocusInput();
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        FormPanel.IsEnabled = !busy;
        SaveButton.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        SaveButtonText.Text = busy ? "Saving…" : _isNew ? "Add account" : "Save changes";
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
