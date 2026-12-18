using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Xuthenticator.App.Services;

/// <summary>
/// Types a saved password into the already-focused, verified password field using SendInput only.
/// Nothing is written to or read from the clipboard, no keyboard hook is installed, and the foreground
/// window and focused element are re-verified immediately before any input is sent.
/// </summary>
internal static class SyntheticInput
{
    private const uint InputKeyboard = 1;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint KeyEventUnicode = 0x0004;
    private const ushort VkControl = 0x11;
    private const ushort VkA = 0x41;
    private const ushort ScanControl = 0x1D;
    private const ushort ScanA = 0x1E;
    private const int MaxCharactersPerBatch = 32;
    private const double RectTolerance = 12;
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
    /// Replaces the contents of <paramref name="target"/> with <paramref name="password"/>.
    /// Must be called from a background thread; UIA calls may block briefly while the target app responds.
    /// </summary>
    public static (bool Ok, string Error) TryFill(PasswordPromptTarget target, string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return (false, "This saved password is empty.");
        }

        try
        {
            if (GetForegroundWindow() != target.WindowHandle)
            {
                return (false, "The window lost focus. Click the password field and try again.");
            }

            if (!IsTargetStillFocused(target))
            {
                return (false, "The password field lost focus. Click the field and try again.");
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return (false, "Could not access the password field. Click the field and try again.");
        }

        if (AnyModifierDown())
        {
            return (false, "Release Shift, Ctrl, Alt and the Windows key, then try again.");
        }

        var size = Marshal.SizeOf<INPUT>();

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
        else
        {
            // Ctrl+A selects whatever is already in browser and custom fields so the typed password replaces it.
            var selectAll = new[]
            {
                KeyboardInput(VkControl, ScanControl, 0),
                KeyboardInput(VkA, ScanA, 0),
                KeyboardInput(VkA, ScanA, KeyEventKeyUp),
                KeyboardInput(VkControl, ScanControl, KeyEventKeyUp),
            };
            if (SendInput((uint)selectAll.Length, selectAll, size) != selectAll.Length)
            {
                return (false, BlockedMessage);
            }
        }

        Thread.Sleep(30);
        if (GetForegroundWindow() != target.WindowHandle)
        {
            return (false, "The window lost focus. Click the password field and try again.");
        }

        // Type the password as Unicode characters so layout and dead keys do not alter it.
        var index = 0;
        while (index < password.Length)
        {
            var count = Math.Min(MaxCharactersPerBatch, password.Length - index);
            if (index + count < password.Length && char.IsHighSurrogate(password[index + count - 1]))
            {
                count = count > 1 ? count - 1 : count + 1;
            }

            var batch = new INPUT[count * 2];
            for (var i = 0; i < count; i++)
            {
                var ch = password[index + i];
                batch[i * 2] = KeyboardInput(0, ch, KeyEventUnicode);
                batch[i * 2 + 1] = KeyboardInput(0, ch, KeyEventUnicode | KeyEventKeyUp);
            }

            if (SendInput((uint)batch.Length, batch, size) != batch.Length)
            {
                return (false, BlockedMessage);
            }

            index += count;
            if (index < password.Length)
            {
                Thread.Sleep(3);
            }
        }

        return (true, string.Empty);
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

    private static bool IsTargetStillFocused(PasswordPromptTarget target)
    {
        var element = AutomationElement.FocusedElement;
        if (element is null)
        {
            return false;
        }

        var current = element.Current;
        if (!current.IsPassword || current.IsOffscreen)
        {
            return false;
        }

        var rect = current.BoundingRectangle;
        if (rect.IsEmpty)
        {
            return false;
        }

        return Math.Abs(rect.X - target.Bounds.X) <= RectTolerance
            && Math.Abs(rect.Y - target.Bounds.Y) <= RectTolerance
            && Math.Abs(rect.Width - target.Bounds.Width) <= RectTolerance
            && Math.Abs(rect.Height - target.Bounds.Height) <= RectTolerance;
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

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, [In] INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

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
