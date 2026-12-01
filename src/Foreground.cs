using Playnite.SDK;
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace HomeShelves
{
    // Windows refuses focus changes from background apps unless the app just sent input itself.
    // A blank keyboard event satisfies that rule; borrowing the foreground app's input queue and an Alt tap are the fallbacks.
    internal struct KeyStroke
    {
        public ushort Vk;
        public bool Up;
        public KeyStroke(int vk, bool up) { Vk = (ushort)vk; Up = up; }
    }

    internal static class Foreground
    {
        private const int VK_MENU = 0x12;
        private static readonly ILogger _logger = LogManager.GetLogger();

        public static bool Bring(Window window)
        {
            if (window == null)
                return false;
            if (!window.IsVisible)
                window.Show();
            if (window.WindowState == WindowState.Minimized)
                window.WindowState = WindowState.Normal;
            return Bring(new WindowInteropHelper(window).Handle, window);
        }

        public static bool Bring(IntPtr handle, Window window = null)
        {
            if (handle == IntPtr.Zero)
                return false;

            SendBlankInput();
            SetForegroundWindow(handle);
            if (GetForegroundWindow() != handle)
            {
                var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
                var ownThread = GetCurrentThreadId();
                var attached = foregroundThread != ownThread && AttachThreadInput(ownThread, foregroundThread, true);
                try
                {
                    BringWindowToTop(handle);
                    SetForegroundWindow(handle);
                }
                finally
                {
                    if (attached)
                        AttachThreadInput(ownThread, foregroundThread, false);
                }
            }
            if (GetForegroundWindow() != handle)
            {
                keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
                keybd_event(VK_MENU, 0, 2, UIntPtr.Zero);
                SetForegroundWindow(handle);
            }

            window?.Activate();
            var ok = GetForegroundWindow() == handle;
            if (!ok && window != null)
            {
                // At least show it on top, even if Windows kept keyboard focus elsewhere.
                var topmost = window.Topmost;
                window.Topmost = true;
                window.Topmost = topmost;
            }
            if (!ok)
                _logger.Warn("Home Shelves: Windows didn't let Playnite take focus.");
            return ok;
        }

        // Sends key presses and releases as one injected sequence, so nothing gets in between them.
        internal static void SendKeys(params KeyStroke[] keys)
        {
            var inputs = new INPUT[keys.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                inputs[i].type = 1; // INPUT_KEYBOARD
                inputs[i].ki.wVk = keys[i].Vk;
                inputs[i].ki.dwFlags = keys[i].Up ? 2u : 0u; // KEYEVENTF_KEYUP
            }
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        // Types text as injected Unicode characters, whatever the keyboard layout.
        internal static void SendText(string text)
        {
            var inputs = new INPUT[text.Length * 2];
            for (var i = 0; i < text.Length; i++)
            {
                inputs[i * 2].type = 1;
                inputs[i * 2].ki.wScan = text[i];
                inputs[i * 2].ki.dwFlags = 4; // KEYEVENTF_UNICODE
                inputs[i * 2 + 1].type = 1;
                inputs[i * 2 + 1].ki.wScan = text[i];
                inputs[i * 2 + 1].ki.dwFlags = 4 | 2; // KEYEVENTF_UNICODE | KEYEVENTF_KEYUP
            }
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendBlankInput()
        {
            var inputs = new INPUT[1];
            inputs[0].type = 1; // INPUT_KEYBOARD, all other fields zero
            SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public KEYBDINPUT ki;
            // The union is as large as MOUSEINPUT, 8 bytes more than KEYBDINPUT on both x86 and x64.
            private readonly uint padding1;
            private readonly uint padding2;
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

        [DllImport("user32.dll")] private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    }
}
