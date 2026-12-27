using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Xuthenticator.App.Services;
using Xuthenticator.App.ViewModels;

namespace Xuthenticator.App.Views;

/// <summary>
/// Compact, non-activating card shown near a focused password field in another app. It never takes focus:
/// extended window styles and WM_MOUSEACTIVATE keep the foreground app active so typing and fill verification
/// continue to target the field the user clicked.
/// </summary>
public partial class PasswordFieldPromptWindow : Window
{
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExAppWindow = 0x00040000L;
    private const long WsExNoActivate = 0x08000000L;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;
    private const int VkShift = 0x10;
    private const double FallbackHeight = 180;

    private IntPtr _hwnd;
    private PixelBounds _lastBounds;

    public PasswordFieldPromptWindow()
    {
        InitializeComponent();
    }

    /// <summary>Raised when a saved password row is clicked. The flag is true for Shift+click (password only).</summary>
    public event Action<PasswordFieldPromptItem, bool>? EntryChosen;

    /// <summary>Raised when the close button dismisses the card.</summary>
    public event Action? Dismissed;

    /// <summary>Raised when the "Don't prompt in …" action is clicked.</summary>
    public event Action? ExcludeRequested;

    /// <summary>Shows or refreshes the card next to the given physical-pixel field bounds.</summary>
    public void Present(string windowTitle, string processName, IReadOnlyList<PasswordFieldPromptItem> items, PixelBounds fieldBounds)
    {
        _lastBounds = fieldBounds;
        var title = string.IsNullOrWhiteSpace(windowTitle) ? processName : windowTitle;
        TargetTitleText.Text = title;
        TargetTitleText.ToolTip = title;
        ExcludeText.Text = "Don't prompt in " + processName;
        RowsList.ItemsSource = items;
        HideErrorCore();
        SetBusy(false);

        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        UpdateLayout();
        PlaceWindow(fieldBounds);
        Opacity = 1;
    }

    /// <summary>Moves the visible card when the focused field moves (for example when the page scrolls).</summary>
    public void Reposition(PixelBounds fieldBounds)
    {
        _lastBounds = fieldBounds;
        if (IsVisible)
        {
            PlaceWindow(fieldBounds);
        }
    }

    /// <summary>Shows an inline error and re-fits the card inside the work area.</summary>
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
        PlaceWindow(_lastBounds);
    }

    /// <summary>Disables interaction while a password is being typed.</summary>
    public void SetBusy(bool busy)
    {
        if (busy)
        {
            HideErrorCore();
        }

        RowsList.IsEnabled = !busy;
        ExcludeButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
    }

    /// <summary>Hides the card and drops its item list; names are re-supplied on the next present.</summary>
    public void HidePrompt()
    {
        if (IsVisible)
        {
            Hide();
        }

        RowsList.ItemsSource = null;
        TargetTitleText.Text = string.Empty;
        TargetTitleText.ToolTip = null;
        ExcludeText.Text = "Don't prompt in this app";
        HideErrorCore();
        SetBusy(false);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        var exStyle = GetWindowLongPtr(_hwnd, GwlExStyle).ToInt64();
        exStyle = (exStyle | WsExNoActivate | WsExToolWindow) & ~WsExAppWindow;
        SetWindowLongPtr(_hwnd, GwlExStyle, new IntPtr(exStyle));
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }

        return IntPtr.Zero;
    }

    private void Entry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: PasswordFieldPromptItem item })
        {
            var passwordOnly = (GetAsyncKeyState(VkShift) & 0x8000) != 0;
            EntryChosen?.Invoke(item, passwordOnly);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Dismissed?.Invoke();

    private void Exclude_Click(object sender, RoutedEventArgs e) => ExcludeRequested?.Invoke();

    private void HideErrorCore()
    {
        ErrorText.Text = string.Empty;
        ErrorPanel.Visibility = Visibility.Collapsed;
    }

    private void PlaceWindow(PixelBounds fieldBounds)
    {
        if (_hwnd == IntPtr.Zero)
        {
            _hwnd = PromptWindowPlacement.GetHandle(this);
        }

        PromptWindowPlacement.Place(this, fieldBounds, FallbackHeight);
    }

    private static IntPtr GetWindowLongPtr(IntPtr hwnd, int index) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, index) : GetWindowLong32(hwnd, index);

    private static IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hwnd, index, value) : SetWindowLong32(hwnd, index, value);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern IntPtr GetWindowLong32(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern IntPtr SetWindowLong32(IntPtr hwnd, int index, IntPtr value);
}
