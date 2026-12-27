using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Xuthenticator.App.Controls;
using Xuthenticator.Core.Icons;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Security;

namespace Xuthenticator.App.Views;

public partial class PasswordEditorWindow : Window
{
    private readonly AppController _app;
    private readonly PasswordEntry? _existing;
    private readonly bool _isNew;
    private readonly DispatcherTimer _appliedTimer;
    private readonly DispatcherTimer _copiedTimer;
    private string _icon = IconValue.Default;
    private bool _ready;
    private bool _busy;
    private bool _allowClose;
    private string _generated = string.Empty;
    private string? _autoFilled;
    private bool _generatedRevealed;

    public PasswordEditorWindow(AppController app, PasswordEntry? existing)
    {
        _app = app;
        _existing = existing;
        _isNew = existing is null;
        InitializeComponent();

        TitleText.Text = _isNew ? "Add password" : "Edit password";
        SaveButtonText.Text = _isNew ? "Save password" : "Save changes";
        DescriptionText.Text = "Update this saved login. Use the generator below to replace the password with a fresh, strong one.";
        DescriptionText.Visibility = _isNew ? Visibility.Collapsed : Visibility.Visible;

        _appliedTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        _appliedTimer.Tick += (_, _) =>
        {
            _appliedTimer.Stop();
            UseGeneratedText.Text = "Use password";
        };
        _copiedTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        _copiedTimer.Tick += (_, _) =>
        {
            _copiedTimer.Stop();
            ShowCopiedState(false);
        };

        if (existing is not null)
        {
            NameBox.Text = existing.Name;
            AccountBox.Text = existing.Account;
            PasswordBox.Text = existing.Password;
        }

        NameBox.TextChanged += (_, _) => HideError();
        AccountBox.TextChanged += (_, _) => HideError();
        PasswordBox.TextChanged += (_, _) => HideError();

        _icon = IconValue.Normalize(existing?.Icon);
        UpdateIconEditor();
        _ready = true;
        UpdateGenerator(autoFill: _isNew);

        Loaded += (_, _) => FocusFirst();
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            _appliedTimer.Stop();
            _copiedTimer.Stop();
            _generated = string.Empty;
            _autoFilled = null;
            PasswordBox.Clear();
        };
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

    // ------------------------------- Generator -------------------------------
    private PasswordOptions ReadOptions() => new()
    {
        Length = (int)Math.Round(LengthSlider.Value),
        IncludeUppercase = UpperCheck.IsChecked == true,
        IncludeLowercase = LowerCheck.IsChecked == true,
        IncludeDigits = DigitsCheck.IsChecked == true,
        IncludeSymbols = SymbolsCheck.IsChecked == true,
        ExcludeAmbiguous = AmbiguousCheck.IsChecked == true,
    };

    private void UpdateGenerator(bool autoFill)
    {
        LengthText.Text = $"{(int)Math.Round(LengthSlider.Value)} chars";

        var options = ReadOptions();
        var hasType = options.IncludeUppercase || options.IncludeLowercase || options.IncludeDigits || options.IncludeSymbols;
        if (!hasType)
        {
            _generated = string.Empty;
            GeneratorPreviewText.Text = "—";
            GeneratorStrength.Visibility = Visibility.Collapsed;
            GeneratorStrength.Password = string.Empty;
            GeneratorHintText.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            GeneratorHintText.Text = "Select at least one character type.";
            GeneratorHintText.Visibility = Visibility.Visible;
            RegenerateButton.IsEnabled = false;
            UseGeneratedButton.IsEnabled = false;
            CopyGeneratedButton.IsEnabled = false;
            GeneratorRevealButton.IsEnabled = false;
            return;
        }

        GeneratorHintText.Visibility = Visibility.Collapsed;
        GeneratorStrength.Visibility = Visibility.Visible;
        RegenerateButton.IsEnabled = true;
        UseGeneratedButton.IsEnabled = true;
        CopyGeneratedButton.IsEnabled = true;
        GeneratorRevealButton.IsEnabled = true;

        _generated = PasswordGenerator.Generate(options);

        // For new entries, keep the suggested password in sync with the password field until the user types their own.
        if (_isNew && autoFill &&
            (PasswordBox.Text.Length == 0 || string.Equals(PasswordBox.Text, _autoFilled, StringComparison.Ordinal)))
        {
            PasswordBox.Text = _generated;
            _autoFilled = _generated;
        }

        RenderGenerated();
    }

    private void RenderGenerated()
    {
        if (_generated.Length == 0)
        {
            GeneratorPreviewText.Text = "—";
            GeneratorStrength.Password = string.Empty;
        }
        else
        {
            GeneratorPreviewText.Text = _generatedRevealed ? _generated : new string('•', _generated.Length);
            GeneratorStrength.Password = _generated;
        }

        GeneratorEyeOpen.Visibility = _generatedRevealed ? Visibility.Collapsed : Visibility.Visible;
        GeneratorEyeClosed.Visibility = _generatedRevealed ? Visibility.Visible : Visibility.Collapsed;
        GeneratorRevealButton.ToolTip = _generatedRevealed ? "Hide suggested password" : "Show suggested password";
    }

    private void ResetAppliedLabel()
    {
        _appliedTimer.Stop();
        UseGeneratedText.Text = "Use password";
        _copiedTimer.Stop();
        ShowCopiedState(false);
    }

    private void ShowCopiedState(bool copied)
    {
        CopyGeneratedIcon.Visibility = copied ? Visibility.Collapsed : Visibility.Visible;
        CopyGeneratedCheck.Visibility = copied ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CopyGenerated_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _generated.Length == 0)
        {
            return;
        }

        _app.CopySecret(_generated, "Suggested password copied");
        ShowCopiedState(true);
        _copiedTimer.Stop();
        _copiedTimer.Start();
    }

    private void GeneratorOption_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready)
        {
            return;
        }

        ResetAppliedLabel();
        UpdateGenerator(autoFill: _isNew);
    }

    private void LengthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready)
        {
            return;
        }

        ResetAppliedLabel();
        UpdateGenerator(autoFill: _isNew);
    }

    private void Regenerate_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready || _busy)
        {
            return;
        }

        ResetAppliedLabel();
        UpdateGenerator(autoFill: _isNew);
    }

    private void GeneratorReveal_Click(object sender, RoutedEventArgs e)
    {
        if (_generated.Length == 0)
        {
            return;
        }

        _generatedRevealed = !_generatedRevealed;
        RenderGenerated();
    }

    private void UseGenerated_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _generated.Length == 0)
        {
            return;
        }

        PasswordBox.Text = _generated;
        _autoFilled = _generated;
        HideError();
        UseGeneratedText.Text = "Password applied";
        _appliedTimer.Stop();
        _appliedTimer.Start();
        PasswordBox.FocusInput();
    }

    // ------------------------------- Save -------------------------------
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var name = (NameBox.Text ?? string.Empty).Trim();
        var account = (AccountBox.Text ?? string.Empty).Trim();
        var password = PasswordBox.Text;

        if (name.Length > 128)
        {
            ShowError("Name must be 128 characters or fewer.");
            NameBox.Focus();
            NameBox.SelectAll();
            return;
        }

        if (account.Length == 0)
        {
            ShowError("Account is required.");
            AccountBox.Focus();
            return;
        }

        if (account.Length > 256)
        {
            ShowError("Account must be 256 characters or fewer.");
            AccountBox.Focus();
            AccountBox.SelectAll();
            return;
        }

        if (password.Length == 0)
        {
            ShowError("Password is required.");
            PasswordBox.FocusInput();
            return;
        }

        if (password.Length > 1024)
        {
            ShowError("Password must be 1024 characters or fewer.");
            PasswordBox.FocusInput();
            return;
        }

        var candidate = _existing is not null ? _existing.Clone() : new PasswordEntry();
        candidate.Name = name;
        candidate.Account = account;
        candidate.Password = password;
        candidate.Icon = _icon;

        SetBusy(true);
        HideError();
        try
        {
            var saved = await _app.SavePasswordAsync(candidate, _isNew);
            if (!saved)
            {
                ShowError(string.IsNullOrEmpty(_app.LastError) ? "The password could not be saved." : _app.LastError);
                return;
            }

            PasswordBox.Clear();
            _allowClose = true;
            DialogResult = true;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        FormPanel.IsEnabled = !busy;
        SaveButton.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        SaveButtonText.Text = busy ? "Saving…" : _isNew ? "Save password" : "Save changes";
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
