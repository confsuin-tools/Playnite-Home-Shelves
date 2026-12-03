using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HomeShelves
{
    // A small floating search box with results, opened by typing into the Start menu.
    // Finds Playnite entries and Windows apps, and can hand the text to Windows search. Esc or clicking away closes it.
    internal class QuickSearchWindow : Window
    {
        private readonly HomeShelvesPlugin _plugin;
        private readonly TextBox _search;
        private readonly SearchList _list;
        private readonly SearchPanel _panel;
        private DateTime _openedAt;
        private double _fullHeight;

        public QuickSearchWindow(HomeShelvesPlugin plugin)
        {
            _plugin = plugin;
            Title = "Playnite search";
            Width = 680;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -10000; // placed on the right monitor once shown
            if (Application.Current.TryFindResource("FontFamily") is FontFamily font)
                FontFamily = font;

            // The same search panel as Home's search bar, always open here.
            var panel = new SearchPanel(plugin, Hide, 20, new Thickness(14, 12, 14, 10)) { Margin = new Thickness(Shadow), Expanded = true };
            _panel = panel;
            _search = panel.Box;
            _list = panel.List;
            _search.TextChanged += (s, e) => _list.Refresh();
            Content = panel;

            PreviewKeyDown += OnKey;
            Deactivated += (s, e) => OnDeactivated();
            _plugin.WindowsApps.Changed += () => { if (IsVisible) _list.Refresh(true); };
            IsVisibleChanged += (s, e) => _plugin.SetQuickSearchHandle(IsVisible ? new System.Windows.Interop.WindowInteropHelper(this).Handle : IntPtr.Zero);
        }

        // The Start menu hands focus back to the window it had before (often Playnite itself) as it closes, which can
        // land just after this window took focus. That isn't the user leaving, so the window takes focus back.
        private void OnDeactivated()
        {
            var sinceOpen = DateTime.Now - _openedAt;
            if (sinceOpen < TimeSpan.FromSeconds(1))
            {
                Playnite.SDK.LogManager.GetLogger().Info($"Home Shelves: quick search lost focus to {HomeShelves.Foreground.ForegroundDescription()} {sinceOpen.TotalMilliseconds:0} ms after opening; taking it back.");
                Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) HomeShelves.Foreground.Bring(this); }));
                return;
            }
            Hide();
        }

        // Shows the window on the Start menu's monitor (or the mouse's, without one) and starts a search.
        // False when Windows kept focus elsewhere.
        public bool Open(string text, ScreenRect start)
        {
            _openedAt = DateTime.Now;
            _search.Text = text ?? string.Empty;
            _list.Refresh();
            if (!IsVisible)
            {
                new WindowInteropHelper(this).EnsureHandle();
                Place(start);
                Show();
            }
            var ok = HomeShelves.Foreground.Bring(this);
            _search.Focus();
            Keyboard.Focus(_search);
            _search.CaretIndex = _search.Text.Length;
            return ok;
        }

        public void Append(string text)
        {
            _search.Text += text;
            _search.CaretIndex = _search.Text.Length;
        }

        public void RunStateChanged()
        {
            if (IsVisible)
                _list.Refresh(true);
        }

        // Positions in physical pixels with the target monitor's own scaling. Converting through WPF units used the
        // scaling of whichever monitor the window was last on, which put it off-centre when monitors differ.
        private const double Shadow = 16; // transparent margin around the panel, room for its shadow
        private const double EdgeGap = 12; // between the panel and the taskbar or screen edge

        private void Place(ScreenRect start)
        {
            var monitor = IntPtr.Zero;
            if (!start.IsEmpty)
            {
                var r = new RECT { Left = start.Left, Top = start.Top, Right = start.Right, Bottom = start.Bottom };
                monitor = MonitorFromRect(ref r, MONITOR_DEFAULTTONULL);
            }
            if (monitor == IntPtr.Zero)
            {
                var cursor = System.Windows.Forms.Cursor.Position;
                monitor = MonitorFromPoint(new POINT { X = cursor.X, Y = cursor.Y }, MONITOR_DEFAULTTONEAREST);
            }
            var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(monitor, ref info))
                return;
            uint dpi = 96;
            try { if (GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0) dpi = dpiX; }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            var scale = dpi / 96.0;
            int Px(double units) => (int)Math.Round(units * scale);

            var area = UsableArea(monitor, info);
            var position = _plugin.State.QuickSearchPosition;
            if (position == QuickSearchPosition.Start && start.IsEmpty)
                position = QuickSearchPosition.Bottom;

            // At the bottom positions the panel keeps the height of a full list and reaches down to the taskbar, like
            // Windows' own search panel, so the bar stays put while results come and go.
            var fixedHeight = position == QuickSearchPosition.Start || position == QuickSearchPosition.Bottom;
            if (fixedHeight)
            {
                SizeToContent = SizeToContent.Manual;
                Height = FullHeight();
            }
            else
            {
                SizeToContent = SizeToContent.Height;
            }

            var width = Px(Width);
            var x = area.Left + (area.Right - area.Left - width) / 2;
            int y;
            switch (position)
            {
                case QuickSearchPosition.Start:
                    // Centred on Start's panel, ending where it ends (just above the taskbar).
                    x = start.Left + (start.Width - width) / 2;
                    y = start.Bottom + Px(Shadow) - Px(Height);
                    break;
                case QuickSearchPosition.Top:
                    y = area.Top + Px(EdgeGap * 4) - Px(Shadow);
                    break;
                case QuickSearchPosition.Bottom:
                    y = area.Bottom - Px(EdgeGap) + Px(Shadow) - Px(Height);
                    break;
                default:
                    y = area.Top + (int)((area.Bottom - area.Top) * 0.22);
                    break;
            }
            x = Math.Max(info.rcMonitor.Left, Math.Min(x, info.rcMonitor.Right - width));
            y = Math.Max(info.rcMonitor.Top, y);
            SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }

        // The window's height with the most results the list shows, in WPF units. Measured once on a separate copy of
        // the panel holding a full list of sample rows: the live panel's measurements depend on what it last showed and
        // on the height the window was given, so they can't be trusted for this.
        private double FullHeight()
        {
            if (_fullHeight > 0)
                return _fullHeight;
            var probe = new SearchPanel(_plugin, () => { }, 20, new Thickness(14, 12, 14, 10)) { Margin = new Thickness(Shadow), Expanded = true };
            System.Windows.Documents.TextElement.SetFontFamily(probe, FontFamily); // inherited from the window by the real panel
            probe.List.Caption.Text = "RESULTS";
            probe.List.Hint.Text = "Enter";
            for (var i = 0; i < SearchList.MaxRows; i++)
                probe.List.Rows.Children.Add(probe.List.SampleRow());
            probe.Measure(new Size(Width, double.PositiveInfinity));
            _fullHeight = probe.DesiredSize.Height;
            Playnite.SDK.LogManager.GetLogger().Info($"Home Shelves: a full quick search is {_fullHeight:0.#} tall.");
            return _fullHeight;
        }

        // The monitor minus its taskbar. The work area alone isn't enough: with auto-hide on, it includes the space a
        // hidden taskbar slides into.
        private static RECT UsableArea(IntPtr monitor, MONITORINFO info)
        {
            var area = info.rcWork;
            var m = info.rcMonitor;
            foreach (var cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            {
                var bar = IntPtr.Zero;
                while ((bar = FindWindowEx(IntPtr.Zero, bar, cls, null)) != IntPtr.Zero)
                {
                    if (MonitorFromWindow(bar, MONITOR_DEFAULTTONEAREST) != monitor || !GetWindowRect(bar, out var r))
                        continue;
                    var thickness = Math.Min(r.Right - r.Left, r.Bottom - r.Top);
                    var horizontal = r.Right - r.Left > r.Bottom - r.Top;
                    if (horizontal && (r.Top + r.Bottom) / 2 > (m.Top + m.Bottom) / 2) area.Bottom = Math.Min(area.Bottom, m.Bottom - thickness);
                    else if (horizontal) area.Top = Math.Max(area.Top, m.Top + thickness);
                    else if ((r.Left + r.Right) / 2 > (m.Left + m.Right) / 2) area.Right = Math.Min(area.Right, m.Right - thickness);
                    else area.Left = Math.Max(area.Left, m.Left + thickness);
                }
            }
            return area;
        }

        private const uint MONITOR_DEFAULTTONULL = 0, MONITOR_DEFAULTTONEAREST = 2;
        private const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string windowName);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        private void OnKey(object sender, KeyEventArgs e)
        {
            var modifiers = Keyboard.Modifiers;
            if (e.Key != Key.Back && TypeKey(e.Key, modifiers.HasFlag(ModifierKeys.Control), modifiers.HasFlag(ModifierKeys.Shift)))
                e.Handled = true;
        }

        // Also called with keys taken from the keyboard hook while this window doesn't have keyboard focus.
        public bool TypeKey(Key key, bool ctrl, bool shift)
        {
            switch (key)
            {
                case Key.Escape: Hide(); return true;
                case Key.Back:
                    var keep = _search.Text.Length > 0 ? _search.Text.Length - 1 : 0;
                    if (ctrl)
                    {
                        // Ctrl+Backspace removes the last word and the spaces after it.
                        keep = _search.Text.Length;
                        while (keep > 0 && char.IsWhiteSpace(_search.Text[keep - 1])) keep--;
                        while (keep > 0 && !char.IsWhiteSpace(_search.Text[keep - 1])) keep--;
                    }
                    _search.Text = _search.Text.Substring(0, keep);
                    _search.CaretIndex = _search.Text.Length;
                    return true;
            }
            return _list.HandleKey(key, ctrl, shift);
        }
    }
}
