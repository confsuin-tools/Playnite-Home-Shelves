using System;
using System.Runtime.InteropServices;

namespace HomeShelves
{
    // A monitor's geometry in physical pixels, and where the quick search panel goes on it. Shared by the quick search
    // window and the position picker in Home's settings, so the picker shows exactly what the window will do.
    internal class ScreenLayout
    {
        public const double QuickSearchWidth = 680; // the window, in WPF units
        public const double Shadow = 16;            // transparent margin around the panel, room for its shadow
        public const double EdgeGap = 12;           // between the panel and the taskbar or screen edge

        public ScreenRect Monitor;
        public ScreenRect Area;      // the monitor minus its taskbar
        public ScreenRect Taskbar;   // empty without one on this monitor
        public double Scale = 1;     // physical pixels per WPF unit

        public int Px(double units) => (int)Math.Round(units * Scale);

        // The panel's visible top edge, for a panel whose full list is fullHeight units tall (shadow not included).
        public int PanelTop(QuickSearchPosition position, double fullHeight)
        {
            var height = Area.Height;
            var lowest = Area.Bottom - Px(EdgeGap) - Px(fullHeight); // a full list just reaches the taskbar
            switch (position)
            {
                case QuickSearchPosition.Top: return Area.Top + Px(EdgeGap * 4);
                case QuickSearchPosition.Centre: return Math.Min(Area.Top + (int)(height * 0.36), lowest);
                case QuickSearchPosition.LowerMiddle: return Math.Min(Area.Top + height / 2, lowest);
                case QuickSearchPosition.Bottom:
                case QuickSearchPosition.Start: return lowest;
                default: return Area.Top + (int)(height * 0.22) + Px(Shadow);
            }
        }

        // At the bottom the panel keeps a full list's height and reaches the taskbar, like Windows' own search panel,
        // so the bar stays put while results come and go.
        public static bool KeepsFullHeight(QuickSearchPosition position) =>
            position == QuickSearchPosition.Bottom || position == QuickSearchPosition.Start;

        public static ScreenLayout ForMonitor(IntPtr monitor)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(monitor, ref info))
                return null;
            uint dpi = 96;
            try { if (GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0) dpi = dpiX; }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }

            var layout = new ScreenLayout { Monitor = info.rcMonitor, Area = info.rcWork, Scale = dpi / 96.0 };
            var m = info.rcMonitor;
            // The work area alone isn't enough: with auto-hide on, it includes the space a hidden taskbar slides into.
            foreach (var cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            {
                var bar = IntPtr.Zero;
                while ((bar = FindWindowEx(IntPtr.Zero, bar, cls, null)) != IntPtr.Zero)
                {
                    if (MonitorFromWindow(bar, MONITOR_DEFAULTTONEAREST) != monitor)
                        continue;
                    var r = ScreenRect.Of(bar);
                    if (r.IsEmpty)
                        continue;
                    var thickness = Math.Min(r.Width, r.Height);
                    var horizontal = r.Width > r.Height;
                    if (horizontal && (r.Top + r.Bottom) / 2 > (m.Top + m.Bottom) / 2)
                    {
                        layout.Area.Bottom = Math.Min(layout.Area.Bottom, m.Bottom - thickness);
                        layout.Taskbar = new ScreenRect { Left = m.Left, Top = m.Bottom - thickness, Right = m.Right, Bottom = m.Bottom };
                    }
                    else if (horizontal)
                    {
                        layout.Area.Top = Math.Max(layout.Area.Top, m.Top + thickness);
                        layout.Taskbar = new ScreenRect { Left = m.Left, Top = m.Top, Right = m.Right, Bottom = m.Top + thickness };
                    }
                    else if ((r.Left + r.Right) / 2 > (m.Left + m.Right) / 2)
                    {
                        layout.Area.Right = Math.Min(layout.Area.Right, m.Right - thickness);
                        layout.Taskbar = new ScreenRect { Left = m.Right - thickness, Top = m.Top, Right = m.Right, Bottom = m.Bottom };
                    }
                    else
                    {
                        layout.Area.Left = Math.Max(layout.Area.Left, m.Left + thickness);
                        layout.Taskbar = new ScreenRect { Left = m.Left, Top = m.Top, Right = m.Left + thickness, Bottom = m.Bottom };
                    }
                }
            }
            return layout;
        }

        // The monitor Start opens on by default: the one with the main taskbar.
        public static IntPtr StartMonitor() => MonitorFromWindow(FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null), MONITOR_DEFAULTTOPRIMARY);

        public static IntPtr MonitorOf(ScreenRect rect)
        {
            var r = rect;
            return MonitorFromRect(ref r, MONITOR_DEFAULTTONULL);
        }

        public static IntPtr MonitorAtCursor()
        {
            var cursor = System.Windows.Forms.Cursor.Position;
            return MonitorFromPoint(new POINT { X = cursor.X, Y = cursor.Y }, MONITOR_DEFAULTTONEAREST);
        }

        private const uint MONITOR_DEFAULTTONULL = 0, MONITOR_DEFAULTTOPRIMARY = 1, MONITOR_DEFAULTTONEAREST = 2;

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public ScreenRect rcMonitor;
            public ScreenRect rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref ScreenRect rect, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string windowName);
    }
}
