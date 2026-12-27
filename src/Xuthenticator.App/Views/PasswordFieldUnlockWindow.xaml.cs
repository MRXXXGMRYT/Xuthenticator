using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Xuthenticator.App.Services;

namespace Xuthenticator.App.Views;

/// <summary>
/// Floating master-password prompt shown next to a focused password field in another app while the vault is locked.
/// It is activatable on purpose: the user types the master password here, and on success the service restores
/// focus to the field and swaps this window for the non-activating fill card.
/// </summary>
public partial class PasswordFieldUnlockWindow : Window
{
    private const double FallbackHeight = 250;
    private const long ActivationSettleMilliseconds = 250;
    private bool _busy;
    private bool _suppressDeactivate;
    private long _presentedAt;
    private PixelBounds _lastBounds;

    public PasswordFieldUnlockWindow()
    {
        InitializeComponent();
        PasswordBox.TextChanged += (_, _) => HideErrorCore();
        PreviewKeyDown += OnPreviewKeyDown;
        Closed += (_, _) => ClearFields();
    }

    /// <summary>Verifies the master password. Return null on success, or an error message to keep the window open.</summary>
    public Func<string, Task<string?>>? SubmitHandler { get; set; }

    /// <summary>Raised when the user dismisses the window (close button, Esc or clicking outside).</summary>
    public event Action? Dismissed;

    /// <summary>Shows or refreshes the prompt next to the given physical-pixel field bounds.</summary>
    public void Present(string windowTitle, string processName, PixelBounds fieldBounds)
    {
        _lastBounds = fieldBounds;
        UpdateTarget(windowTitle, processName);
        PasswordBox.Clear();
        HideErrorCore();
        SetBusy(false);

        // Showing and activating a topmost window while another process owns the foreground can raise a transient
        // Deactivated event before the window has settled. Ignore it so the prompt does not dismiss itself at once.
        _presentedAt = Environment.TickCount64;
        _suppressDeactivate = true;
        try
        {
            if (!IsVisible)
            {
                Opacity = 0;
                Show();
            }

            UpdateLayout();
            PromptWindowPlacement.Place(this, fieldBounds, FallbackHeight);
            Opacity = 1;
            PromptWindowPlacement.Activate(this);
            FocusInput();
        }
        finally
        {
            _suppressDeactivate = false;
        }
    }

    /// <summary>Updates the target caption without clearing what the user already typed.</summary>
    public void UpdateTarget(string windowTitle, string processName)
    {
        var title = string.IsNullOrWhiteSpace(windowTitle) ? processName : windowTitle;
        TargetTitleText.Text = title;
        TargetTitleText.ToolTip = title;
    }

    /// <summary>Moves the visible prompt when the focused password field moves (for example when the page scrolls).</summary>
    public void Reposition(PixelBounds fieldBounds)
    {
        _lastBounds = fieldBounds;
        if (IsVisible)
        {
            PromptWindowPlacement.Place(this, fieldBounds, FallbackHeight);
        }
    }

    /// <summary>Shows an inline error and re-fits the window inside the work area.</summary>
    public void ShowError(string message)
    {
        if (!IsVisible)
        {
            return;
        }

        ErrorText.Text = message;
        ErrorPanel.Visibility = Visibility.Visible;
        SetBusy(false);
        UpdateLayout();
        PromptWindowPlacement.Place(this, _lastBounds, FallbackHeight);
    }

    /// <summary>Disables interaction while the master password is being verified.</summary>
    public void SetBusy(bool busy)
    {
        _busy = busy;
        if (busy)
        {
            HideErrorCore();
        }

        PasswordBox.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        SubmitButton.IsEnabled = !busy;
        SubmitButtonText.Text = busy ? "Unlocking…" : "Unlock";
    }

    /// <summary>Hides the prompt without raising <see cref="Dismissed"/> and wipes the typed password.</summary>
    public void ClearAndHide()
    {
        _suppressDeactivate = true;
        try
        {
            if (IsVisible)
            {
                Hide();
            }

            ClearFields();
            HideErrorCore();
            SetBusy(false);
            UpdateTarget(string.Empty, string.Empty);
        }
        finally
        {
            _suppressDeactivate = false;
        }
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (!_suppressDeactivate && !_busy && IsVisible &&
            Environment.TickCount64 - _presentedAt >= ActivationSettleMilliseconds)
        {
            Dismissed?.Invoke();
        }
    }

    private void FocusInput()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (IsVisible && !_busy)
            {
                PasswordBox.FocusInput();
            }
        }));
    }

    private void ClearFields()
    {
        PasswordBox.Clear();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Dismissed?.Invoke();
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = SubmitAsync();
        }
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
        if (password.Length == 0)
        {
            ShowError("Enter your master password.");
            FocusInput();
            return;
        }

        if (SubmitHandler is null)
        {
            return;
        }

        SetBusy(true);
        HideErrorCore();
        string? error;
        try
        {
            error = await SubmitHandler(password);
        }
        catch (Exception ex)
        {
            error = string.IsNullOrWhiteSpace(ex.Message) ? "The vault could not be unlocked." : ex.Message;
        }

        if (!string.IsNullOrEmpty(error))
        {
            ShowError(error);
            FocusInput();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy)
        {
            Dismissed?.Invoke();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy)
        {
            Dismissed?.Invoke();
        }
    }

    private void HideErrorCore()
    {
        ErrorText.Text = string.Empty;
        ErrorPanel.Visibility = Visibility.Collapsed;
    }
}
