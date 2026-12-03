using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace HomeShelves
{
    // Details for the selected tile: the hero image at its own proportions on the left, with the game's logo,
    // and a panel on the right with Play, stats, a short description and actions, over a blurred copy of the art.
    // It scrolls with the page; a compact bar sticks to the top once it's out of view.
    internal class Banner
    {
        private const double HeroAspect = 3840.0 / 1240.0;   // Steam's library hero size
        private const double MinPanelWidth = 420;
        private const double DescriptionLine = 19;

        private readonly Func<string, int, BitmapImage> _loadDatabaseImage;
        private readonly Func<string, int, BitmapImage> _loadFile;
        private readonly Func<Guid, RunState> _runState;
        private readonly Func<Game, string> _problemOf;
        private readonly Border _playButton;
        private readonly TextBlock _problem;

        private readonly Grid _layout;
        private readonly Border _backdrop;
        private readonly Grid _hero;
        private readonly Border _art;
        private readonly Image _logo;
        private readonly TextBlock _title;
        private readonly TextBlock _playText;
        private readonly WrapPanel _stats;
        private readonly WrapPanel _meta;
        private readonly WrapPanel _chips;
        private readonly StackPanel _links;
        private readonly TextBlock _description;
        private readonly Button _favorite;
        private readonly Button _launcher;
        private Launchers.Page _launcherPage;

        public FrameworkElement Top { get; }
        public InfoBar Sticky { get; }

        public Banner(Func<string, int, BitmapImage> loadDatabaseImage, Func<string, int, BitmapImage> loadFile,
                      Action play, Action favorite, Func<Guid, RunState> runState, Func<Game, string> problem)
        {
            _loadDatabaseImage = loadDatabaseImage;
            _loadFile = loadFile;
            _runState = runState;
            _problemOf = problem;

            // Backdrop: the same art, blurred and darkened, behind the whole banner.
            _backdrop = new Border { Effect = new BlurEffect { Radius = 60 }, Margin = new Thickness(-60) };
            var dark = BarColor();
            var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(0xB8, dark.R, dark.G, dark.B)) };

            _art = new Border();
            _logo = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(28, 0, 0, 22),
                Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 0, Opacity = 0.7 }
            };
            RenderOptions.SetBitmapScalingMode(_logo, BitmapScalingMode.Fant);
            _title = new TextBlock
            {
                FontSize = 34,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(28, 0, 28, 22),
                Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 0.9 }
            };
            _title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            _hero = new Grid { ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left };
            _hero.Children.Add(_art);
            _hero.Children.Add(_logo);
            _hero.Children.Add(_title);

            // Right panel.
            _playText = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            var playButton = PlayButton(_playText, false, play);
            _playButton = playButton;
            _problem = new TextBlock { FontSize = 13, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)) };
            // Playnite's own page for the game stays a right-click away on the tile (Details).
            _favorite = StarButton(favorite);
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            actions.Children.Add(playButton);
            // The star comes before "Open in …", which only some games have, so it stays in the same place on every game.
            actions.Children.Add(_favorite);
            _launcher = SideButton(string.Empty, OpenLauncher);
            actions.Children.Add(_launcher);

            _stats = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
            _meta = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            _chips = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            _links = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            _description = new TextBlock
            {
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = DescriptionLine,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight
            };
            _description.SetResourceReference(TextBlock.ForegroundProperty, "TextBrushDarker");
            // The description fills whatever height is left, cut at a whole line.
            var descriptionArea = new Border { Child = _description, ClipToBounds = true, Margin = new Thickness(0, 12, 0, 0), VerticalAlignment = VerticalAlignment.Stretch };
            descriptionArea.SizeChanged += (s, e) =>
                _description.MaxHeight = Math.Floor(e.NewSize.Height / DescriptionLine) * DescriptionLine;

            var panel = new DockPanel { Margin = new Thickness(28, 22, 28, 16), LastChildFill = true };
            foreach (var part in new FrameworkElement[] { actions, _problem, _stats, _meta, _chips })
            {
                DockPanel.SetDock(part, Dock.Top);
                panel.Children.Add(part);
            }
            DockPanel.SetDock(_links, Dock.Bottom);
            panel.Children.Add(_links);
            panel.Children.Add(descriptionArea);

            _layout = new Grid { ClipToBounds = true, Margin = new Thickness(HomeView.PageLeft, 10, HomeView.PageLeft, 4) };
            _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumnSpan(_backdrop, 2);
            Grid.SetColumnSpan(dim, 2);
            Grid.SetColumn(panel, 1);
            _layout.Children.Add(_backdrop);
            _layout.Children.Add(dim);
            _layout.Children.Add(_hero);
            _layout.Children.Add(panel);
            Top = _layout;

            Sticky = new InfoBar(play, favorite, runState);
        }

        // Shows the whole hero at its own proportions: about 55% of the width, no taller than 40% of the page,
        // and always leaving the panel beside it a usable width.
        public void Resize(double width, double height)
        {
            var available = Math.Max(0, width - 60);
            var heroWidth = Math.Min(available * 0.55, height * 0.4 * HeroAspect);
            heroWidth = Math.Max(420, Math.Min(heroWidth, available - MinPanelWidth));
            _hero.Width = heroWidth;
            _hero.Height = heroWidth / HeroAspect;
            _layout.Height = _hero.Height;
            _logo.MaxHeight = _hero.Height * 0.5;
            _logo.MaxWidth = heroWidth * 0.5;
        }

        public void Show(Game game)
        {
            Sticky.Show(game);
            PaintPlay(_playButton, _playText, game, _runState(game.Id));
            var problem = _problemOf(game);
            _problem.Text = problem == null ? string.Empty : "Won't launch: " + problem;
            _problem.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
            PaintStar(_favorite, game.Favorite);
            _launcherPage = Launchers.LibraryPage(game);
            _launcher.Content = _launcherPage == null ? null : "Open in " + _launcherPage.Launcher;
            _launcher.Visibility = _launcherPage == null ? Visibility.Collapsed : Visibility.Visible;

            _stats.Children.Clear();
            foreach (var stat in Stats(game))
                _stats.Children.Add(Stat(stat.Key, stat.Value));
            _meta.Children.Clear();
            var developers = game.Developers?.Select(d => d.Name).Take(2).ToList();
            if (developers != null && developers.Count > 0)
                _meta.Children.Add(Stat("DEVELOPER", string.Join(", ", developers)));
            if (game.ReleaseDate.HasValue && game.ReleaseDate.Value.Year > 0)
                _meta.Children.Add(Stat("RELEASED", FormatRelease(game.ReleaseDate.Value)));
            if (game.Source != null)
                _meta.Children.Add(Stat("LIBRARY", game.Source.Name));
            if (game.CompletionStatus != null)
                _meta.Children.Add(Stat("STATUS", game.CompletionStatus.Name));

            _chips.Children.Clear();
            if (game.CriticScore.HasValue)
                _chips.Children.Add(Chip("Critics " + game.CriticScore.Value, true));
            if (game.CommunityScore.HasValue)
                _chips.Children.Add(Chip("Community " + game.CommunityScore.Value, true));
            foreach (var feature in game.Features?.Select(f => f.Name).Take(5) ?? Enumerable.Empty<string>())
                _chips.Children.Add(Chip(feature, false));
            _chips.Visibility = _chips.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            _links.Children.Clear();
            foreach (var link in PickLinks(game))
                _links.Children.Add(LinkButton(link));
            _links.Visibility = _links.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            _description.Text = PlainText(game.Description);

            var steamHero = SteamArt.Hero(game);
            var art = (steamHero != null ? _loadFile(steamHero, 2400) : null)
                      ?? _loadDatabaseImage(game.BackgroundImage, 2400);
            if (art != null)
            {
                _art.Effect = null;
                _art.Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
                _backdrop.Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
            }
            else if (_loadDatabaseImage(game.CoverImage, 600) is BitmapImage cover)
            {
                // No wide art: a blurred, zoomed cover still gives the hero the game's colours.
                _art.Effect = new BlurEffect { Radius = 30 };
                _art.Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
                _backdrop.Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
            }
            else
            {
                _art.Effect = null;
                _art.SetResourceReference(Border.BackgroundProperty, "NormalBrushDark");
                _backdrop.SetResourceReference(Border.BackgroundProperty, "NormalBrushDark");
            }

            var logoPath = SteamArt.Logo(game);
            var logo = logoPath != null ? _loadFile(logoPath, 1280) : null;
            _logo.Source = logo;
            _logo.Visibility = logo != null ? Visibility.Visible : Visibility.Collapsed;
            _title.Text = game.Name;
            _title.Visibility = logo != null ? Visibility.Collapsed : Visibility.Visible;
        }

        internal static KeyValuePair<string, string>[] Stats(Game game)
        {
            var stats = new List<KeyValuePair<string, string>>();
            if (game.LastActivity.HasValue)
                stats.Add(new KeyValuePair<string, string>("LAST PLAYED", game.LastActivity.Value.ToString("d MMM yyyy", CultureInfo.CurrentCulture)));
            if (game.Playtime > 0)
                stats.Add(new KeyValuePair<string, string>("PLAY TIME", FormatPlaytime(game.Playtime)));
            if (game.InstallSize.HasValue && game.InstallSize.Value > 0)
                stats.Add(new KeyValuePair<string, string>("SIZE", (game.InstallSize.Value / 1073741824.0).ToString("0.0", CultureInfo.CurrentCulture) + " GB"));
            var genres = game.Genres?.Select(g => g.Name).Take(3).ToList();
            if (genres != null && genres.Count > 0)
                stats.Add(new KeyValuePair<string, string>("GENRES", string.Join(", ", genres)));
            return stats.ToArray();
        }

        internal static FrameworkElement Stat(string label, string value)
        {
            var top = new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeights.SemiBold };
            top.SetResourceReference(TextBlock.ForegroundProperty, "TextBrushDarker");
            var bottom = new TextBlock { Text = value, FontSize = 14, Margin = new Thickness(0, 2, 0, 0) };
            bottom.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var stat = new StackPanel { Margin = new Thickness(0, 0, 28, 6) };
            stat.Children.Add(top);
            stat.Children.Add(bottom);
            return stat;
        }

        private static string FormatRelease(ReleaseDate date)
        {
            if (date.Month.HasValue && (date.Month.Value < 1 || date.Month.Value > 12))
                return date.Year.ToString(CultureInfo.InvariantCulture);
            if (date.Month.HasValue && date.Day.HasValue && (date.Day.Value < 1 || date.Day.Value > DateTime.DaysInMonth(date.Year, date.Month.Value)))
                return new DateTime(date.Year, date.Month.Value, 1).ToString("MMM yyyy", CultureInfo.CurrentCulture);
            if (date.Month.HasValue && date.Day.HasValue)
                return new DateTime(date.Year, date.Month.Value, date.Day.Value).ToString("d MMM yyyy", CultureInfo.CurrentCulture);
            if (date.Month.HasValue)
                return new DateTime(date.Year, date.Month.Value, 1).ToString("MMM yyyy", CultureInfo.CurrentCulture);
            return date.Year.ToString(CultureInfo.InvariantCulture);
        }

        private static FrameworkElement Chip(string text, bool emphasised)
        {
            var label = new TextBlock { Text = text, FontSize = 12 };
            label.SetResourceReference(TextBlock.ForegroundProperty, emphasised ? "TextBrush" : "TextBrushDarker");
            return new Border
            {
                Child = label,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 3, 9, 3),
                Margin = new Thickness(0, 0, 6, 6),
                Background = new SolidColorBrush(Color.FromArgb(emphasised ? (byte)0x40 : (byte)0x26, 0xFF, 0xFF, 0xFF))
            };
        }

        // The store page for the game's own library first, then the official site and a wiki; four at most.
        private static List<Link> PickLinks(Game game)
        {
            var links = game.Links?.Where(l => !string.IsNullOrEmpty(l.Url) && Uri.IsWellFormedUriString(l.Url, UriKind.Absolute)).ToList();
            if (links == null || links.Count == 0)
                return new List<Link>();

            int Rank(Link l)
            {
                var name = l.Name ?? string.Empty;
                if (game.Source != null && name.Equals(game.Source.Name, StringComparison.OrdinalIgnoreCase)) return 0;
                if (name.IndexOf("official", StringComparison.OrdinalIgnoreCase) >= 0) return 1;
                if (name.IndexOf("wiki", StringComparison.OrdinalIgnoreCase) >= 0 && name.IndexOf("wikipedia", StringComparison.OrdinalIgnoreCase) < 0) return 2;
                if (name.Equals("Discord", StringComparison.OrdinalIgnoreCase) || name.Equals("Subreddit", StringComparison.OrdinalIgnoreCase)) return 3;
                return 9;
            }
            return links.OrderBy(Rank).Take(4).ToList();
        }

        private void OpenLauncher()
        {
            if (_launcherPage == null)
                return;
            try { System.Diagnostics.Process.Start(_launcherPage.Uri); }
            catch (Exception ex) { Playnite.SDK.LogManager.GetLogger().Warn(ex, "Home Shelves: couldn't open " + _launcherPage.Uri); }
        }

        private static FrameworkElement LinkButton(Link link)
        {
            var text = new TextBlock { Text = link.Name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            var icon = new TextBlock { Text = "\uE8A7", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 11, Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var content = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 20, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = link.Url };
            content.Children.Add(text);
            content.Children.Add(icon);
            void Paint(string key) { text.SetResourceReference(TextBlock.ForegroundProperty, key); icon.SetResourceReference(TextBlock.ForegroundProperty, key); }
            Paint("TextBrushDarker");
            content.MouseEnter += (s, e) => Paint("TextBrush");
            content.MouseLeave += (s, e) => Paint("TextBrushDarker");
            content.MouseLeftButtonUp += (s, e) =>
            {
                try { System.Diagnostics.Process.Start(Launchers.LaunchUrl(link.Url)); }
                catch (Exception ex) { Playnite.SDK.LogManager.GetLogger().Warn(ex, "Home Shelves: couldn't open " + link.Url); }
            };
            return content;
        }

        private static string FormatPlaytime(ulong seconds)
        {
            var hours = seconds / 3600;
            var minutes = seconds % 3600 / 60;
            return hours > 0 ? $"{hours}h {minutes}m" : $"{minutes}m";
        }

        // Playnite descriptions are HTML; keep the text of the first part only.
        private static string PlainText(string html)
        {
            if (string.IsNullOrEmpty(html))
                return string.Empty;
            var text = Regex.Replace(html, @"<br\s*/?>|</p>|</li>|</h\d>", "\n", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, "<[^>]+>", string.Empty);
            text = WebUtility.HtmlDecode(text);
            text = Regex.Replace(text, @"[ \t]+", " ");
            text = Regex.Replace(text, @"\s*\n\s*", "\n").Trim();
            var firstBreak = text.IndexOf("\n\n", StringComparison.Ordinal);
            if (firstBreak > 200)
                text = text.Substring(0, firstBreak);
            return text.Length > 600 ? text.Substring(0, 600) : text;
        }

        private static readonly Brush PlayGreen = new SolidColorBrush(Color.FromRgb(0x4C, 0xA8, 0x2C));
        private static readonly Brush RunningBlue = new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xB5));
        private static readonly Brush LaunchingGrey = new SolidColorBrush(Color.FromRgb(0x5A, 0x63, 0x70));

        // Play, Install, Launching… or Running (clicking Running switches to the game's window when it has one).
        internal static void PaintPlay(Border button, TextBlock text, Game game, RunState state)
        {
            switch (state)
            {
                case RunState.Running:
                    text.Text = "Running";
                    button.Background = RunningBlue;
                    button.ToolTip = "Switch to it";
                    break;
                case RunState.Launching:
                    text.Text = "Launching…";
                    button.Background = LaunchingGrey;
                    button.ToolTip = null;
                    break;
                default:
                    text.Text = game.IsInstalled ? "Play" : "Install";
                    button.Background = PlayGreen;
                    button.ToolTip = null;
                    break;
            }
        }

        internal static Color BarColor() => Application.Current?.TryFindResource("MainColorDark") is Color c ? c : Color.FromRgb(0x14, 0x14, 0x18);

        // A fixed Steam-like green: some themes' accent is pale, which makes white text unreadable.
        internal static Border PlayButton(TextBlock text, bool compact, Action play)
        {
            var icon = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = compact ? 13 : 16, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(icon);
            content.Children.Add(text);
            var button = new Border
            {
                Child = content,
                CornerRadius = new CornerRadius(4),
                Padding = compact ? new Thickness(20, 7, 20, 7) : new Thickness(30, 11, 34, 11),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Background = PlayGreen
            };
            button.MouseEnter += (s, e) => button.Opacity = 0.85;
            button.MouseLeave += (s, e) => button.Opacity = 1;
            button.MouseLeftButtonUp += (s, e) => play();
            return button;
        }

        // Favorite as a square star button, gold when the game is a favorite.
        internal static Button StarButton(Action onClick)
        {
            var button = SideButton(string.Empty, onClick);
            button.MinWidth = 0;
            button.Padding = new Thickness(0);
            button.FontSize = 18;
            button.SetBinding(FrameworkElement.WidthProperty, new System.Windows.Data.Binding("ActualHeight") { RelativeSource = System.Windows.Data.RelativeSource.Self });
            return button;
        }

        internal static readonly Brush Gold = new SolidColorBrush(Color.FromRgb(0xF5, 0xC5, 0x18));

        internal static void PaintStar(Button star, bool favorite)
        {
            star.Content = favorite ? "\u2605" : "\u2606";
            star.ToolTip = favorite ? "Remove from favorites" : "Add to favorites";
            if (favorite)
                star.Foreground = Gold;
            else
                star.ClearValue(Control.ForegroundProperty);
        }

        internal static Button SideButton(string text, Action onClick)
        {
            // As tall as the Play button beside it, so the row reads as one bar.
            var button = new Button { Content = text, MinWidth = 100, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 6, 14, 6), Focusable = false, VerticalAlignment = VerticalAlignment.Stretch };
            button.Click += (s, e) => onClick();
            return button;
        }

        // The compact bar pinned to the top once the banner has scrolled away.
        internal class InfoBar
        {
            private readonly TextBlock _name;
            private readonly TextBlock _playText;
            private readonly StackPanel _stats;
            private readonly Button _favorite;

            public Border Root { get; }

            private readonly Func<Guid, RunState> _runState;
            private readonly Border _playButton;

            public InfoBar(Action play, Action favorite, Func<Guid, RunState> runState)
            {
                _runState = runState;
                _playText = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
                _name = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420 };
                _name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                _stats = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 0, 0) };
                _favorite = StarButton(favorite);

                var left = new StackPanel { Orientation = Orientation.Horizontal };
                left.Children.Add(_name);
                _playButton = PlayButton(_playText, true, play);
                left.Children.Add(_playButton);
                left.Children.Add(_stats);
                var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                actions.Children.Add(_favorite);

                var grid = new Grid();
                grid.Children.Add(left);
                grid.Children.Add(actions);
                Root = new Border { Child = grid, Padding = new Thickness(HomeView.PageLeft, 8, HomeView.PageLeft, 8), Background = new SolidColorBrush(BarColor()), Visibility = Visibility.Collapsed };
            }

            public void Show(Game game)
            {
                _name.Text = game.Name;
                PaintPlay(_playButton, _playText, game, _runState(game.Id));
                PaintStar(_favorite, game.Favorite);
                _stats.Children.Clear();
                foreach (var stat in Stats(game))
                    _stats.Children.Add(Stat(stat.Key, stat.Value));
            }
        }
    }
}
