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

        // The handoff being traced, for the keyboard hook to report keys to.
        public static StartTrace Current;

        public StartTrace(string firstEvent)
        {
            Current = this;
            Note(firstEvent);
            _timer.Tick += (s, e) =>
            {
                Sample();
                if (_watch.ElapsedMilliseconds > 4000)
                {
                    _timer.Stop();
                    if (Current == this)
                        Current = null;
                    lock (_lock)
                        LogManager.GetLogger().Debug("Home Shelves: Windows search handoff: " + _text);
                }
            };
            _timer.Start();
        }

        // The keyboard hook reports keys from its own thread, so everything that touches the text takes this lock.
        private readonly object _lock = new object();

        public void Note(string what)
        {
            lock (_lock)
            {
                if (_text.Length > 0)
                    _text.Append("; ");
                _text.Append(_watch.ElapsedMilliseconds).Append(" ms: ").Append(what);
                _last = null;
                Sample();
            }
        }

        // Keys seen by the keyboard hook while tracing. Letters and digits aren't named.
        public void Key(int vk, bool down, bool injected)
        {
            string name;
            switch (vk)
            {
                case 0x0D: name = "Enter"; break;
                case 0x10: case 0xA0: case 0xA1: name = "Shift"; break;
                case 0x11: case 0xA2: case 0xA3: name = "Ctrl"; break;
                case 0x12: case 0xA4: case 0xA5: name = "Alt"; break;
                case 0x5B: case 0x5C: name = "Win"; break;
                case 0x1B: name = "Esc"; break;
                case 0x09: name = "Tab"; break;
                case 0x08: name = "Backspace"; break;
                case 0x20: name = "Space"; break;
                default: name = "other key"; break;
            }
            if (injected && name == "other key")
                return; // the typed text itself
            Note((injected ? "injected " : "") + name + (down ? " down" : " up"));
        }

        private void Sample()
        {
            lock (_lock)
                SampleLocked();
        }

        private void SampleLocked()
        {
            var state = "in front " + Foreground.ForegroundDescription() + StartWindowState();
            if (state == _last)
                return;
            _last = state;
            _text.Append("; ").Append(_watch.ElapsedMilliseconds).Append(" ms: ").Append(state);
        }

        // For the window in front when it's one of Start's: whether Windows shows it or has it hidden (cloaked).
        private static string StartWindowState()
        {
            var hwnd = GetForegroundWindow();
            if (!WinKeySearch.IsStartWindow(hwnd))
                return string.Empty;
            var cloaked = !IsWindowVisible(hwnd) || (DwmGetWindowAttribute(hwnd, 14, out int value, sizeof(int)) == 0 && value != 0); // DWMWA_CLOAKED
            return cloaked ? " (hidden)" : " (showing)";
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    }
}
