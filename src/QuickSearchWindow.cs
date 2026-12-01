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
    // Playnite's own window stays where it is. Enter plays, Ctrl+Enter shows details, Esc or clicking away closes it.
    internal class QuickSearchWindow : Window
    {
        private const int MaxResults = 8;

        private readonly HomeShelvesPlugin _plugin;
        private readonly TextBox _search;
        private readonly StackPanel _results;
        private readonly TextBlock _caption;
        private readonly Dictionary<string, BitmapImage> _icons = new Dictionary<string, BitmapImage>();
        private List<Game> _shown = new List<Game>();
        private int _selected;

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
            _search.TextChanged += (s, e) => Refresh();
            var searchRow = new DockPanel { Margin = new Thickness(8, 6, 8, 10) };
            DockPanel.SetDock(icon, Dock.Left);
            searchRow.Children.Add(icon);
            searchRow.Children.Add(_search);

            _caption = new TextBlock { FontSize = 12, Margin = new Thickness(10, 4, 0, 6), FontWeight = FontWeights.SemiBold };
            Theme(_caption, TextBlock.ForegroundProperty, "TextBrushDarker", Dim);
            _results = new StackPanel();

            var hint = new TextBlock { Text = "Enter  play     Ctrl+Enter  show in Home     Esc  close", FontSize = 11, Margin = new Thickness(10, 10, 0, 0) };
            Theme(hint, TextBlock.ForegroundProperty, "TextBrushDarker", Dim);

            var stack = new StackPanel();
            stack.Children.Add(searchRow);
            stack.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)) });
            stack.Children.Add(_caption);
            stack.Children.Add(_results);
            stack.Children.Add(hint);

            var frame = new Border { Child = stack, CornerRadius = new CornerRadius(12), Padding = new Thickness(10), BorderThickness = new Thickness(1), Margin = new Thickness(16) };
            Theme(frame, Border.BackgroundProperty, "PopupBackgroundBrush", new SolidColorBrush(Color.FromRgb(0x1C, 0x1F, 0x26)));
            Theme(frame, Border.BorderBrushProperty, "PopupBorderBrush", new SolidColorBrush(Color.FromRgb(0x3A, 0x40, 0x4C)));
            frame.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5 };
            Content = frame;

            PreviewKeyDown += OnKey;
            Deactivated += (s, e) => Hide();
            IsVisibleChanged += (s, e) => _plugin.SetQuickSearchHandle(IsVisible ? new System.Windows.Interop.WindowInteropHelper(this).Handle : IntPtr.Zero);
        }

        // Shows the window on the Start menu's monitor (or the mouse's, without one) and starts a search.
        // False when Windows kept focus elsewhere.
        public bool Open(string text, IntPtr startWindow)
        {
            _search.Text = text ?? string.Empty;
            Refresh();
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
                Refresh();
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

        private void Refresh()
        {
            var api = _plugin.PlayniteApi;
            var query = _search.Text.Trim();
            var games = api.Database.Games.Where(g => !g.Hidden);
            if (query.Length == 0)
            {
                _caption.Text = "RECENTLY PLAYED";
                _shown = games.Where(g => g.LastActivity.HasValue).OrderByDescending(g => g.LastActivity.Value).Take(MaxResults).ToList();
            }
            else
            {
                _caption.Text = "RESULTS";
                _shown = games
                    .Select(g => new { Game = g, Score = Search.Score(g.Name, query) })
                    .Where(r => r.Score.HasValue)
                    .OrderBy(r => r.Score.Value)
                    .ThenByDescending(r => r.Game.LastActivity ?? DateTime.MinValue)
                    .Take(MaxResults)
                    .Select(r => r.Game)
                    .ToList();
                if (_shown.Count == 0)
                    _caption.Text = "NOTHING MATCHES \"" + query.ToUpperInvariant() + "\"";
            }
            _selected = 0;
            BuildRows();
        }

        private void BuildRows()
        {
            _results.Children.Clear();
            for (var i = 0; i < _shown.Count; i++)
                _results.Children.Add(Row(_shown[i], i));
        }

        private FrameworkElement Row(Game game, int index)
        {
            var api = _plugin.PlayniteApi;
            var image = new Image { Width = 32, Height = 32, Margin = new Thickness(0, 0, 14, 0), Source = GameIcon(game), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Fant);

            var name = new TextBlock { Text = game.Name, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis };
            Theme(name, TextBlock.ForegroundProperty, "TextBrush", Brushes.White);

            var details = new List<string>();
            var tag = game.Tags?.FirstOrDefault()?.Name;
            var category = game.Categories?.FirstOrDefault()?.Name;
            if (tag != null) details.Add(tag);
            if (category != null) details.Add(category);
            var state = _plugin.RunStateOf(game.Id);
            if (state == RunState.Running) details.Add("Running");
            else if (state == RunState.Launching) details.Add("Launching…");
            else if (!game.IsInstalled) details.Add("Not installed");
            var problem = LaunchCheck.Problem(api, game);
            if (problem != null) details.Add("Won't launch");

            var sub = new TextBlock { Text = string.Join("  ·  ", details), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            if (problem != null) sub.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B));
            else Theme(sub, TextBlock.ForegroundProperty, "TextBrushDarker", Dim);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(name);
            text.Children.Add(sub);

            var row = new DockPanel();
            DockPanel.SetDock(image, Dock.Left);
            row.Children.Add(image);
            row.Children.Add(text);

            var item = new Border
            {
                Child = row,
                Padding = new Thickness(10, 7, 10, 7),
                CornerRadius = new CornerRadius(6),
                Cursor = Cursors.Hand,
                ToolTip = problem,
                Background = index == _selected ? new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent
            };
            item.MouseEnter += (s, e) => { if (_selected != index) item.Background = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)); };
            item.MouseLeave += (s, e) => { if (_selected != index) item.Background = Brushes.Transparent; };
            item.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2) Play(game);
                else SetSelected(index);
                e.Handled = true;
            };
            return item;
        }

        private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0xA3, 0xA3, 0xA3));

        // This window isn't inside Playnite's main window, so only app-wide theme resources reach it; fall back when the theme keeps them elsewhere.
        private static void Theme(FrameworkElement element, DependencyProperty property, string key, Brush fallback)
        {
            if (Application.Current.TryFindResource(key) != null)
                element.SetResourceReference(property, key);
            else
                element.SetValue(property, fallback);
        }

        private void SetSelected(int index)
        {
            if (_shown.Count == 0)
                return;
            _selected = Math.Max(0, Math.Min(_shown.Count - 1, index));
            for (var i = 0; i < _results.Children.Count; i++)
                ((Border)_results.Children[i]).Background = i == _selected ? new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent;
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Back && TypeKey(e.Key, Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
                e.Handled = true;
        }

        // Also called with keys taken from the keyboard hook while this window doesn't have keyboard focus.
        public bool TypeKey(Key key, bool ctrl)
        {
            switch (key)
            {
                case Key.Escape: Hide(); return true;
                case Key.Down: SetSelected(_selected + 1); return true;
                case Key.Up: SetSelected(_selected - 1); return true;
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
                case Key.Enter:
                    if (_shown.Count > 0)
                    {
                        if (ctrl) { Hide(); _plugin.ShowInHome(_shown[_selected]); }
                        else Play(_shown[_selected]);
                    }
                    return true;
            }
            return false;
        }

        private void Play(Game game)
        {
            Hide();
            _plugin.Launch(game);
        }

        private BitmapImage GameIcon(Game game)
        {
            var file = string.IsNullOrEmpty(game.Icon) ? game.CoverImage : game.Icon;
            if (string.IsNullOrEmpty(file))
                return null;
            if (_icons.TryGetValue(file, out var cached))
                return cached;

            BitmapImage image = null;
            var path = _plugin.PlayniteApi.Database.GetFullFilePath(file);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                try
                {
                    image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = 64;
                    image.UriSource = new Uri(path);
                    image.EndInit();
                    image.Freeze();
                }
                catch (Exception)
                {
                    image = null;
                }
            }
            _icons[file] = image;
            return image;
        }
    }
}
