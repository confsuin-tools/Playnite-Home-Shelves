using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace HomeShelves
{
    // Makes Playnite behave like a home screen on the desktop: Win+D shows it (and a second press brings the
    // other windows back), clicking into it keeps it behind other windows, and it can go without a taskbar button.
    internal class DesktopHome
    {
        private static readonly ILogger _logger = LogManager.GetLogger();
        private static readonly HashSet<string> SkipClasses = new HashSet<string> { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW" };

        private readonly HomeState _state;
        private readonly WinEventDelegate _foregroundProc;
        private readonly List<IntPtr> _hidden = new List<IntPtr>();
        // When each window was last sent a minimize or restore that it may not have carried out yet.
        private readonly Dictionary<IntPtr, DateTime> _minimizedAt = new Dictionary<IntPtr, DateTime>();
        private readonly Dictionary<IntPtr, DateTime> _restoredAt = new Dictionary<IntPtr, DateTime>();
        private static readonly TimeSpan Pending = TimeSpan.FromSeconds(1);
        private IntPtr _foregroundHook = IntPtr.Zero;
        private ITaskbarList _taskbar;
        private bool _tabRemoved;
        private bool _homeActive;
        private IntPtr _previous = IntPtr.Zero;
        private DateTime _lastToggle = DateTime.MinValue;
        private int _taskbarCreated;
        private IntPtr _lastForeground = IntPtr.Zero;
        private bool _keptBehind;
        private static readonly HashSet<string> StartMenuProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "StartMenuExperienceHost", "SearchHost" };

        public DesktopHome(HomeState state)
        {
            _state = state;
            _foregroundProc = OnForegroundChanged;
        }

        private static Window Main => Application.Current.MainWindow;
        private static IntPtr MainHandle => Main == null ? IntPtr.Zero : new WindowInteropHelper(Main).Handle;

        // Call on the UI thread once Playnite's main window exists.
        public void Start()
        {
            _foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _foregroundProc, 0, 0, WINEVENT_OUTOFCONTEXT);
            if (_foregroundHook == IntPtr.Zero)
                _logger.Warn("Home Shelves: couldn't watch window activation; Win+D and keeping Playnite behind may not work fully.");

            _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            var main = Main;
            if (main != null)
            {
                // Playnite may have started hidden in the tray, before its window was ever created.
                var handle = new WindowInteropHelper(main).EnsureHandle();
                HwndSource.FromHwnd(handle)?.AddHook(WndProc);
                main.Activated += (s, e) => ApplyTaskbarButton();
                main.IsVisibleChanged += (s, e) => Later(300, ApplyTaskbarButton);
                main.StateChanged += (s, e) => Later(300, ApplyTaskbarButton);
            }
            ApplyTaskbarButton();
        }

        public void Stop()
        {
            if (_foregroundHook != IntPtr.Zero)
                UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
            if (_tabRemoved)
                SetTaskbarButton(true);
        }

        // ---------- taskbar button ----------

        // Windows adds the button back when the window is shown or activated, so this runs again each time.
        public void ApplyTaskbarButton()
        {
            if (_state.HideTaskbarButton)
                SetTaskbarButton(false);
            else if (_tabRemoved)
                SetTaskbarButton(true);
        }

        private void SetTaskbarButton(bool visible)
        {
            var handle = MainHandle;
            if (handle == IntPtr.Zero)
                return;
            try
            {
                if (_taskbar == null)
                {
                    _taskbar = (ITaskbarList)new TaskbarList();
                    _taskbar.HrInit();
                }
                if (visible) _taskbar.AddTab(handle);
                else _taskbar.DeleteTab(handle);
                _tabRemoved = !visible;
            }
            catch (Exception e)
            {
                _logger.Warn(e, "Home Shelves: couldn't change Playnite's taskbar button.");
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == _taskbarCreated && _taskbarCreated != 0)
            {
                // Explorer restarted: the taskbar is new and has every button again.
                _taskbar = null;
                Later(2000, ApplyTaskbarButton);
            }
            return IntPtr.Zero;
        }

        // ---------- Win+D ----------

        public void ToggleHome()
        {
            try { Toggle(); }
            catch (Exception e) { _logger.Error(e, "Home Shelves: Win+D failed."); }
        }

        private void Toggle()
        {
            // The second press brings the other windows back only while Playnite is still showing. Once it has been
            // minimized or sent to the tray, the next press shows it again instead.
            var main = Main;
            if (_homeActive && (main == null || !main.IsVisible || main.WindowState == WindowState.Minimized))
                _homeActive = false;

            if (_homeActive)
            {
                _homeActive = false;
                var now = DateTime.Now;
                _restoredAt.Clear();
                // Restores are posted like the minimizes, so each window handles them in the order they were sent,
                // even when Win+D is pressed faster than a window can minimize. A window that's no longer minimized
                // and has no minimize on the way is left alone, so a maximized window isn't un-maximized.
                for (var i = _hidden.Count - 1; i >= 0; i--) // bottom-up keeps the stacking order
                {
                    var hwnd = _hidden[i];
                    if (!IsWindow(hwnd) || !(IsIconic(hwnd) || (_minimizedAt.TryGetValue(hwnd, out var at) && now - at < Pending)))
                        continue;
                    PostMessage(hwnd, WM_SYSCOMMAND, (IntPtr)SC_RESTORE, IntPtr.Zero);
                    _restoredAt[hwnd] = now;
                }
                if (_previous != IntPtr.Zero && IsWindow(_previous))
                    Foreground.Bring(_previous);
                _hidden.Clear();
                _lastToggle = DateTime.Now;
                return;
            }

            if (main == null)
            {
                ToggleDesktop();
                return;
            }
            if (!main.IsVisible)
                main.Show(); // Playnite was hidden in the tray
            if (main.WindowState == WindowState.Minimized)
                main.WindowState = WindowState.Normal;

            var handle = MainHandle;
            var monitor = MonitorFromWindow(handle, MONITOR_DEFAULTTONEAREST);
            _previous = GetForegroundWindow();
            _hidden.Clear();
            _minimizedAt.Clear();
            var started = DateTime.Now;
            // Windows still on their way back from the last restore are minimized too, even though they look minimized.
            var restoring = new HashSet<IntPtr>(_restoredAt.Where(r => started - r.Value < Pending).Select(r => r.Key));
            EnumWindows((hwnd, l) =>
            {
                if (hwnd != handle && IsAppWindow(hwnd, restoring.Contains(hwnd))
                    && (!_state.HomeKeyScreenOnly || MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST) == monitor))
                {
                    _hidden.Add(hwnd);
                    PostMessage(hwnd, WM_SYSCOMMAND, (IntPtr)SC_MINIMIZE, IntPtr.Zero); // async, so every window goes at once
                    _minimizedAt[hwnd] = started;
                }
                return true;
            }, IntPtr.Zero);
            _restoredAt.Clear();
            Foreground.Bring(main);
            _homeActive = true;
            _lastToggle = DateTime.Now;
        }

        private static void ToggleDesktop()
        {
            try
            {
                var type = Type.GetTypeFromProgID("Shell.Application");
                var shell = Activator.CreateInstance(type);
                type.InvokeMember("ToggleDesktop", BindingFlags.InvokeMethod, null, shell, null);
            }
            catch (Exception e)
            {
                _logger.Warn(e, "Home Shelves: couldn't show the desktop.");
            }
        }

        // ---------- activation ----------

        private void OnForegroundChanged(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            try { OnForeground(hwnd); }
            catch (Exception e) { _logger.Error(e, "Home Shelves: handling a window activation failed."); }
        }

        // Every change of the foreground window, for other parts of the extension.
        public event Action<IntPtr> ForegroundChanged;

        private void OnForeground(IntPtr hwnd)
        {
            ForegroundChanged?.Invoke(hwnd);
            if (hwnd == IntPtr.Zero)
                return;
            var previous = _lastForeground;
            _lastForeground = hwnd;
            var main = MainHandle;
            if (hwnd == main)
            {
                if (_state.HideTaskbarButton)
                    SetTaskbarButton(false);
                // Clicked into: stay behind the other windows. Given focus back when the Start menu closes: stay where
                // it was. Reached by Win+D, Alt+Tab, the taskbar or the tray: come to the front.
                var clicked = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0
                    && GetCursorPos(out var point) && GetAncestor(WindowFromPoint(point), GA_ROOT) == main;
                var fromStartMenu = _keptBehind && StartMenuProcesses.Contains(ProcessName(previous));
                _keptBehind = _state.StayBehind && (clicked || fromStartMenu);
                if (_keptBehind)
                    SetWindowPos(main, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
            }
            // Activations in the first half second come from the toggle itself (minimizing and restoring windows).
            else if (_homeActive && (DateTime.Now - _lastToggle).TotalMilliseconds > 500 && IsAppWindow(hwnd))
            {
                _homeActive = false; // switching to another app cancels the restore, like Windows' Win+D
            }
        }

        private static string ProcessName(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                return string.Empty;
            GetWindowThreadProcessId(hwnd, out var pid);
            try { return System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; }
            catch (Exception) { return string.Empty; }
        }

        private static bool IsAppWindow(IntPtr hwnd, bool evenIfMinimized = false)
        {
            if (!IsWindowVisible(hwnd) || (IsIconic(hwnd) && !evenIfMinimized) || GetWindowTextLength(hwnd) == 0 || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero)
                return false;
            var name = new StringBuilder(256);
            GetClassName(hwnd, name, name.Capacity);
            if (SkipClasses.Contains(name.ToString()))
                return false;
            var exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            if ((exStyle & WS_EX_TOOLWINDOW) != 0 && (exStyle & WS_EX_APPWINDOW) == 0)
                return false;
            return DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, 4) != 0 || cloaked == 0;
        }

        private static void Later(int milliseconds, Action action)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += (s, e) => { timer.Stop(); action(); };
            timer.Start();
        }

        // ---------- Win32 ----------

        private const uint EVENT_SYSTEM_FOREGROUND = 3, WINEVENT_OUTOFCONTEXT = 0;
        private const uint MONITOR_DEFAULTTONEAREST = 2, GW_OWNER = 4, GA_ROOT = 2;
        private const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, DWMWA_CLOAKED = 14;
        private const int VK_LBUTTON = 0x01;
        private const uint WM_SYSCOMMAND = 0x0112, SC_MINIMIZE = 0xF020, SC_RESTORE = 0xF120;
        private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;
        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        private delegate void WinEventDelegate(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

        [ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITaskbarList
        {
            void HrInit();
            void AddTab(IntPtr hwnd);
            void DeleteTab(IntPtr hwnd);
            void ActivateTab(IntPtr hwnd);
            void SetActiveAlt(IntPtr hwnd);
        }

        [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
        private class TaskbarList { }

        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventDelegate proc, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    }
}
