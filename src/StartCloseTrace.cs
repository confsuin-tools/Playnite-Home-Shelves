using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace HomeShelves
{
    // Measurement for the quick search losing focus just after opening: for 1.5 s after Start is told to close, logs
    // when Start's window is actually hidden (cloaked) and every change of the window in front, so the two can be
    // compared in time.
    internal static class StartCloseTrace
    {
        public static void Follow(IntPtr startWindow)
        {
            if (startWindow == IntPtr.Zero)
                return;
            new Thread(() =>
            {
                var events = new List<string>();
                var watch = Stopwatch.StartNew();
                var wasCloaked = Cloaked(startWindow);
                var front = GetForegroundWindow();
                events.Add($"0 ms: Start {(wasCloaked ? "hidden" : "showing")}, in front {Foreground.ForegroundDescription()}");
                while (watch.ElapsedMilliseconds < 1500)
                {
                    var cloaked = Cloaked(startWindow);
                    if (cloaked != wasCloaked)
                    {
                        events.Add($"{watch.ElapsedMilliseconds} ms: Start {(cloaked ? "hidden" : "showing")}");
                        wasCloaked = cloaked;
                    }
                    var now = GetForegroundWindow();
                    if (now != front)
                    {
                        events.Add($"{watch.ElapsedMilliseconds} ms: in front {Foreground.ForegroundDescription()}");
                        front = now;
                    }
                    Thread.Sleep(5);
                }
                LogManager.GetLogger().Debug("Home Shelves: after closing Start: " + string.Join("; ", events));
            }) { IsBackground = true }.Start();
        }

        private static bool Cloaked(IntPtr hwnd) =>
            !IsWindowVisible(hwnd) || (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, 4) == 0 && cloaked != 0);

        private const int DWMWA_CLOAKED = 14;
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    }
}
