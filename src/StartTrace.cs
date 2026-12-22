using Playnite.SDK;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace HomeShelves
{
    // Records what Windows does with Start while the text is handed over: which window is in front and whether a Start
    // window is actually showing, logged as one line once it settles.
    internal sealed class StartTrace
    {
        private readonly StringBuilder _text = new StringBuilder();
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        private string _last;

        public StartTrace(string firstEvent)
        {
            Note(firstEvent);
            _timer.Tick += (s, e) =>
            {
                Sample();
                if (_watch.ElapsedMilliseconds > 3000)
                {
                    _timer.Stop();
                    LogManager.GetLogger().Debug("Home Shelves: Windows search handoff: " + _text);
                }
            };
            _timer.Start();
        }

        public void Note(string what)
        {
            if (_text.Length > 0)
                _text.Append("; ");
            _text.Append(_watch.ElapsedMilliseconds).Append(" ms: ").Append(what);
            _last = null;
            Sample();
        }

        private void Sample()
        {
            var state = "in front " + Foreground.ForegroundDescription() + ", Start " + (StartShowing() ? "showing" : "hidden");
            if (state == _last)
                return;
            _last = state;
            _text.Append("; ").Append(_watch.ElapsedMilliseconds).Append(" ms: ").Append(state);
        }

        // A visible, uncloaked top-level window of the Start menu's processes.
        private static bool StartShowing()
        {
            var found = false;
            EnumWindows((hwnd, p) =>
            {
                if (!IsWindowVisible(hwnd) || !WinKeySearch.IsStartWindow(hwnd))
                    return true;
                if (DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) // DWMWA_CLOAKED
                    return true;
                if (!GetWindowRect(hwnd, out var rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
                    return true;
                found = true;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    }
}
