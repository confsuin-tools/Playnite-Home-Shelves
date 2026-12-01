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
        private DateTime _openedAt;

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

            var icon = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 18, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0) };
            Theme(icon, TextBlock.ForegroundProperty, "TextBrushDarker", Dim);
            _search = new TextBox { FontSize = 20, BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
            Theme(_search, Control.ForegroundProperty, "TextBrush", Brushes.White);
            Theme(_search, TextBoxBase.CaretBrushProperty, "TextBrush", Brushes.White);
            _list = new SearchList(plugin, () => _search.Text, Hide);
            _search.TextChanged += (s, e) => _list.Refresh();
            var searchRow = new DockPanel { Margin = new Thickness(8, 6, 8, 10) };
            DockPanel.SetDock(icon, Dock.Left);
            searchRow.Children.Add(icon);
            searchRow.Children.Add(_search);

            var stack = new StackPanel();
            stack.Children.Add(searchRow);
            stack.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)) });
            stack.Children.Add(_list.Caption);
            stack.Children.Add(_list.Rows);
            stack.Children.Add(_list.Hint);

            var frame = new Border { Child = stack, CornerRadius = new CornerRadius(12), Padding = new Thickness(10), BorderThickness = new Thickness(1), Margin = new Thickness(16) };
            Theme(frame, Border.BackgroundProperty, "PopupBackgroundBrush", new SolidColorBrush(Color.FromRgb(0x1C, 0x1F, 0x26)));
            Theme(frame, Border.BorderBrushProperty, "PopupBorderBrush", new SolidColorBrush(Color.FromRgb(0x3A, 0x40, 0x4C)));
            frame.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5 };
            Content = frame;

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
                Playnite.SDK.LogManager.GetLogger().Info($"Home Shelves: quick search lost focus {sinceOpen.TotalMilliseconds:0} ms after opening; taking it back.");
                Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) HomeShelves.Foreground.Bring(this); }));
                return;
            }
            Hide();
        }

        // Shows the window on the Start menu's monitor (or the mouse's, without one) and starts a search.
        // False when Windows kept focus elsewhere.
        public bool Open(string text, IntPtr startWindow)
        {
            _openedAt = DateTime.Now;
            _search.Text = text ?? string.Empty;
            _list.Refresh();
            if (!IsVisible)
            {
                new WindowInteropHelper(this).EnsureHandle();
                Place(startWindow);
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
        private void Place(IntPtr startWindow)
        {
            var monitor = startWindow != IntPtr.Zero ? MonitorFromWindow(startWindow, MONITOR_DEFAULTTONULL) : IntPtr.Zero;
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

            var work = info.rcWork;
            var width = (int)Math.Round(Width * dpi / 96.0);
            var x = work.Left + (work.Right - work.Left - width) / 2;
            var y = work.Top + (int)((work.Bottom - work.Top) * 0.22);
            SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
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
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0xA3, 0xA3, 0xA3));

        // This window isn't inside Playnite's main window, so only app-wide theme resources reach it; fall back when the theme keeps them elsewhere.
        private static void Theme(FrameworkElement element, DependencyProperty property, string key, Brush fallback)
        {
            if (Application.Current.TryFindResource(key) != null)
                element.SetResourceReference(property, key);
            else
                element.SetValue(property, fallback);
        }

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
