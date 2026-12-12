using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace HomeShelves
{
    // Lets Win work as normal, but once you start typing while the Start menu is open, it closes Start,
    // brings Playnite forward on Home and types into Home's search instead. Ctrl, Alt and Win keep their usual shortcuts.
    internal class WinKeySearch : IDisposable
    {
        // Start menu processes on Windows 10/11. If neither runs, typing can't be redirected and the user is told.
        private static readonly string[] StartProcesses = { "StartMenuExperienceHost", "SearchHost" };

        private const int WH_KEYBOARD_LL = 13;
        private const int WH_MOUSE_LL = 14;
        private const int WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_MBUTTONDOWN = 0x0207;
        private const int VK_TAB = 0x09, VK_BACK = 0x08, VK_RETURN = 0x0D, VK_SPACE = 0x20, VK_UP = 0x26, VK_DOWN = 0x28;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const uint WM_QUIT = 0x0012;
        private const int LLKHF_INJECTED = 0x10;
        private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_ESCAPE = 0x1B;
        private static readonly TimeSpan RedirectWindow = TimeSpan.FromSeconds(2);

        private static readonly ILogger _logger = LogManager.GetLogger();
        private readonly HomeShelvesPlugin _plugin;
        private readonly LowLevelKeyboardProc _proc;
        private readonly LowLevelKeyboardProc _mouseProc;
        private IntPtr _mouseHook = IntPtr.Zero;

        // The quick search window while it's open. Windows often won't let it take keyboard focus from the app
        // behind the Start menu (a game, say), so while it's open but not focused, its keys are taken here
        // and a click outside it closes it.
        private volatile IntPtr _quickSearchHandle = IntPtr.Zero;

        // The quick search's window while it's showing. Once it closes, keys typed in Start start a new search instead of
        // being carried over to it.
        internal IntPtr QuickSearchHandle
        {
            get => _quickSearchHandle;
            set
            {
                _quickSearchHandle = value;
                if (value == IntPtr.Zero)
                    _redirectingUntil = DateTime.MinValue;
            }
        }

        // Which features use the hook: Start menu typing, and Win+D showing Playnite.
        internal volatile bool SearchEnabled;
        internal volatile bool HomeKeyEnabled;
        // Set after handing text to Windows search, until the Start menu closes.
        internal volatile bool WindowsSearchActive;
        private bool _homeKeyHeld;
        private int _winHeld;            // the Win key physically held, or 0
        private bool _winReleasedEarly;  // Win already released for Windows while still physically held
        private const int VK_D = 0x44, VK_MASK = 0xE8, WM_KEYUP = 0x0101, WM_SYSKEYUP = 0x0105;
        private readonly Dictionary<uint, string> _processNames = new Dictionary<uint, string>();
        private readonly uint _ownProcessId = (uint)Process.GetCurrentProcess().Id;
        private IntPtr _hook = IntPtr.Zero;
        private Thread _thread;
        private uint _threadId;
        private DateTime _redirectingUntil = DateTime.MinValue;

        public WinKeySearch(HomeShelvesPlugin plugin)
        {
            _plugin = plugin;
            _proc = HookCallback;
            _mouseProc = MouseCallback;
        }

        // Returns false, with the reason, when the redirect can't work on this PC.
        // The hook runs on its own thread so a busy Playnite UI never delays keyboard input elsewhere.
        public bool Start(out string problem)
        {
            problem = null;
            if (_thread != null)
                return true;

            var ready = new ManualResetEventSlim();
            var error = 0;
            _thread = new Thread(() =>
            {
                _threadId = GetCurrentThreadId();
                // Mouse hook positions and window rectangles are both in physical pixels only on a per-monitor DPI aware thread.
                try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
                using (var module = Process.GetCurrentProcess().MainModule)
                {
                    _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(module.ModuleName), 0);
                    if (_hook != IntPtr.Zero)
                    {
                        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, GetModuleHandle(module.ModuleName), 0);
                        if (_mouseHook == IntPtr.Zero)
                            _logger.Warn("Home Shelves: Windows refused the mouse hook (error " + Marshal.GetLastWin32Error() + "); clicking outside the quick search won't close it.");
                    }
                }
                if (_hook == IntPtr.Zero)
                    error = Marshal.GetLastWin32Error();
                ready.Set();
                if (_hook == IntPtr.Zero)
                    return;

                while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
                UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
                if (_mouseHook != IntPtr.Zero)
                    UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            })
            { IsBackground = true, Name = "HomeShelves Win-key search" };
            _thread.Start();
            ready.Wait(TimeSpan.FromSeconds(5));

            if (_hook == IntPtr.Zero)
            {
                _thread = null;
                problem = "Windows refused the keyboard hook (error " + error + ")";
                return false;
            }
            return true;
        }

        public void Stop()
        {
            if (_thread == null)
                return;
            PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _thread.Join(TimeSpan.FromSeconds(2));
            _thread = null;
        }

        public void Dispose() => Stop();

        public bool IsRunning => _thread != null;

        // Why Start menu typing can't be redirected on this PC, or null when it can.
        public static string StartMenuProblem() =>
            StartProcesses.Any(p => Process.GetProcessesByName(p).Length > 0)
                ? null
                : "none of the Start menu processes it looks for (" + string.Join(", ", StartProcesses) + ") are running on this version of Windows";

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0)
                {
                    var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    var down = wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN;
                    var up = wParam == (IntPtr)WM_KEYUP || wParam == (IntPtr)WM_SYSKEYUP;
                    if ((info.flags & LLKHF_INJECTED) == 0)
                    {
                        if (WinKeys(info.vkCode, down, up))
                            return (IntPtr)1;
                        if (down)
                        {
                            CloseQuickSearchOnSwitch(info.vkCode);
                            if (TakeForQuickSearch(info.vkCode) || (SearchEnabled && Handle(info.vkCode)))
                                return (IntPtr)1;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                _logger.Error(e, "Home Shelves: Win-key search hook failed");
            }
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        private IntPtr MouseCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                var window = QuickSearchHandle;
                var message = (int)wParam;
                if (nCode >= 0 && window != IntPtr.Zero && (message == WM_LBUTTONDOWN || message == WM_RBUTTONDOWN || message == WM_MBUTTONDOWN))
                {
                    var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    if (GetWindowRect(window, out var r) && (info.ptX < r.Left || info.ptX >= r.Right || info.ptY < r.Top || info.ptY >= r.Bottom))
                        Application.Current.Dispatcher.BeginInvoke(new Action(_plugin.CloseQuickSearch));
                }
            }
            catch (Exception e)
            {
                _logger.Error(e, "Home Shelves: quick search mouse hook failed");
            }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        // Win+D shows Playnite instead of the desktop. True when the key was taken.
        //
        // Showing Playnite injects input to get past Windows' focus rules, and while Windows still sees Win held,
        // that input counts as a Win shortcut and opens the Start menu. So on Win+D, Win is released for Windows
        // straight away, after an unused key so the release itself doesn't open Start either. The real release
        // that follows later is then swallowed.
        private bool WinKeys(int vk, bool down, bool up)
        {
            if (vk == VK_LWIN || vk == VK_RWIN)
            {
                if (down)
                {
                    // A fresh press of Win, with the Start menu closed, starts over: typing goes to Playnite again.
                    if (_winHeld == 0 && WindowsSearchActive && !StartMenuInFront())
                        WindowsSearchActive = false;
                    if (_winHeld == 0)
                        _winHeld = vk;
                    return _winReleasedEarly; // repeats of a held key mustn't press it again for Windows
                }
                if (up)
                {
                    _winHeld = 0;
                    if (_winReleasedEarly)
                    {
                        _winReleasedEarly = false;
                        return true;
                    }
                }
                return false;
            }

            if (vk == VK_D)
            {
                if (up && _homeKeyHeld)
                {
                    _homeKeyHeld = false;
                    return true;
                }
                if (down && HomeKeyEnabled && _winHeld != 0 && !IsDown(VK_SHIFT) && !IsDown(VK_CONTROL) && !IsDown(VK_MENU))
                {
                    if (!_homeKeyHeld) // holding D repeats the key; only the first press counts
                    {
                        _homeKeyHeld = true;
                        if (!_winReleasedEarly)
                        {
                            Foreground.SendKeys(new KeyStroke(VK_MASK, false), new KeyStroke(VK_MASK, true), new KeyStroke(_winHeld, true));
                            _winReleasedEarly = true;
                        }
                        Application.Current.Dispatcher.BeginInvoke(new Action(_plugin.ToggleHome));
                    }
                    return true;
                }
            }

            // Another key while Win is still held but already released for Windows: press Win again first, in order,
            // so shortcuts like Win+E still work after a Win+D.
            if (down && _winReleasedEarly)
            {
                _winReleasedEarly = false;
                Foreground.SendKeys(new KeyStroke(_winHeld, false), new KeyStroke(vk, false));
                return true;
            }
            return false;
        }

        // Win and Alt+Tab mean the user is going somewhere else, so the quick search closes. The key still goes through.
        private void CloseQuickSearchOnSwitch(int vk)
        {
            if (QuickSearchHandle == IntPtr.Zero)
                return;
            if (vk == VK_LWIN || vk == VK_RWIN || (vk == VK_TAB && IsDown(VK_MENU)))
                Application.Current.Dispatcher.BeginInvoke(new Action(_plugin.CloseQuickSearch));
        }

        // True when the quick search is open without keyboard focus and this key was sent to it instead.
        private bool TakeForQuickSearch(int vk)
        {
            var window = QuickSearchHandle;
            if (window == IntPtr.Zero || GetForegroundWindow() == window)
                return false;
            var ctrl = IsDown(VK_CONTROL);
            if (IsDown(VK_MENU) || IsDown(VK_LWIN) || IsDown(VK_RWIN) || (ctrl && vk != VK_RETURN && vk != VK_BACK))
                return false;

            var ch = vk == VK_SPACE ? ' ' : CharFor(vk);
            if (ch != null)
            {
                var text = ch.Value.ToString();
                Application.Current.Dispatcher.BeginInvoke(new Action(() => _plugin.QuickSearchType(text)));
                return true;
            }
            System.Windows.Input.Key key;
            switch (vk)
            {
                case VK_BACK: key = System.Windows.Input.Key.Back; break;
                case VK_RETURN: key = System.Windows.Input.Key.Enter; break;
                case VK_ESCAPE: key = System.Windows.Input.Key.Escape; break;
                case VK_UP: key = System.Windows.Input.Key.Up; break;
                case VK_DOWN: key = System.Windows.Input.Key.Down; break;
                default: return false;
            }
            var shift = IsDown(VK_SHIFT);
            Application.Current.Dispatcher.BeginInvoke(new Action(() => _plugin.QuickSearchKey(key, ctrl, shift)));
            return true;
        }

        // True when the key was taken over and shouldn't reach the focused window.
        private bool Handle(int vk)
        {
            var ch = CharFor(vk);
            if (ch == null)
                return false;

            var foreground = ForegroundProcess(out var foregroundId);

            // Keys typed while Playnite is still coming forward are carried over too.
            if (DateTime.Now < _redirectingUntil)
            {
                if (foregroundId == _ownProcessId)
                {
                    _redirectingUntil = DateTime.MinValue;
                    return false;
                }
                Deliver(ch.Value, false, IntPtr.Zero);
                return true;
            }

            if (!StartProcesses.Contains(foreground, StringComparer.OrdinalIgnoreCase))
            {
                WindowsSearchActive = false; // the Start menu has closed
                return false;
            }
            if (WindowsSearchActive)
                return false;
            if (IsDown(VK_CONTROL) || IsDown(VK_MENU) || IsDown(VK_LWIN) || IsDown(VK_RWIN))
                return false;

            _redirectingUntil = DateTime.Now + RedirectWindow;
            Deliver(ch.Value, true, GetForegroundWindow());
            return true;
        }

        // startWindow is the Start menu's window. Its rectangle is read before Start closes, so the quick search can open
        // on the same monitor, or where Start was.
        private void Deliver(char ch, bool first, IntPtr startWindow)
        {
            var caught = Stopwatch.StartNew();
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                var waited = caught.ElapsedMilliseconds;
                var start = first ? ScreenRect.Of(startWindow) : ScreenRect.Empty;
                if (first)
                {
                    UiWatchdog.Timed("closing Start", CloseStart);
                    StartCloseTrace.Follow(startWindow);
                }
                LogManager.GetLogger().Debug($"Home Shelves: Start typing '{ch}'{(first ? " (first key)" : "")} handled {waited} ms after the key{(first ? ", Start " + (StartMenuInFront() ? "still in front" : "closed") : "")}.");
                _plugin.StartMenuTyping(ch.ToString(), first, start);
            }));
        }

        private static char? CharFor(int vk)
        {
            if (vk >= 0x41 && vk <= 0x5A) return char.ToLowerInvariant((char)vk);   // A-Z
            if (vk >= 0x30 && vk <= 0x39) return (char)vk;                         // 0-9
            if (vk >= 0x60 && vk <= 0x69) return (char)('0' + (vk - 0x60));        // numpad 0-9
            return null;
        }

        public static bool StartMenuInFront() => IsStartWindow(GetForegroundWindow());

        public static bool IsStartWindow(IntPtr hwnd)
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            try { return StartProcesses.Contains(Process.GetProcessById((int)pid).ProcessName, StringComparer.OrdinalIgnoreCase); }
            catch (ArgumentException) { return false; }
        }

        private string ForegroundProcess(out uint processId)
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out processId);
            if (_processNames.TryGetValue(processId, out var name))
                return name;
            try { name = Process.GetProcessById((int)processId).ProcessName; }
            catch (ArgumentException) { name = string.Empty; }
            _processNames[processId] = name;
            return name;
        }

        private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        // The taskbar message closes Start (and Windows Search in front of it) in ~20 ms, against ~190 ms for Escape, as
        // long as nothing has been typed into the search yet; the quick search opens once Start is gone. Escape is the
        // fallback, for when the message leaves Start open.
        private static void CloseStart()
        {
            if (!StartMenuInFront())
                return;
            Foreground.StartMenuMessage();
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 100)
            {
                if (!StartMenuInFront())
                    return;
                Thread.Sleep(5);
            }
            LogManager.GetLogger().Warn("Home Shelves: Start didn't close through the taskbar, so the Escape fallback closed it.");
            PressEscape();
            // Windows only lets Playnite take focus once Start (or Windows Search) is gone.
            watch.Restart();
            while (watch.ElapsedMilliseconds < 500)
            {
                if (!StartMenuInFront())
                    return;
                Thread.Sleep(5);
            }
            LogManager.GetLogger().Warn("Home Shelves: Start was still in front 500 ms after Escape.");
        }

        private static void PressEscape()
        {
            keybd_event((byte)VK_ESCAPE, 0, 0, UIntPtr.Zero);
            keybd_event((byte)VK_ESCAPE, 0, 2, UIntPtr.Zero);
        }

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public int vkCode;
            public int scanCode;
            public int flags;
            public int time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public int ptX;
            public int ptY;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int ptX;
            public int ptY;
        }

        [DllImport("user32.dll")] private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG lpMsg);
        [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandle(string lpModuleName);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    }
}
