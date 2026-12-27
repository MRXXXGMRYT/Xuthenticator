using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Xuthenticator.App.Services;

/// <summary>
/// Win32 placement and activation helpers shared by the floating password-field prompt windows.
/// </summary>
internal static class PromptWindowPlacement
{
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;
    private const uint MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;
    private const int SwRestore = 9;

    private static readonly IntPtr HwndTopmost = new(-1);

    public static IntPtr GetHandle(Window window)
    {
        if (window is null)
        {
            return IntPtr.Zero;
        }

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            hwnd = new WindowInteropHelper(window).EnsureHandle();
        }

        return hwnd;
    }

    /// <summary>
    /// Positions <paramref name="window"/> next to the physical-pixel field rectangle: below the field when it
    /// fits, otherwise above it, otherwise at the roomier edge of the monitor work area.
    /// </summary>
    public static void Place(Window window, PixelBounds fieldBounds, double fallbackHeight)
    {
        var hwnd = GetHandle(window);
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
        var widthDip = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
        var heightDip = window.ActualHeight > 0 ? window.ActualHeight : window.DesiredSize.Height;
        if (double.IsNaN(heightDip) || heightDip <= 0)
        {
            heightDip = fallbackHeight > 0 ? fallbackHeight : 180;
        }

        if (double.IsNaN(widthDip) || widthDip <= 0)
        {
            widthDip = window.Width;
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

    /// <summary>Brings an activatable window to the foreground, even when another process owns the foreground.</summary>
    public static void Activate(Window window) => ActivateHandle(GetHandle(window));

    /// <summary>Brings a top-level window to the foreground, even when another process owns the foreground.</summary>
    public static void ActivateHandle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var currentThread = GetCurrentThreadId();
        var foreground = GetForegroundWindow();
        var foregroundThread = foreground != IntPtr.Zero ? GetWindowThreadProcessId(foreground, out _) : 0;
        var targetThread = GetWindowThreadProcessId(hwnd, out _);
        var attachedForeground = false;
        var attachedTarget = false;
        try
        {
            if (foregroundThread != 0 && foregroundThread != currentThread)
            {
                attachedForeground = AttachThreadInput(currentThread, foregroundThread, true);
            }

            if (targetThread != 0 && targetThread != currentThread && targetThread != foregroundThread)
            {
                attachedTarget = AttachThreadInput(currentThread, targetThread, true);
            }

            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SwRestore);
            }

            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attachedTarget)
            {
                AttachThreadInput(currentThread, targetThread, false);
            }

            if (attachedForeground)
            {
                AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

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

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool attach);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hwnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
