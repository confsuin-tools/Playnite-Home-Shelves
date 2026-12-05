using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HomeShelves
{
    // The search results shared by the quick search window and Home: Playnite entries, Windows apps, and a row that
    // hands the text to Windows search. The owner supplies the text, places Caption, Rows and Hint, and closes itself
    // when a result is used.
    internal class SearchList
    {
        private const int MaxResults = 8;
        public const int MaxRows = MaxResults + 1; // plus the Windows search row

        private readonly HomeShelvesPlugin _plugin;
        private readonly Func<string> _text;
        private readonly Action _close;
        private readonly Dictionary<string, BitmapImage> _icons = new Dictionary<string, BitmapImage>();
        private List<Result> _shown = new List<Result>();
        private int _selected;

        public readonly TextBlock Caption;
        public readonly StackPanel Rows = new StackPanel();
        public readonly TextBlock Hint;

        // A row: a Playnite entry, a Windows app, or the hand-over to Windows search.
        private class Result
        {
            public Game Game;
            public WindowsApp App;
            public string WindowsQuery;
            public string Key => Game != null ? "g:" + Game.Id : App != null ? "a:" + App.Id : "w";
        }

        public SearchList(HomeShelvesPlugin plugin, Func<string> text, Action close)
        {
            _plugin = plugin;
            _text = text;
            _close = close;
            Caption = new TextBlock { FontSize = 12, Margin = new Thickness(10, 4, 0, 6), FontWeight = FontWeights.SemiBold };
            Theme(Caption, TextBlock.ForegroundProperty, "TextBrushDarker", Dim);
            Hint = new TextBlock { FontSize = 11, Margin = new Thickness(10, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
            Theme(Hint, TextBlock.ForegroundProperty, "TextBrushDarker", Dim);
        }

        // Up, Down, Enter (Ctrl, Shift, Ctrl+Shift). True when the key was used.
        public bool HandleKey(Key key, bool ctrl, bool shift)
        {
            switch (key)
            {
                case Key.Down: SetSelected(_selected + 1); return true;
                case Key.Up: SetSelected(_selected - 1); return true;
                case Key.Enter:
                    if (shift && !ctrl)
                    {
                        if (_text().Trim().Length > 0)
                            Activate(new Result { WindowsQuery = _text() }, false, false);
                    }
                    else if (_shown.Count > 0)
                        Activate(_shown[_selected], ctrl, shift);
                    return true;
            }
            return false;
        }

        // keepSelection: the Windows app list changed under an open search, so stay on the same row if it's still there.
        public void Refresh(bool keepSelection = false)
        {
            var selectedKey = keepSelection && _selected < _shown.Count ? _shown[_selected].Key : null;
            var api = _plugin.PlayniteApi;
            var query = _text().Trim();
            var games = api.Database.Games.Where(g => !g.Hidden).ToList();
            if (query.Length == 0)
            {
                Caption.Text = "RECENTLY PLAYED";
                _shown = games.Where(g => g.LastActivity.HasValue).OrderByDescending(g => g.LastActivity.Value)
                    .Take(MaxResults).Select(g => new Result { Game = g }).ToList();
            }
            else
            {
                var ranked = games
                    .Select(g => new { Result = new Result { Game = g }, Score = Search.Score(g.Name, query), Kind = 0, Recent = (g.LastActivity ?? DateTime.MinValue).Ticks, Name = g.Name })
                    .Where(r => r.Score.HasValue)
                    .ToList();
                if (_plugin.State.SearchWindowsApps)
                {
                    // An app that's also in Playnite shows once, as the Playnite entry.
                    var inPlaynite = new HashSet<string>(games.Select(g => g.Name), StringComparer.OrdinalIgnoreCase);
                    ranked.AddRange(_plugin.WindowsApps.Apps
                        .Where(a => !inPlaynite.Contains(a.Name))
                        .Select(a => new { Result = new Result { App = a }, Score = Best(Search.Score(a.Name, query), KeywordScore(a, query)), Kind = 1, Recent = (long)_plugin.WindowsApps.UseCount(a), Name = a.Name })
                        .Where(r => r.Score.HasValue));
                }
                // Better match first; on equal matches Playnite entries before apps, then the most used.
                _shown = ranked
                    .OrderBy(r => r.Score.Value)
                    .ThenBy(r => r.Kind)
                    .ThenByDescending(r => r.Recent)
                    .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Take(MaxResults)
                    .Select(r => r.Result)
                    .ToList();
                Caption.Text = _shown.Count > 0 ? "RESULTS" : "NOTHING MATCHES \"" + query.ToUpperInvariant() + "\"";
                _shown.Add(new Result { WindowsQuery = _text() });
            }
            _selected = 0;
            if (selectedKey != null)
                _selected = Math.Max(0, _shown.FindIndex(r => r.Key == selectedKey));
            BuildRows();
        }

        // A match on the program's file name ranks after every match on a name, since many shortcuts run the same
        // program (several Start menu entries run powershell.exe).
        private const int KeywordRank = 10;

        private static int? KeywordScore(WindowsApp app, string query) =>
            app.Keyword == null ? null : Search.Score(app.Keyword, query) + KeywordRank;

        private static int? Best(int? a, int? b) => a.HasValue && b.HasValue ? Math.Min(a.Value, b.Value) : a ?? b;

        private void BuildRows()
        {
            Rows.Children.Clear();
            for (var i = 0; i < _shown.Count; i++)
                Rows.Children.Add(Row(_shown[i], i));
            UpdateHint();
        }

        // A row like the Windows search one, for measuring.
        public FrameworkElement SampleRow() => Row(new Result { WindowsQuery = "x" }, -1);

        private FrameworkElement Row(Result result, int index)
        {
            var api = _plugin.PlayniteApi;
            var image = new Image { Width = 32, Height = 32, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Fant);
            FrameworkElement icon = image;
            string title, problem = null;
            var details = new List<string>();

            if (result.Game != null)
            {
                var game = result.Game;
                image.Source = GameIcon(game);
                title = game.Name;
                var tag = game.Tags?.FirstOrDefault()?.Name;
                var category = game.Categories?.FirstOrDefault()?.Name;
                if (tag != null) details.Add(tag);
                if (category != null) details.Add(category);
                var state = _plugin.RunStateOf(game.Id);
                if (state == RunState.Running) details.Add("Running");
                else if (state == RunState.Launching) details.Add("Launching…");
                else if (!game.IsInstalled) details.Add("Not installed");
                problem = LaunchCheck.Problem(api, game);
                if (problem != null) details.Add("Won't launch");
            }
            else if (result.App != null)
            {
                image.Source = _plugin.WindowsApps.Icon(result.App, 64); // drawn at 32, so sharp up to 200% scaling
                title = result.App.Name;
                details.Add("App");
            }
            else
            {
                var glyph = new TextBlock { Text = "\uE721", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 20, Width = 32, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
                Theme(glyph, TextBlock.ForegroundProperty, "TextBrushDarker", Dim);
                icon = glyph;
                title = "Search Windows for \u201C" + result.WindowsQuery.Trim() + "\u201D";
                details.Add("Files, settings and the web");
            }

            var name = new TextBlock { Text = title, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis };
            Theme(name, TextBlock.ForegroundProperty, "TextBrush", Brushes.White);
            var sub = new TextBlock { Text = string.Join("  ·  ", details), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            if (problem != null) sub.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B));
            else Theme(sub, TextBlock.ForegroundProperty, "TextBrushDarker", Dim);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(name);
            text.Children.Add(sub);
            var row = new DockPanel();
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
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
                Activate(result, false, false); // a search result opens on a single click, unlike Home's tiles
                e.Handled = true;
            };
            return item;
        }

        private void UpdateHint()
        {
            var current = _selected < _shown.Count ? _shown[_selected] : null;
            var parts = new List<string>();
            if (current?.Game != null) parts.Add("Enter  play     Ctrl+Enter  show in Home");
            else if (current?.App != null)
            {
                parts.Add("Enter  open");
                if (current.App.ExePath != null) parts.Add("Ctrl+Shift+Enter  as admin");
                if (_plugin.WindowsApps.CanShowLocation(current.App)) parts.Add("Ctrl+Enter  file location");
            }
            else if (current != null) parts.Add("Enter  search Windows");
            if (_text().Trim().Length > 0 && current?.WindowsQuery == null) parts.Add("Shift+Enter  search Windows");
            parts.Add("Esc  close");
            Hint.Text = string.Join("     ", parts);
        }

        internal static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0xA3, 0xA3, 0xA3));

        // This window isn't inside Playnite's main window, so only app-wide theme resources reach it; fall back when the theme keeps them elsewhere.
        internal static void Theme(FrameworkElement element, DependencyProperty property, string key, Brush fallback)
        {
            if (Application.Current.TryFindResource(key) != null)
                element.SetResourceReference(property, key);
            else
                element.SetValue(property, fallback);
        }

        public void SetSelected(int index)
        {
            if (_shown.Count == 0)
                return;
            _selected = Math.Max(0, Math.Min(_shown.Count - 1, index));
            for (var i = 0; i < Rows.Children.Count; i++)
                ((Border)Rows.Children[i]).Background = i == _selected ? new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent;
            UpdateHint();
        }

        private void Activate(Result result, bool ctrl, bool shift)
        {
            if (result.Game != null)
            {
                _close();
                if (ctrl) _plugin.ShowInHome(result.Game);
                else _plugin.Launch(result.Game);
            }
            else if (result.App != null)
            {
                if (ctrl && !shift && !_plugin.WindowsApps.CanShowLocation(result.App))
                    return;
                _close();
                if (ctrl && !shift) _plugin.WindowsApps.ShowLocation(result.App);
                else _plugin.WindowsApps.Open(result.App, ctrl && shift);
            }
            else
            {
                _close();
                _plugin.SearchWindows(result.WindowsQuery.Trim());
            }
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
