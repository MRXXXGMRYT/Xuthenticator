using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Xuthenticator.App.Services;

namespace Xuthenticator.App.Views;

public partial class LockView : UserControl
{
    private readonly AppController _app;
    private bool _busy;
    private int _failedAttempts;

    public LockView(AppController app)
    {
        _app = app;
        InitializeComponent();
        PasswordBox.TextChanged += (_, _) => HideError();
    }

    /// <summary>Clears the field, any previous error and revealed hints when the lock screen is shown.</summary>
    public void Reset()
    {
        SetBusy(false);
        PasswordBox.IsRevealed = false;
        PasswordBox.Clear();
        _failedAttempts = 0;
        HideError();
        ClearHints();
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

    private async void UnlockButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var password = PasswordBox.Text;
        if (password.Length == 0)
        {
            ShowError("Enter your master password.");
            PasswordBox.FocusInput();
            return;
        }

        SetBusy(true);
        HideError();
        try
        {
            var unlocked = await _app.UnlockAsync(password);
            if (!unlocked)
            {
                // Clear before showing the error: Clear() raises TextChanged, which hides the error panel.
                PasswordBox.Clear();
                ShowError(string.IsNullOrEmpty(_app.LastError) ? "Incorrect master password." : _app.LastError);
                if (_app.LastUnlockWasWrongPassword)
                {
                    _failedAttempts++;
                    ShowHints();
                }

                PasswordBox.FocusInput();
                return;
            }

            PasswordBox.Clear();
            _failedAttempts = 0;
            ClearHints();
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>Reveals one additional saved hint per wrong password, up to all configured hints.</summary>
    private void ShowHints()
    {
        HintList.Children.Clear();
        HintPanel.Visibility = Visibility.Collapsed;
        if (!_app.Settings.PasswordHintsEnabled)
        {
            return;
        }

        var hints = _app.Settings.PasswordHints
            .Select(hint => (hint ?? string.Empty).Trim())
            .Where(hint => hint.Length > 0)
            .Take(SettingsService.MaxPasswordHints)
            .ToList();
        if (hints.Count == 0)
        {
            return;
        }

        var revealCount = Math.Min(_failedAttempts, hints.Count);
        for (var i = 0; i < revealCount; i++)
        {
            var text = new TextBlock
            {
                Text = hints[i],
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, i == 0 ? 0 : 4, 0, 0),
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            AutomationProperties.SetAutomationId(text, $"LockHint{i + 1}");
            HintList.Children.Add(text);
        }

        HintPanel.Visibility = HintList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearHints()
    {
        HintList.Children.Clear();
        HintPanel.Visibility = Visibility.Collapsed;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        UnlockButton.IsEnabled = !busy;
        PasswordBox.IsEnabled = !busy;
        UnlockButtonText.Text = busy ? "Unlocking…" : "Unlock vault";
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
