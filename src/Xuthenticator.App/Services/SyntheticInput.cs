using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

namespace Xuthenticator.App.Services;

/// <summary>
/// Types a saved account/username and password into the already-focused, verified fields using SendInput only.
/// Nothing is written to or read from the clipboard, no keyboard hook is installed, and the foreground
/// window and focused element are re-verified immediately before any input is sent.
/// </summary>
internal static class SyntheticInput
{
    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint KeyEventUnicode = 0x0004;
    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;
    private const ushort VkControl = 0x11;
    private const ushort VkA = 0x41;
    private const ushort ScanControl = 0x1D;
    private const ushort ScanA = 0x1E;
    private const int MaxCharactersPerBatch = 32;
    private const double RectTolerance = 12;
    private const double FieldFocusTolerance = 28;
    private const int ModifierReleaseTimeoutMilliseconds = 2500;
    private const uint EmSetSel = 0x00B1;
    private const uint SmtoAbortIfHung = 0x0002;

    private const string BlockedMessage =
        "Windows blocked typing into this field. Elevated apps and some secure fields cannot be filled.";

    private const string SelectFailedMessage =
        "Could not select the existing text in this password field. Click the field and try again.";

    private static readonly int[] ModifierKeys = [0x10, 0x11, 0x12, 0x5B, 0x5C];

#pragma warning disable CS0649 // Interop layout fields that are never written directly.
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }
#pragma warning restore CS0649

    /// <summary>
    /// Replaces the contents of <paramref name="target"/> with <paramref name="password"/>. When
    /// <paramref name="account"/> is supplied and the target has a detected account field, that field is filled
    /// first on a best-effort basis; the password is always filled last.
    /// Must be called from a background thread; UIA calls may block briefly while the target app responds.
    /// </summary>
    public static (bool Ok, string Error) TryFill(PasswordPromptTarget target, string password, string? account = null)
    {
        if (string.IsNullOrEmpty(password))
        {
            return (false, "This saved password is empty.");
        }

        // Shift+click on the prompt row fills the password only; wait for the click's modifiers to be released.
        if (!WaitForModifiersReleased(ModifierReleaseTimeoutMilliseconds))
        {
            return (false, "Release Shift, Ctrl, Alt and the Windows key, then try again.");
        }

        try
        {
            if (!EnsureTargetForeground(target))
            {
                return (false, "The window lost focus. Click the password field and try again.");
            }

            if (!IsTargetStillFocused(target))
            {
                return (false, "The password field lost focus. Click the field and try again.");
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ElementNotAvailableException)
        {
            return (false, "Could not access the password field. Click the field and try again.");
        }

        var size = Marshal.SizeOf<INPUT>();

        if (!string.IsNullOrEmpty(account) && target.AccountField is not null)
        {
            try
            {
                _ = TryFillAccount(target, target.AccountField, account, size);
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ElementNotAvailableException or ElementNotEnabledException)
            {
                // Account filling is best-effort; the password fill below still runs.
            }

            Thread.Sleep(60);
            if (GetForegroundWindow() != target.WindowHandle)
            {
                return (false, "The window lost focus. Click the password field and try again.");
            }

            if (!EnsurePasswordFocus(target))
            {
                return (false, "The password field lost focus. Click the field and try again.");
            }
        }

        if (IsNativeEditClass(target.FieldClassName))
        {
            // Classic EDIT, RichEdit and WinForms text boxes do not reliably handle Ctrl+A.
            // EM_SETSEL(0, -1) selects their full contents without reading the field.
            if (target.FieldHandle == IntPtr.Zero ||
                SendMessageTimeout(target.FieldHandle, EmSetSel, IntPtr.Zero, new IntPtr(-1), SmtoAbortIfHung, 500, out _) == IntPtr.Zero)
            {
                return (false, SelectFailedMessage);
            }
        }
        else if (!SendCtrlA(size))
        {
            return (false, BlockedMessage);
        }

        Thread.Sleep(30);
        if (GetForegroundWindow() != target.WindowHandle)
        {
            return (false, "The window lost focus. Click the password field and try again.");
        }

        if (!TypeUnicode(password, size))
        {
            return (false, BlockedMessage);
        }

        return (true, string.Empty);
    }

    /// <summary>
    /// Brings the target window back to the foreground and puts keyboard focus back into its password field
    /// after the floating unlock prompt took focus. Best-effort; never throws for UIA failures.
    /// </summary>
    public static void RestoreFocus(PasswordPromptTarget target)
    {
        try
        {
            PromptWindowPlacement.ActivateHandle(target.WindowHandle);
            Thread.Sleep(40);
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (GetForegroundWindow() == target.WindowHandle && EnsurePasswordFocus(target))
                {
                    return;
                }

                PromptWindowPlacement.ActivateHandle(target.WindowHandle);
                Thread.Sleep(50);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ElementNotAvailableException)
        {
            // Best effort; the fill step re-verifies focus before typing.
        }
    }

    private static bool TryFillAccount(PasswordPromptTarget target, PromptFieldInfo field, string account, int size)
    {
        if (!EnsureAccountFocus(field, target.WindowHandle))
        {
            return false;
        }

        if (IsNativeEditClass(field.ClassName))
        {
            if (field.Handle == IntPtr.Zero ||
                SendMessageTimeout(field.Handle, EmSetSel, IntPtr.Zero, new IntPtr(-1), SmtoAbortIfHung, 500, out _) == IntPtr.Zero)
            {
                return false;
            }
        }
        else if (!SendCtrlA(size))
        {
            return false;
        }

        Thread.Sleep(20);
        if (!TypeUnicode(account, size))
        {
            return false;
        }

        // Queued keystrokes are processed asynchronously by the target app. Wait until the account field shows the
        // complete value before moving focus to the password field, otherwise slow targets drop the trailing keys.
        WaitForAccountInput(account, 1500);
        return true;
    }

    private static void WaitForAccountInput(string expected, int timeoutMilliseconds)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < timeoutMilliseconds)
        {
            try
            {
                var focused = AutomationElement.FocusedElement;
                if (focused is not null)
                {
                    var current = focused.Current;
                    if (current.IsPassword)
                    {
                        return;
                    }

                    if (focused.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) &&
                        pattern is ValuePattern valuePattern)
                    {
                        if (string.Equals(valuePattern.Current.Value, expected, StringComparison.Ordinal))
                        {
                            return;
                        }
                    }
                    else
                    {
                        // The field does not expose its text; give the target a moment to drain the queued input.
                        Thread.Sleep(Math.Min(200, timeoutMilliseconds));
                        return;
                    }
                }
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or ElementNotEnabledException or COMException or InvalidOperationException)
            {
                // The element can be briefly unavailable; keep polling until the timeout.
            }

            Thread.Sleep(25);
        }
    }

    private static bool EnsurePasswordFocus(PasswordPromptTarget target)
    {
        var element = FindPasswordElement(target);
        if (TryFocusVerified(element, target.Bounds, password: true))
        {
            return true;
        }

        if (GetForegroundWindow() == target.WindowHandle)
        {
            ClickAt(target.Bounds.X + target.Bounds.Width / 2, target.Bounds.Y + target.Bounds.Height / 2);
            Thread.Sleep(80);
            return CheckFieldFocus(target.Bounds, password: true, RectTolerance);
        }

        return false;
    }

    private static bool EnsureAccountFocus(PromptFieldInfo field, IntPtr windowHandle)
    {
        var element = FindAccountElement(field);
        if (TryFocusVerified(element, field.Bounds, password: false))
        {
            return true;
        }

        if (GetForegroundWindow() == windowHandle)
        {
            ClickAt(field.Bounds.X + field.Bounds.Width / 2, field.Bounds.Y + field.Bounds.Height / 2);
            Thread.Sleep(80);
            return CheckFieldFocus(field.Bounds, password: false, FieldFocusTolerance);
        }

        return false;
    }

    private static bool TryFocusVerified(AutomationElement? element, PixelBounds bounds, bool password)
    {
        if (element is null)
        {
            return false;
        }

        try
        {
            var current = element.Current;
            if (!current.IsEnabled || !current.IsKeyboardFocusable)
            {
                return false;
            }

            element.SetFocus();
            Thread.Sleep(50);
            return CheckFieldFocus(bounds, password, password ? RectTolerance : FieldFocusTolerance);
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or ElementNotEnabledException or COMException or InvalidOperationException)
        {
            return false;
        }
    }

    private static AutomationElement? FindPasswordElement(PasswordPromptTarget target)
    {
        try
        {
            if (target.FieldHandle != IntPtr.Zero)
            {
                var fromHandle = AutomationElement.FromHandle(target.FieldHandle);
                if (fromHandle is not null)
                {
                    var current = fromHandle.Current;
                    if (current.IsPassword && MatchesBounds(current.BoundingRectangle, target.Bounds, FieldFocusTolerance))
                    {
                        return fromHandle;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
        {
            // Fall through to the point query.
        }

        try
        {
            var point = CenterPoint(target.Bounds);
            var element = AutomationElement.FromPoint(point);
            for (var depth = 0; element is not null && depth <= 4; depth++)
            {
                var current = element.Current;
                if (current.IsPassword && MatchesBounds(current.BoundingRectangle, target.Bounds, FieldFocusTolerance))
                {
                    return element;
                }

                element = TreeWalker.ControlViewWalker.GetParent(element);
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
        {
            // Not found through UI Automation.
        }

        return null;
    }

    private static AutomationElement? FindAccountElement(PromptFieldInfo field)
    {
        try
        {
            if (field.Handle != IntPtr.Zero)
            {
                var fromHandle = AutomationElement.FromHandle(field.Handle);
                if (fromHandle is not null && IsExpectedAccountElement(fromHandle, field.Bounds))
                {
                    return fromHandle;
                }
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
        {
            // Fall through to the point query.
        }

        try
        {
            var point = CenterPoint(field.Bounds);
            var element = AutomationElement.FromPoint(point);
            for (var depth = 0; element is not null && depth <= 4; depth++)
            {
                if (IsExpectedAccountElement(element, field.Bounds))
                {
                    return element;
                }

                element = TreeWalker.ControlViewWalker.GetParent(element);
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
        {
            // Not found through UI Automation.
        }

        return null;
    }

    private static bool IsExpectedAccountElement(AutomationElement element, PixelBounds bounds)
    {
        try
        {
            var current = element.Current;
            if (current.IsPassword || !current.IsEnabled)
            {
                return false;
            }

            if (!current.ControlType.Equals(ControlType.Edit))
            {
                return false;
            }

            return MatchesBounds(current.BoundingRectangle, bounds, FieldFocusTolerance);
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
        {
            return false;
        }
    }

    private static Point CenterPoint(PixelBounds bounds) =>
        new(bounds.X + bounds.Width / 2.0, bounds.Y + bounds.Height / 2.0);

    private static bool MatchesBounds(Rect rect, PixelBounds bounds, double tolerance)
    {
        if (rect.IsEmpty)
        {
            return false;
        }

        return Math.Abs(rect.X - bounds.X) <= tolerance
            && Math.Abs(rect.Y - bounds.Y) <= tolerance
            && Math.Abs(rect.Width - bounds.Width) <= tolerance
            && Math.Abs(rect.Height - bounds.Height) <= tolerance;
    }

    private static bool IsNativeEditClass(string className)
    {
        if (className.Length == 0)
        {
            return false;
        }

        return className.Equals("Edit", StringComparison.OrdinalIgnoreCase)
            || className.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase)
            || className.StartsWith("WindowsForms10.EDIT", StringComparison.OrdinalIgnoreCase);
    }

    private static bool CheckFieldFocus(PixelBounds bounds, bool password, double tolerance)
    {
        try
        {
            var element = AutomationElement.FocusedElement;
            if (element is null)
            {
                return false;
            }

            var current = element.Current;
            if (current.IsPassword != password || current.IsOffscreen)
            {
                return false;
            }

            return MatchesBounds(current.BoundingRectangle, bounds, tolerance);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ElementNotAvailableException or ElementNotEnabledException)
        {
            return false;
        }
    }

    private static bool IsTargetStillFocused(PasswordPromptTarget target) =>
        CheckFieldFocus(target.Bounds, password: true, RectTolerance);

    private static bool WaitForModifiersReleased(int timeoutMilliseconds)
    {
        var stopwatch = Stopwatch.StartNew();
        while (AnyModifierDown())
        {
            if (stopwatch.ElapsedMilliseconds >= timeoutMilliseconds)
            {
                return false;
            }

            Thread.Sleep(25);
        }

        return true;
    }

    private static bool EnsureTargetForeground(PasswordPromptTarget target)
    {
        if (GetForegroundWindow() == target.WindowHandle)
        {
            return true;
        }

        PromptWindowPlacement.ActivateHandle(target.WindowHandle);
        for (var attempt = 0; attempt < 6; attempt++)
        {
            Thread.Sleep(25);
            if (GetForegroundWindow() == target.WindowHandle)
            {
                return true;
            }
        }

        return false;
    }

    private static bool AnyModifierDown()
    {
        foreach (var key in ModifierKeys)
        {
            if ((GetAsyncKeyState(key) & 0x8000) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool SendCtrlA(int size)
    {
        var selectAll = new[]
        {
            KeyboardInput(VkControl, ScanControl, 0),
            KeyboardInput(VkA, ScanA, 0),
            KeyboardInput(VkA, ScanA, KeyEventKeyUp),
            KeyboardInput(VkControl, ScanControl, KeyEventKeyUp),
        };
        return SendInput((uint)selectAll.Length, selectAll, size) == selectAll.Length;
    }

    private static bool TypeUnicode(string text, int size)
    {
        // Type as Unicode characters so layout and dead keys do not alter the saved value.
        var index = 0;
        while (index < text.Length)
        {
            var count = Math.Min(MaxCharactersPerBatch, text.Length - index);
            if (index + count < text.Length && char.IsHighSurrogate(text[index + count - 1]))
            {
                count = count > 1 ? count - 1 : count + 1;
            }

            var batch = new INPUT[count * 2];
            for (var i = 0; i < count; i++)
            {
                var ch = text[index + i];
                batch[i * 2] = KeyboardInput(0, ch, KeyEventUnicode);
                batch[i * 2 + 1] = KeyboardInput(0, ch, KeyEventUnicode | KeyEventKeyUp);
            }

            if (SendInput((uint)batch.Length, batch, size) != batch.Length)
            {
                return false;
            }

            index += count;
            if (index < text.Length)
            {
                Thread.Sleep(3);
            }
        }

        return true;
    }

    private static void ClickAt(int x, int y)
    {
        _ = SetCursorPos(x, y);
        Thread.Sleep(15);
        var size = Marshal.SizeOf<INPUT>();
        var inputs = new[]
        {
            MouseInput(MouseEventLeftDown),
            MouseInput(MouseEventLeftUp),
        };
        _ = SendInput((uint)inputs.Length, inputs, size);
    }

    private static INPUT KeyboardInput(ushort vk, ushort scan, uint flags) => new()
    {
        type = InputKeyboard,
        U = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                wScan = scan,
                dwFlags = flags,
                time = 0,
                dwExtraInfo = IntPtr.Zero,
            },
        },
    };

    private static INPUT MouseInput(uint flags) => new()
    {
        type = InputMouse,
        U = new InputUnion
        {
            mi = new MOUSEINPUT
            {
                dx = 0,
                dy = 0,
                mouseData = 0,
                dwFlags = flags,
                time = 0,
                dwExtraInfo = IntPtr.Zero,
            },
        },
    };

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, [In] INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        IntPtr wParam,
        IntPtr lParam,
        uint flags,
        uint timeout,
        out IntPtr result);
}
