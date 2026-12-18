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
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;
    private const uint MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;

    private static readonly IntPtr HwndTopmost = new(-1);

    private IntPtr _hwnd;
    private PixelBounds _lastBounds;

    public PasswordFieldPromptWindow()
    {
        InitializeComponent();
    }

    /// <summary>Raised when a saved password row is clicked.</summary>
    public event Action<PasswordFieldPromptItem>? EntryChosen;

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
            EntryChosen?.Invoke(item);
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
        var hwnd = _hwnd != IntPtr.Zero ? _hwnd : new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var fieldRect = new RECT
        {
            Left = fieldBounds.X,
            Top = fieldBounds.Y,
            Right = fieldBounds.X + fieldBounds.Width,
            Bottom = fieldBounds.Y + fieldBounds.Height,
        };
        var monitor = MonitorFromRect(ref fieldRect, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
        {
            return;
        }

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
        {
            return;
        }

        var dpiX = 96u;
        var dpiY = 96u;
        if (GetDpiForMonitor(monitor, MdtEffectiveDpi, out var monitorDpiX, out var monitorDpiY) == 0 && monitorDpiX > 0 && monitorDpiY > 0)
        {
            dpiX = monitorDpiX;
            dpiY = monitorDpiY;
        }

        var scaleX = dpiX / 96.0;
        var scaleY = dpiY / 96.0;
        var widthDip = ActualWidth > 0 ? ActualWidth : Width;
        var heightDip = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;
        if (double.IsNaN(heightDip) || heightDip <= 0)
        {
            heightDip = 180;
        }

        var widthPx = (int)Math.Ceiling(widthDip * scaleX);
        var heightPx = (int)Math.Ceiling(heightDip * scaleY);
        var gap = (int)Math.Round(8 * scaleY);
        var pad = (int)Math.Round(8 * scaleX);

        var workLeft = info.rcWork.Left;
        var workTop = info.rcWork.Top;
        var workRight = info.rcWork.Right;
        var workBottom = info.rcWork.Bottom;
        var minX = workLeft + pad;
        var maxX = Math.Max(minX, workRight - pad - widthPx);
        var minY = workTop + pad;
        var maxY = Math.Max(minY, workBottom - pad - heightPx);

        // Prefer just below the field; fall back to above it, then to the roomier edge of the work area.
        var x = fieldBounds.X;
        var y = fieldBounds.Y + fieldBounds.Height + gap;
        if (y > maxY)
        {
            var above = fieldBounds.Y - gap - heightPx;
            if (above >= minY)
            {
                y = above;
            }
            else
            {
                var spaceBelow = workBottom - pad - (fieldBounds.Y + fieldBounds.Height);
                var spaceAbove = fieldBounds.Y - (workTop + pad);
                y = spaceBelow >= spaceAbove ? maxY : minY;
            }
        }

        x = Math.Clamp(x, minX, maxX);
        y = Math.Clamp(y, minY, maxY);
        _ = SetWindowPos(hwnd, HwndTopmost, x, y, 0, 0, SwpNoSize | SwpNoActivate);
    }

    private static IntPtr GetWindowLongPtr(IntPtr hwnd, int index) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, index) : GetWindowLong32(hwnd, index);

    private static IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hwnd, index, value) : SetWindowLong32(hwnd, index, value);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern IntPtr GetWindowLong32(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern IntPtr SetWindowLong32(IntPtr hwnd, int index, IntPtr value);
}
