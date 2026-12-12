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
using System.Windows.Threading;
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

        public QuickSearchWindow(HomeShelvesPlugin plugin)
        {
            _plugin = plugin;
            Title = "Playnite search";
            Width = ScreenLayout.QuickSearchWidth;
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
            var panel = new SearchPanel(plugin, Dismiss, 20, new Thickness(14, 12, 14, 10)) { Margin = new Thickness(ScreenLayout.Shadow), Expanded = true };
            _panel = panel;
            _search = panel.Box;
            _list = panel.List;
            _search.TextChanged += (s, e) => UiWatchdog.Timed("updating the quick search results", () => _list.Refresh());
            Content = panel;

            PreviewKeyDown += OnKey;
            Deactivated += (s, e) => OnDeactivated();
            _plugin.WindowsApps.Changed += () => { if (IsVisible) UiWatchdog.Timed("updating the quick search for new apps", () => _list.Refresh(true)); };
            IsVisibleChanged += (s, e) => _plugin.SetQuickSearchHandle(IsVisible ? new System.Windows.Interop.WindowInteropHelper(this).Handle : IntPtr.Zero);
        }

        // The Start menu hands focus back to the window it had before (often Playnite itself) as it closes, which can
        // land just after this window took focus. That isn't the user leaving, so the window takes focus back.
        private void OnDeactivated()
        {
            if (_closing)
                return; // closing on purpose, such as opening a result
            var sinceOpen = DateTime.Now - _openedAt;
            if (sinceOpen < TimeSpan.FromSeconds(1))
            {
                Playnite.SDK.LogManager.GetLogger().Info($"Home Shelves: quick search lost focus to {HomeShelves.Foreground.ForegroundDescription()} {sinceOpen.TotalMilliseconds:0} ms after opening; taking it back.");
                Dispatcher.BeginInvoke(new Action(() => { if (IsVisible && !_closing) HomeShelves.Foreground.Bring(this); }));
                return;
            }
            Dismiss();
        }

        private int _dismissing;
        private bool _closing;

        // Windows keeps the last picture of this see-through window and shows it the moment the window is shown again,
        // before the new search is drawn. So the window is made blank first and hidden once that blank picture has
        // been drawn, leaving nothing old to show next time.
        internal void Dismiss()
        {
            if (!IsVisible)
                return;
            var token = ++_dismissing;
            _closing = true;
            Opacity = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                if (token == _dismissing)
                    Hide();
            };
            timer.Start();
        }

        // Shows the window on the Start menu's monitor (or the mouse's, without one) and starts a search.
        // False when Windows kept focus elsewhere.
        public bool Open(string text, ScreenRect start)
        {
            _openedAt = DateTime.Now;
            _dismissing++; // a search started while closing keeps the window open
            _closing = false;
            _search.Text = text ?? string.Empty;
            _list.Refresh();
            if (!IsVisible)
            {
                new WindowInteropHelper(this).EnsureHandle();
                Place(start);
                Opacity = 0;
                Show();
            }
            if (Opacity < 1)
                Dispatcher.BeginInvoke(new Action(() => Opacity = 1), DispatcherPriority.Background);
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
        private void Place(ScreenRect start)
        {
            var monitor = start.IsEmpty ? IntPtr.Zero : ScreenLayout.MonitorOf(start);
            if (monitor == IntPtr.Zero)
                monitor = ScreenLayout.MonitorAtCursor();
            var layout = ScreenLayout.ForMonitor(monitor);
            if (layout == null)
                return;

            var position = _plugin.State.QuickSearchPosition;
            var full = FullPanelHeight(_plugin);
            if (ScreenLayout.KeepsFullHeight(position))
            {
                SizeToContent = SizeToContent.Manual;
                Height = full + ScreenLayout.Shadow * 2;
            }
            else
            {
                SizeToContent = SizeToContent.Height;
            }

            // Lined up with Start's panel when it's known, so a left-aligned taskbar puts it on the left like Start.
            var width = layout.Px(Width);
            var x = start.IsEmpty ? layout.Area.Left + (layout.Area.Width - width) / 2 : start.Left + (start.Width - width) / 2;
            var y = layout.PanelTop(position, full) - layout.Px(ScreenLayout.Shadow);
            x = Math.Max(layout.Monitor.Left, Math.Min(x, layout.Monitor.Right - width));
            y = Math.Max(layout.Monitor.Top, y);
            SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }

        private static double _fullPanelHeight;

        // The panel's height with the most results the list shows, in WPF units, shadow not included. Measured once on a
        // separate copy of the panel holding a full list of sample rows: the live panel's measurements depend on what it
        // last showed and on the height the window was given, so they can't be trusted for this.
        internal static double FullPanelHeight(HomeShelvesPlugin plugin)
        {
            if (_fullPanelHeight > 0)
                return _fullPanelHeight;
            var probe = new SearchPanel(plugin, () => { }, 20, new Thickness(14, 12, 14, 10)) { Expanded = true };
            if (Application.Current.TryFindResource("FontFamily") is FontFamily font)
                System.Windows.Documents.TextElement.SetFontFamily(probe, font); // the real panel inherits it from its window
            probe.List.Caption.Text = "RESULTS";
            probe.List.Hint.Text = "Enter";
            for (var i = 0; i < SearchList.MaxRows; i++)
                probe.List.Rows.Children.Add(probe.List.SampleRow());
            probe.Measure(new Size(ScreenLayout.QuickSearchWidth - ScreenLayout.Shadow * 2, double.PositiveInfinity));
            _fullPanelHeight = probe.DesiredSize.Height;
            Playnite.SDK.LogManager.GetLogger().Info($"Home Shelves: a full quick search panel is {_fullPanelHeight:0.#} tall.");
            return _fullPanelHeight;
        }

        private const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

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
                case Key.Escape: Dismiss(); return true;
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
