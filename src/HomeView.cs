using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace HomeShelves
{
    // Home page: tabs (All + one per tag), search, a details banner for the selected tile,
    // and sections of tiles laid out as scrolling rows or a wrapping grid.
    internal class HomeView : UserControl
    {
        private const double BaseTileWidth = 150;
        private const double BaseTileHeight = 200;
        private const int RecentCount = 12;
        private const string IconFont = "Segoe MDL2 Assets";
        private const double IconGap = 20; // between the header icons on the right
        // Gap between the sidebar and the page, matching Playnite's own views.
        internal const double PageLeft = 12;
        private const double TabTextSize = 22;

        private readonly HomeShelvesPlugin _plugin;
        private readonly IPlayniteAPI _api;
        private readonly HomeState _state;

        private readonly ScrollViewer _root;
        private readonly StackPanel _tabs;
        private readonly StackPanel _layoutSwitch;
        private readonly TextBox _search;
        private readonly SearchList _list;
        private readonly SearchPanel _panel;         // the search bar, which opens into the result list
        private readonly Border _searchPlaceholder;  // keeps the bar's place in the header; the bar floats over it
        private Action _appsChanged;
        private readonly TextBlock _gear;
        private readonly TextBlock _update;
        private readonly Action _updateChanged;

        private readonly Grid _header;
        private readonly Banner _banner;
        private readonly StackPanel _page;

        private readonly List<Border> _tiles = new List<Border>();
        private readonly Dictionary<Guid, List<Border>> _framesByGame = new Dictionary<Guid, List<Border>>();
        private readonly Dictionary<string, BitmapImage> _images = new Dictionary<string, BitmapImage>();
        private readonly HashSet<string> _expanded = new HashSet<string>();
        private readonly List<Game> _visible;

        private StackPanel _sections;
        private Game _selected;
        private Border _selectedFrame;
        private string _selectedSection;
        private string _currentSection;
        private readonly Dictionary<Border, Border> _runBadges = new Dictionary<Border, Border>();
        private readonly Dictionary<Guid, string> _problems = new Dictionary<Guid, string>();
        private readonly Border _settingsPanel;
        private DockPanel _layout;

        private double TileWidth => BaseTileWidth * _state.TileScale;
        private double TileHeight => BaseTileHeight * _state.TileScale;

        public HomeView(HomeShelvesPlugin plugin)
        {
            _plugin = plugin;
            _api = plugin.PlayniteApi;
            _state = plugin.State;
            Focusable = true;
            FocusVisualStyle = null;
            Resources.Add(typeof(ScrollBar), Styles.ScrollBar);

            _visible = _api.Database.Games.Where(g => !g.Hidden).ToList();
            if (_state.TagId.HasValue && _api.Database.Tags.Get(_state.TagId.Value) == null)
                _state.TagId = null;

            // Header: tabs on the left; search, layout switch and settings on the right.
            _tabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _layoutSwitch = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            _panel = new SearchPanel(_plugin, () => { _search.Text = string.Empty; Focus(); }, 14, new Thickness(10, 5, 10, 5))
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Width = BarWidth
            };
            WindowChrome.SetIsHitTestVisibleInChrome(_panel, true);
            _search = _panel.Box;
            _search.ToolTip = "Search everything (or just start typing)";
            _list = _panel.List;
            _search.TextChanged += (s, e) => OnSearchChanged();
            _gear = Glyph("", 18);
            _gear.Cursor = Cursors.Hand;
            _gear.ToolTip = "Home settings";
            _gear.MouseLeftButtonUp += (s, e) => ToggleSettings();

            // Playnite's notifications aren't visible on Home, so a newer release also shows here, as a green download
            // icon beside the gear. The arrow is drawn 4 units narrower than its glyph box on each side, so the margins
            // take that back and its visible gaps match the other header icons.
            _update = Glyph("\uE896", 18);
            _update.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xA8, 0x2C));
            _update.Cursor = Cursors.Hand;
            _update.Background = Brushes.Transparent;
            _update.Margin = new Thickness(-4, 0, IconGap - 4, 0);
            WindowChrome.SetIsHitTestVisibleInChrome(_update, true);
            _update.MouseLeftButtonUp += (s, e) => Updater.OfferPending(_plugin.PlayniteApi);
            _updateChanged = ShowUpdate;
            ShowUpdate();

            _searchPlaceholder = new Border { Width = BarWidth, VerticalAlignment = VerticalAlignment.Center };
            _searchPlaceholder.LayoutUpdated += (s, e) => PlaceSearch();
            _panel.SizeChanged += (s, e) => { if (!_panel.Expanded) _searchPlaceholder.Height = _panel.ActualHeight; };
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(_searchPlaceholder);
            right.Children.Add(_layoutSwitch);
            right.Children.Add(_update);
            right.Children.Add(_gear);

            // The window's caption buttons sit over the top-right corner, so keep clear of them,
            // and let clicks through the window chrome to the header controls.
            // Whole pixels throughout the header, so icons are drawn where the underline fitting measured them.
            _header = new Grid { Margin = new Thickness(PageLeft, 14, 150, 6), UseLayoutRounding = true };
            _header.Children.Add(_tabs);
            _header.Children.Add(right);
            WindowChrome.SetIsHitTestVisibleInChrome(_tabs, true);
            WindowChrome.SetIsHitTestVisibleInChrome(right, true);

            _banner = new Banner(LoadImage, LoadFile, () => Launch(_selected), () => ToggleFavorite(_selected),
                                 id => _plugin.RunStateOf(id), ProblemOf);
            _settingsPanel = BuildSettings();
            _page = new StackPanel();

            _root = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false
            };

            _root.Content = _page;
            _root.ScrollChanged += (s, e) => UpdateSticky();

            _layout = new DockPanel();
            DockPanel.SetDock(_header, Dock.Top);
            DockPanel.SetDock(_banner.Sticky.Root, Dock.Top);
            _layout.Children.Add(_header);
            _layout.Children.Add(_banner.Sticky.Root);
            _layout.Children.Add(_root);
            // The settings card floats over the page, anchored under the gear.
            var host = new Grid();
            host.Children.Add(_layout);
            host.Children.Add(_panel);
            host.Children.Add(_settingsPanel);
            Content = host;

            SizeChanged += (s, e) =>
            {
                _banner.Resize(ActualWidth, ActualHeight);
                KeepClearOfCaptionButtons();
                if (_settingsPanel.Visibility == Visibility.Visible)
                    PlaceSettings();
                PlaceSearch();
            };

            PreviewKeyDown += OnPreviewKeyDown;
            PreviewTextInput += OnPreviewTextInput;
            PreviewMouseDown += OnPreviewMouseDown;
            Loaded += (s, e) =>
            {
                _plugin.CurrentHome = this;
                _banner.Resize(ActualWidth, ActualHeight);
                KeepClearOfCaptionButtons();
                Focus();
                TakePendingSearch();
                TakePendingSelect();
                _appsChanged = () => { if (_panel.Expanded) _list.Refresh(true); };
                _plugin.WindowsApps.Changed += _appsChanged;
                Updater.PendingChanged += _updateChanged;
                ShowUpdate();
            };
            Unloaded += (s, e) =>
            {
                _plugin.WindowsApps.Changed -= _appsChanged;
                Updater.PendingChanged -= _updateChanged;
                if (_plugin.CurrentHome == this)
                    _plugin.CurrentHome = null;
            };

            BuildTabs();
            BuildLayoutSwitch();
            Rebuild();

            var start = _visible.Where(g => g.LastActivity.HasValue).OrderByDescending(g => g.LastActivity.Value).FirstOrDefault();
            if (start != null && _framesByGame.TryGetValue(start.Id, out var startFrames))
                Select(start, startFrames[0], false);
            else if (_tiles.Count > 0)
                Select((Game)_tiles[0].Tag, _tiles[0], false);
        }

        // ---------- header ----------

        private List<Guid?> TabIds()
        {
            var ids = new List<Guid?> { null };
            ids.AddRange(OrderedTags().Select(t => (Guid?)t.Id));
            return ids;
        }

        private void BuildTabs()
        {
            _tabs.Children.Clear();
            _tabs.Children.Add(HeaderTab("All", TabTextSize, () => _state.TagId == null && FilterQuery.Length == 0, () => SetTab(null)));
            foreach (var tag in OrderedTags())
                _tabs.Children.Add(HeaderTab(tag.Name, TabTextSize, () => _state.TagId == tag.Id && FilterQuery.Length == 0, () => SetTab(tag.Id)));
        }

        private void BuildLayoutSwitch()
        {
            _layoutSwitch.Children.Clear();
            var rows = HeaderTab("", 18, () => _state.Layout == HomeLayout.Rows, () => SetLayout(HomeLayout.Rows), IconFont);
            rows.ToolTip = "Rows";
            var grid = HeaderTab("", 18, () => _state.Layout == HomeLayout.Grid, () => SetLayout(HomeLayout.Grid), IconFont);
            grid.ToolTip = "Grid";
            _layoutSwitch.Children.Add(rows);
            _layoutSwitch.Children.Add(grid);
        }

        // A text (or glyph) tab with an orange underline when active.
        private FrameworkElement HeaderTab(string text, double size, Func<bool> isActive, Action activate, string font = null)
        {
            var label = new TextBlock { Text = text, FontSize = size };
            if (font != null)
                label.FontFamily = new FontFamily(font);
            label.VerticalAlignment = VerticalAlignment.Center;
            // The underline is drawn just below the label without taking up layout height,
            // so tabs, icons and the search box all centre on the same line.
            var underline = new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                VerticalAlignment = VerticalAlignment.Bottom,
                RenderTransform = new TranslateTransform(0, 7)
            };
            if (font != null)
                FitUnderlineToIcon(label, underline);
            // Whole pixels, so the underline is as crisp under an icon as under text.
            var tab = new Grid { Margin = new Thickness(0, 0, font != null ? IconGap : 24, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = true };
            if (font != null)
            {
                // Icon tabs are as tall as the text tabs, so every underline sits on the same line instead of
                // hugging the smaller icon.
                var textFont = Application.Current.TryFindResource("FontFamily") as FontFamily ?? SystemFonts.MessageFontFamily;
                tab.Height = Math.Round(textFont.LineSpacing * TabTextSize);
            }
            tab.Children.Add(label);
            tab.Children.Add(underline);

            void Paint(bool hover)
            {
                var active = isActive();
                label.SetResourceReference(TextBlock.ForegroundProperty, active || hover ? "TextBrush" : "TextBrushDarker");
                if (active) underline.SetResourceReference(Border.BackgroundProperty, "GlyphBrush");
                else underline.Background = null;
            }

            tab.Tag = (Action)(() => Paint(false));
            tab.MouseEnter += (s, e) => Paint(true);
            tab.MouseLeave += (s, e) => Paint(false);
            tab.MouseLeftButtonUp += (s, e) => activate();
            Paint(false);
            return tab;
        }

        private void RepaintHeader()
        {
            foreach (FrameworkElement tab in _tabs.Children.Cast<FrameworkElement>().Concat(_layoutSwitch.Children.Cast<FrameworkElement>()))
                ((Action)tab.Tag)();
        }

        private void SetTab(Guid? tagId)
        {
            _state.TagId = tagId;
            _state.Save();
            if (_search.Text.Length > 0)
                _search.Text = string.Empty;
            else
                Rebuild();
            _root.ScrollToTop();
            Focus();
        }

        private void StepTab(int direction)
        {
            var ids = TabIds();
            var index = ids.IndexOf(_state.TagId);
            SetTab(ids[(index + direction + ids.Count) % ids.Count]);
        }

        private void SetLayout(HomeLayout layout)
        {
            _state.Layout = layout;
            _state.Save();
            Rebuild();
            _selectedFrame?.BringIntoView();
        }

        // Settings are a card inside this view rather than a popup window, so opening them doesn't
        // activate a separate window (which pulled Playnite in front of other apps).
        private void ToggleSettings()
        {
            if (_settingsPanel.Visibility == Visibility.Visible)
                CloseSettings();
            else
            {
                PlaceSettings();
                _settingsPanel.Visibility = Visibility.Visible;
            }
            Focus();
        }

        private void CloseSettings() => _settingsPanel.Visibility = Visibility.Collapsed;

        private void PlaceSettings()
        {
            if (!_gear.IsVisible)
                return;
            var gear = _gear.TransformToAncestor(this).Transform(new Point(0, 0));
            var right = Math.Max(8, ActualWidth - gear.X - _gear.ActualWidth);
            var top = gear.Y + _gear.ActualHeight + 10;
            _settingsPanel.Margin = new Thickness(0, top, right - 6, 0);
            _settingsPanel.MaxHeight = Math.Max(200, ActualHeight - top - 16);
        }

        private Border BuildSettings()
        {
            var panel = new StackPanel();
            var title = new TextBlock { Text = "Home settings", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            panel.Children.Add(title);
            StackPanel Group()
            {
                var group = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
                panel.Children.Add(group);
                return group;
            }

            var sizeGroup = Group();
            sizeGroup.Children.Add(SettingLabel("Tile size"));
            var slider = new Slider { Minimum = 0.6, Maximum = 1.6, Value = _state.TileScale, SmallChange = 0.05, LargeChange = 0.1 };
            // Resize the existing tiles live; saving waits until the slider settles.
            var saveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            saveTimer.Tick += (s, e) => { saveTimer.Stop(); _state.Save(); };
            slider.ValueChanged += (s, e) =>
            {
                _state.TileScale = Math.Round(e.NewValue, 2);
                ResizeTiles();
                saveTimer.Stop();
                saveTimer.Start();
            };
            sizeGroup.Children.Add(slider);

            var mainTag = OrderedTags().FirstOrDefault();
            var recentGroup = Group();
            recentGroup.Children.Add(SettingLabel("Recently played shows"));
            var recent = new ComboBox();
            recent.Items.Add("Everything");
            recent.Items.Add(mainTag != null ? "Only " + mainTag.Name : "Only the main tag");
            recent.SelectedIndex = (int)_state.RecentScope;
            recent.SelectionChanged += (s, e) =>
            {
                _state.RecentScope = (RecentScope)recent.SelectedIndex;
                _state.Save();
                Rebuild();
            };
            recentGroup.Children.Add(recent);

            var rarelyGroup = Group();
            rarelyGroup.Children.Add(SettingLabel("Move unused items to \"Rarely used\" after"));
            var dayOptions = new[] { 0, 30, 60, 90, 180 };
            var rarely = new ComboBox();
            foreach (var d in dayOptions)
                rarely.Items.Add(d == 0 ? "Never" : d + " days");
            rarely.SelectedIndex = Math.Max(0, Array.IndexOf(dayOptions, _state.RarelyUsedDays));
            rarely.SelectionChanged += (s, e) =>
            {
                _state.RarelyUsedDays = dayOptions[rarely.SelectedIndex];
                _state.Save();
                Rebuild();
            };
            rarelyGroup.Children.Add(rarely);

            var startGroup = Group();
            startGroup.Children.Add(SettingLabel("Start menu typing opens"));
            var target = new ComboBox();
            target.Items.Add("A quick search window");
            target.Items.Add("Home");
            target.SelectedIndex = (int)_state.WinKeyTarget;
            startGroup.Children.Add(target);
            startGroup.Children.Add(SettingLabel("The quick search window opens"));
            var position = new PositionPicker(_plugin, _state.QuickSearchPosition, chosen =>
            {
                _state.QuickSearchPosition = chosen;
                _state.Save();
            });
            void ShowPositionEnabled()
            {
                position.IsEnabled = _state.WinKeyTarget == WinKeyTarget.QuickSearch;
                position.Opacity = position.IsEnabled ? 1 : 0.4;
            }
            ShowPositionEnabled();
            target.SelectionChanged += (s, e) =>
            {
                _state.WinKeyTarget = (WinKeyTarget)target.SelectedIndex;
                ShowPositionEnabled();
                _state.Save();
            };
            startGroup.Children.Add(position);

            var homeSearchGroup = Group();
            homeSearchGroup.Children.Add(SettingLabel("Typing on Home shows"));
            var homeSearch = new ComboBox();
            homeSearch.Items.Add("A results list");
            homeSearch.Items.Add("Filtered shelves");
            homeSearch.Items.Add("Both");
            homeSearch.SelectedIndex = (int)_state.HomeSearchMode;
            homeSearch.SelectionChanged += (s, e) =>
            {
                _state.HomeSearchMode = (HomeSearchMode)homeSearch.SelectedIndex;
                _state.Save();
                OnSearchChanged();
            };
            homeSearchGroup.Children.Add(homeSearch);

            var checks = Group();
            var openOnStart = new CheckBox { Content = Wrapped("Open Playnite on Home"), IsChecked = _state.OpenOnStart, Margin = new Thickness(0, 12, 0, 0) };
            openOnStart.Click += (s, e) =>
            {
                _state.OpenOnStart = openOnStart.IsChecked == true;
                _state.Save();
            };
            checks.Children.Add(openOnStart);
            var updates = new CheckBox { Content = Wrapped("Check for updates when Playnite starts"), IsChecked = _state.CheckUpdates, Margin = new Thickness(0, 8, 0, 0), ToolTip = "A newer Home Shelves release shows a notification and a download icon on Home; either one shows what's new, with the option to install." };
            updates.Click += (s, e) =>
            {
                _state.CheckUpdates = updates.IsChecked == true;
                _state.Save();
            };
            checks.Children.Add(updates);

            var winKey = new CheckBox
            {
                Content = Wrapped("Typing in the Start menu searches Playnite"),
                IsChecked = _state.WinKeySearch,
                Margin = new Thickness(0, 8, 0, 0),
                ToolTip = "Press Win and start typing to search Playnite instead. The search's last row (or Shift+Enter) hands the text to Windows search."
            };
            winKey.Click += (s, e) => _plugin.SetWinKeySearch(winKey.IsChecked == true);
            checks.Children.Add(winKey);
            var apps = new CheckBox
            {
                Content = Wrapped("Include Windows apps in the search"),
                IsChecked = _state.SearchWindowsApps,
                Margin = new Thickness(22, 6, 0, 0),
                ToolTip = "The quick search also finds apps from the Start menu's app list, like File Explorer or a browser."
            };
            apps.Click += (s, e) =>
            {
                _state.SearchWindowsApps = apps.IsChecked == true;
                _state.Save();
                if (_state.SearchWindowsApps)
                    _plugin.WindowsApps.Refresh();
            };
            checks.Children.Add(apps);

            var desktop = Group();
            desktop.Children.Add(SettingLabel("Playnite on the desktop"));
            var homeKey = new CheckBox { Content = Wrapped("Win+D shows Playnite"), IsChecked = _state.HomeKey, ToolTip = "Minimizes the other windows and shows Playnite. Press Win+D again to bring them back." };
            var screenOnly = new CheckBox
            {
                Content = Wrapped("Only on Playnite's screen"),
                IsChecked = _state.HomeKeyScreenOnly,
                IsEnabled = _state.HomeKey,
                Margin = new Thickness(22, 6, 0, 0),
                ToolTip = "Win+D only minimizes the windows on the screen Playnite is on."
            };
            homeKey.Click += (s, e) =>
            {
                _plugin.SetHomeKey(homeKey.IsChecked == true);
                screenOnly.IsEnabled = homeKey.IsChecked == true;
            };
            screenOnly.Click += (s, e) =>
            {
                _state.HomeKeyScreenOnly = screenOnly.IsChecked == true;
                _state.Save();
            };
            var stayBehind = new CheckBox
            {
                Content = Wrapped("Clicking Playnite keeps it behind other windows"),
                IsChecked = _state.StayBehind,
                Margin = new Thickness(0, 8, 0, 0),
                ToolTip = "Playnite still comes to the front through Win+D, Alt+Tab or its tray icon."
            };
            stayBehind.Click += (s, e) =>
            {
                _state.StayBehind = stayBehind.IsChecked == true;
                _state.Save();
            };
            var hideTab = new CheckBox { Content = Wrapped("Hide Playnite's taskbar button"), IsChecked = _state.HideTaskbarButton, Margin = new Thickness(0, 8, 0, 0), ToolTip = "Playnite stays in Alt+Tab and the tray." };
            hideTab.Click += (s, e) => _plugin.SetHideTaskbarButton(hideTab.IsChecked == true);
            desktop.Children.Add(homeKey);
            desktop.Children.Add(screenOnly);
            desktop.Children.Add(stayBehind);
            desktop.Children.Add(hideTab);

            var card = new Border
            {
                // Scrolls when the window is too short for the whole card.
                Child = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                Width = 340,
                Padding = new Thickness(18, 14, 18, 16),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5 }
            };
            card.SetResourceReference(Border.BackgroundProperty, "PopupBackgroundBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "PopupBorderBrush");
            WindowChrome.SetIsHitTestVisibleInChrome(card, true);
            return card;
        }

        // An icon font glyph is drawn somewhere inside a wider box, and where exactly depends on the screen's scaling
        // and how the text is rasterized. So the icon is drawn off-screen at the real scaling and the underline is fitted
        // to the pixels it actually covers.
        private static void FitUnderlineToIcon(TextBlock label, Border underline)
        {
            underline.HorizontalAlignment = HorizontalAlignment.Left;
            var fitted = Size.Empty;
            var fittedScale = 0.0;
            label.LayoutUpdated += (s, e) =>
            {
                if (!label.IsVisible || label.ActualWidth <= 0)
                    return;
                var dpi = VisualTreeHelper.GetDpi(label);
                var size = new Size(label.ActualWidth, label.ActualHeight);
                if (size == fitted && dpi.DpiScaleX == fittedScale)
                    return;
                fitted = size;
                fittedScale = dpi.DpiScaleX;

                var width = (int)Math.Ceiling(size.Width * dpi.DpiScaleX);
                var height = (int)Math.Ceiling(size.Height * dpi.DpiScaleY);
                var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    // Mapped one-to-one onto the label's own layout box, not stretched to fit the drawn icon.
                    var brush = new VisualBrush(label)
                    {
                        Stretch = Stretch.None,
                        ViewboxUnits = BrushMappingMode.Absolute,
                        Viewbox = new Rect(size),
                        ViewportUnits = BrushMappingMode.Absolute,
                        Viewport = new Rect(size),
                        AlignmentX = AlignmentX.Left,
                        AlignmentY = AlignmentY.Top
                    };
                    dc.DrawRectangle(brush, null, new Rect(size));
                }
                bitmap.Render(visual);
                var pixels = new byte[width * height * 4];
                bitmap.CopyPixels(pixels, width * 4, 0);

                int left = -1, right = -1;
                for (var x = 0; x < width && left < 0; x++)
                    for (var y = 0; y < height; y++)
                        if (pixels[(y * width + x) * 4 + 3] >= 128) { left = x; break; }
                for (var x = width - 1; x >= 0 && right < 0; x--)
                    for (var y = 0; y < height; y++)
                        if (pixels[(y * width + x) * 4 + 3] >= 128) { right = x; break; }
                if (left < 0)
                    return;
                underline.Margin = new Thickness(left / dpi.DpiScaleX, 0, 0, 0);
                underline.Width = (right - left + 1) / dpi.DpiScaleX;
            };
        }

        private static TextBlock Wrapped(string text) => new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };

        private void ShowUpdate()
        {
            var update = Updater.Pending;
            _update.Visibility = update != null ? Visibility.Visible : Visibility.Collapsed;
            if (update != null)
                _update.ToolTip = "Home Shelves " + update.Version.ToString(3) + " is available. Click to see what's new.";
        }

        private static TextBlock SettingLabel(string text)
        {
            var label = new TextBlock { Text = text, Margin = new Thickness(0, 10, 0, 6) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return label;
        }

        // ---------- content ----------

        private void Rebuild()
        {
            _tiles.Clear();
            _framesByGame.Clear();
            _runBadges.Clear();
            _sections = new StackPanel { Margin = new Thickness(PageLeft, 0, PageLeft - 8, 30) }; // tiles add 8 on their right

            var query = FilterQuery;
            _builtFilter = query;
            if (query.Length > 0)
                BuildResults(query);
            else if (_state.TagId == null)
                BuildAll();
            else
                BuildTag(_state.TagId.Value);

            _page.Children.Clear();
            if (_selected != null && query.Length == 0)
                _page.Children.Add(_banner.Top);
            _page.Children.Add(_sections);
            RepaintHeader();
            UpdateSticky();

            _selectedFrame = null;
            if (_selected != null && _framesByGame.TryGetValue(_selected.Id, out var frames))
            {
                _selectedFrame = frames.FirstOrDefault(f => f.Uid == _selectedSection) ?? frames[0];
                Highlight(_selectedFrame, true);
            }
        }

        private void BuildResults(string query)
        {
            var results = _visible
                .Select(g => new { Game = g, Score = Search.Score(g.Name, query) })
                .Where(r => r.Score.HasValue)
                .OrderBy(r => r.Score.Value)
                .ThenByDescending(r => r.Game.LastActivity ?? DateTime.MinValue)
                .ThenBy(r => SortName(r.Game), StringComparer.CurrentCultureIgnoreCase)
                .Select(r => r.Game)
                .ToList();

            if (results.Count == 0)
            {
                var none = new TextBlock { Text = "Nothing matches \"" + query + "\"", FontSize = 18, Margin = new Thickness(2, 20, 0, 0) };
                none.SetResourceReference(TextBlock.ForegroundProperty, "TextBrushDarker");
                _sections.Children.Add(none);
                return;
            }
            _sections.Children.Add(Section("Results", results, HomeLayout.Grid, null, null));
        }

        private void BuildAll()
        {
            var shown = _visible.Where(g => !_state.Hidden.Contains(g.Id)).ToList();

            var mainTag = OrderedTags().FirstOrDefault();
            var recentPool = _state.RecentScope == RecentScope.MainTag && mainTag != null
                ? shown.Where(g => HasTag(g, mainTag.Id))
                : shown;
            var recent = recentPool.Where(g => g.LastActivity.HasValue).OrderByDescending(g => g.LastActivity.Value).Take(RecentCount).ToList();
            if (recent.Count > 0)
                _sections.Children.Add(Section("Recently played", recent, HomeLayout.Rows, null, null));

            var rarely = shown.Where(IsRarelyUsed).ToList();
            var active = shown.Except(rarely).ToList();

            foreach (var tag in OrderedTags())
                AddSection(tag.Name, active.Where(g => HasTag(g, tag.Id)), "all/" + tag.Id);
            AddSection("Untagged", active.Where(g => g.TagIds == null || g.TagIds.Count == 0), "all/untagged");

            AddCollapsible("Rarely used", rarely, "rare/all");
            AddCollapsible("Hidden", _visible.Where(g => _state.Hidden.Contains(g.Id)), "hidden/all");
        }

        private void BuildTag(Guid tagId)
        {
            var inTag = _visible.Where(g => HasTag(g, tagId)).ToList();
            var shown = inTag.Where(g => !_state.Hidden.Contains(g.Id)).ToList();
            var rarely = shown.Where(IsRarelyUsed).ToList();
            var active = shown.Except(rarely).ToList();

            foreach (var category in _api.Database.Categories.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
                AddSection(category.Name, active.Where(g => g.CategoryIds != null && g.CategoryIds.Contains(category.Id)), "tag/" + tagId + "/" + category.Id);
            AddSection("Other", active.Where(g => g.CategoryIds == null || g.CategoryIds.Count == 0), "tag/" + tagId + "/none");

            AddCollapsible("Rarely used", rarely, "rare/" + tagId);
            AddCollapsible("Hidden", inTag.Where(g => _state.Hidden.Contains(g.Id)), "hidden/" + tagId);
        }

        private void AddSection(string title, IEnumerable<Game> games, string sortKey)
        {
            var list = Order(games, _state.SortFor(sortKey));
            if (list.Count > 0)
                _sections.Children.Add(Section(title, list, _state.Layout, sortKey, null));
        }

        private void AddCollapsible(string title, IEnumerable<Game> games, string key)
        {
            var list = Order(games, SortMode.Name);
            if (list.Count > 0)
                _sections.Children.Add(Section(title, list, _state.Layout, null, key));
        }

        private FrameworkElement Section(string title, List<Game> games, HomeLayout layout, string sortKey, string collapseKey)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 14, 0, 6) };
            var expanded = collapseKey == null || _expanded.Contains(collapseKey);
            _currentSection = title;

            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 8), Background = Brushes.Transparent };
            if (collapseKey != null)
            {
                var chevron = Glyph(expanded ? "" : "", 12);
                chevron.Margin = new Thickness(0, 0, 8, 0);
                header.Children.Add(chevron);
                header.Cursor = Cursors.Hand;
                header.MouseLeftButtonUp += (s, e) =>
                {
                    if (!_expanded.Remove(collapseKey))
                        _expanded.Add(collapseKey);
                    Rebuild();
                };
            }

            var titleText = new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            titleText.SetResourceReference(TextBlock.ForegroundProperty, collapseKey == null ? "TextBrush" : "TextBrushDarker");
            header.Children.Add(titleText);

            if (collapseKey != null)
            {
                var count = new TextBlock { Text = "(" + games.Count + ")", FontSize = 16, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                count.SetResourceReference(TextBlock.ForegroundProperty, "TextBrushDarker");
                header.Children.Add(count);
            }
            if (sortKey != null)
                header.Children.Add(SortSelector(sortKey));
            panel.Children.Add(header);

            if (!expanded)
                return panel;

            if (layout == HomeLayout.Grid)
            {
                var wrap = new WrapPanel();
                foreach (var game in games)
                    wrap.Children.Add(Tile(game, collapseKey != null && collapseKey.StartsWith("hidden")));
                panel.Children.Add(wrap);
                return panel;
            }

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            foreach (var game in games)
                row.Children.Add(Tile(game, collapseKey != null && collapseKey.StartsWith("hidden")));

            var scroller = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                Content = row
            };
            // Plain wheel scrolls the page; Shift+wheel scrolls the row.
            scroller.PreviewMouseWheel += (s, e) =>
            {
                e.Handled = true;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                    scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta);
                else
                    _root.ScrollToVerticalOffset(_root.VerticalOffset - e.Delta);
            };
            panel.Children.Add(scroller);
            return panel;
        }

        private FrameworkElement SortSelector(string sortKey)
        {
            var current = _state.SortFor(sortKey);
            var label = new TextBlock { Text = SortLabel(current) + "  ", FontSize = 13, Margin = new Thickness(14, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
            label.Inlines.Clear();
            label.Inlines.Add(new System.Windows.Documents.Run(SortLabel(current) + " "));
            label.Inlines.Add(new System.Windows.Documents.Run("") { FontFamily = new FontFamily(IconFont), FontSize = 9 });
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrushDarker");
            label.MouseEnter += (s, e) => label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            label.MouseLeave += (s, e) => label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrushDarker");

            var menu = new ContextMenu();
            foreach (SortMode mode in Enum.GetValues(typeof(SortMode)))
            {
                var item = new MenuItem { Header = SortLabel(mode), IsCheckable = true, IsChecked = mode == current };
                item.Click += (s, e) =>
                {
                    _state.Sorts[sortKey] = mode;
                    _state.Save();
                    Rebuild();
                };
                menu.Items.Add(item);
            }
            label.ContextMenu = menu;
            label.MouseLeftButtonUp += (s, e) =>
            {
                menu.PlacementTarget = label;
                menu.IsOpen = true;
                e.Handled = true;
            };
            return label;
        }

        private static string SortLabel(SortMode mode)
        {
            switch (mode)
            {
                case SortMode.RecentlyPlayed: return "Recently played";
                case SortMode.Playtime: return "Playtime";
                case SortMode.RecentlyAdded: return "Recently added";
                case SortMode.InstallSize: return "Install size";
                default: return "Name";
            }
        }

        private Border Tile(Game game, bool dimmed)
        {
            var face = new Border { Width = TileWidth, Height = TileHeight, CornerRadius = new CornerRadius(8) };
            var content = new Grid();
            face.Child = content;

            var cover = LoadImage(game.CoverImage, 400);
            if (cover != null)
            {
                face.Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
            }
            else
            {
                face.SetResourceReference(Border.BackgroundProperty, "GridItemBackgroundBrush");
                var name = new TextBlock
                {
                    Text = game.Name,
                    FontSize = 16 * Math.Max(0.8, _state.TileScale),
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10)
                };
                name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                content.Children.Add(name);
            }

            if (game.Favorite)
            {
                var star = new TextBlock { Text = "", FontFamily = new FontFamily(IconFont), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                star.Foreground = Banner.Gold; // matches the banner's favorite star
                content.Children.Add(new Border
                {
                    Child = star,
                    Width = 26,
                    Height = 26,
                    CornerRadius = new CornerRadius(13),
                    Background = new SolidColorBrush(Color.FromArgb(0xCC, 0, 0, 0)),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(6)
                });
            }

            var problem = ProblemOf(game);
            if (problem != null)
            {
                var mark = new TextBlock { Text = "!", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                content.Children.Add(new Border
                {
                    Child = mark,
                    Width = 26,
                    Height = 26,
                    CornerRadius = new CornerRadius(13),
                    Background = new SolidColorBrush(Color.FromRgb(0xD9, 0x3B, 0x3B)),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(6)
                });
            }

            var runText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
            var runBadge = new Border
            {
                Child = runText,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 3),
                Background = new SolidColorBrush(Color.FromRgb(0x4C, 0xA8, 0x2C)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(6)
            };
            content.Children.Add(runBadge);

            var frame = new Border
            {
                Child = face,
                Tag = game,
                Uid = _currentSection ?? string.Empty,
                BorderThickness = new Thickness(3),
                BorderBrush = Brushes.Transparent,
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(1),
                Margin = new Thickness(0, 0, 8, 8),
                Cursor = Cursors.Hand,
                ToolTip = problem == null ? game.Name : game.Name + " — " + problem,
                Opacity = dimmed ? 0.55 : 1
            };
            _runBadges[frame] = runBadge;
            PaintRunBadge(frame);
            frame.MouseEnter += (s, e) => { if (frame != _selectedFrame) frame.SetResourceReference(Border.BorderBrushProperty, "HighlightGlyphBrush"); };
            frame.MouseLeave += (s, e) => { if (frame != _selectedFrame) frame.BorderBrush = Brushes.Transparent; };
            frame.MouseLeftButtonDown += (s, e) =>
            {
                Focus();
                if (e.ClickCount == 2)
                    Launch(game);
                else
                    Select(game, frame, false);
                e.Handled = true;
            };
            frame.ContextMenu = TileMenu(game);

            _tiles.Add(frame);
            if (!_framesByGame.TryGetValue(game.Id, out var frames))
                _framesByGame[game.Id] = frames = new List<Border>();
            frames.Add(frame);
            return frame;
        }

        private void ResizeTiles()
        {
            foreach (var frame in _tiles)
            {
                var face = (Border)frame.Child;
                face.Width = TileWidth;
                face.Height = TileHeight;
            }
        }

        private ContextMenu TileMenu(Game game)
        {
            var menu = new ContextMenu();
            var state = _plugin.RunStateOf(game.Id);
            var play = new MenuItem
            {
                Header = state == RunState.Running ? "Switch to it" : state == RunState.Launching ? "Launching…" : game.IsInstalled ? "Play" : "Install",
                IsEnabled = state != RunState.Launching
            };
            play.Click += (s, e) => Launch(game);
            var details = new MenuItem { Header = "Details" };
            details.Click += (s, e) => ShowDetails(game);
            var favorite = new MenuItem { Header = game.Favorite ? "Remove from favorites" : "Add to favorites" };
            favorite.Click += (s, e) => ToggleFavorite(game);
            var hidden = _state.Hidden.Contains(game.Id);
            var hide = new MenuItem { Header = hidden ? "Show on Home" : "Hide from Home" };
            hide.Click += (s, e) => ToggleHidden(game);
            menu.Items.Add(play);
            menu.Items.Add(details);
            menu.Items.Add(new Separator());
            menu.Items.Add(favorite);
            menu.Items.Add(hide);
            return menu;
        }

        // ---------- selection, keyboard and actions ----------

        private void Select(Game game, Border frame, bool scrollTo)
        {
            if (_selectedFrame != null)
                Highlight(_selectedFrame, false);
            _selected = game;
            _selectedFrame = frame;
            _selectedSection = frame?.Uid;
            if (game == null)
            {
                _page.Children.Remove(_banner.Top);
                UpdateSticky();
                return;
            }

            if (frame != null)
                Highlight(frame, true);
            _banner.Show(game);
            if (FilterQuery.Length == 0 && !_page.Children.Contains(_banner.Top))
                _page.Children.Insert(0, _banner.Top);
            UpdateSticky();
            if (scrollTo)
                frame?.BringIntoView();
        }

        private static void Highlight(Border frame, bool on)
        {
            if (on) frame.SetResourceReference(Border.BorderBrushProperty, "GlyphBrush");
            else frame.BorderBrush = Brushes.Transparent;
        }

        private void PaintRunBadge(Border frame)
        {
            var badge = _runBadges[frame];
            var state = _plugin.RunStateOf(((Game)frame.Tag).Id);
            ((TextBlock)badge.Child).Text = state == RunState.Running ? "Running" : "Launching…";
            badge.Visibility = state == RunState.None ? Visibility.Collapsed : Visibility.Visible;
        }

        // Called by the plugin when a game starts launching, starts or stops.
        internal void RunStateChanged(Guid gameId)
        {
            if (_framesByGame.TryGetValue(gameId, out var frames))
                foreach (var frame in frames)
                    PaintRunBadge(frame);
            if (_selected?.Id == gameId)
                _banner.Show(_selected);
            if (_panel.Expanded)
                _list.Refresh(true);
        }

        private string ProblemOf(Game game)
        {
            if (!_problems.TryGetValue(game.Id, out var problem))
                _problems[game.Id] = problem = LaunchCheck.Problem(_api, game);
            return problem;
        }

        // Shows the compact bar once the hero and its info bar have scrolled out of view, or while searching.
        private void UpdateSticky()
        {
            var bannerShown = _page.Children.Contains(_banner.Top);
            var scrolledPast = bannerShown && _root.VerticalOffset > _banner.Top.ActualHeight - 4;
            var show = _selected != null && (!bannerShown || scrolledPast);
            _banner.Sticky.Root.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        // The window's caption buttons sit over the top-right corner; find them and keep the header controls to their left.
        private void KeepClearOfCaptionButtons()
        {
            var window = Window.GetWindow(this);
            if (window == null || ActualWidth <= 0)
                return;

            var left = double.MaxValue;
            foreach (var button in Descendants<ButtonBase>(window))
            {
                if (button.ActualWidth <= 0 || !button.IsVisible || IsAncestorOf(button))
                    continue;
                var p = button.TranslatePoint(new Point(0, 0), this);
                if (p.Y < 60 && p.Y + button.ActualHeight > 0 && p.X > ActualWidth * 0.6)
                    left = Math.Min(left, p.X);
            }
            var right = left == double.MaxValue ? 200 : Math.Max(30, ActualWidth - left + 16);
            _header.Margin = new Thickness(PageLeft, 14, right, 6);
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
        {
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is T match)
                    yield return match;
                foreach (var nested in Descendants<T>(child))
                    yield return nested;
            }
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            var inSearch = _search.IsKeyboardFocusWithin;

            if (e.Key == Key.Escape && _settingsPanel.Visibility == Visibility.Visible) { CloseSettings(); Focus(); e.Handled = true; return; }

            if (ctrl && e.Key == Key.Tab) { StepTab(shift ? -1 : 1); e.Handled = true; return; }
            if (ctrl && e.Key >= Key.D1 && e.Key <= Key.D9)
            {
                var ids = TabIds();
                var index = e.Key - Key.D1;
                if (index < ids.Count) SetTab(ids[index]);
                e.Handled = true;
                return;
            }

            if (inSearch && _panel.Expanded)
            {
                if (e.Key == Key.Escape) { _search.Text = string.Empty; Focus(); e.Handled = true; }
                else if (_list.HandleKey(e.Key, ctrl, shift)) e.Handled = true;
                return;
            }

            if (inSearch)
            {
                if (e.Key == Key.Enter && _tiles.Count > 0) { Launch((Game)_tiles[0].Tag); e.Handled = true; }
                else if (e.Key == Key.Escape) { _search.Text = string.Empty; Focus(); e.Handled = true; }
                else if (e.Key == Key.Down && _tiles.Count > 0) { Focus(); Select((Game)_tiles[0].Tag, _tiles[0], true); e.Handled = true; }
                return;
            }

            switch (e.Key)
            {
                case Key.Left: Move(-1, 0); e.Handled = true; break;
                case Key.Right: Move(1, 0); e.Handled = true; break;
                case Key.Up: Move(0, -1); e.Handled = true; break;
                case Key.Down: Move(0, 1); e.Handled = true; break;
                case Key.Enter: Launch(_selected); e.Handled = true; break;
                case Key.Escape:
                    if (_search.Text.Length > 0) { _search.Text = string.Empty; e.Handled = true; }
                    break;
            }
        }

        // Text typed into the Start menu, handed over by the Win-key search.
        internal void TakePendingSearch()
        {
            var text = _plugin.TakePendingSearch();
            if (string.IsNullOrEmpty(text))
                return;
            _search.Text = text;
            FocusSearchEnd();
        }

        // A game picked elsewhere (the quick search) to show here.
        internal void TakePendingSelect()
        {
            var id = _plugin.TakePendingSelect();
            var game = id.HasValue ? _api.Database.Games.Get(id.Value) : null;
            if (game == null)
                return;
            if (_search.Text.Length > 0)
                _search.Text = string.Empty;
            if (!_framesByGame.ContainsKey(game.Id) && _state.TagId != null)
                SetTab(null);
            _framesByGame.TryGetValue(game.Id, out var frames);
            Select(game, frames?.FirstOrDefault(), false);
            _root.ScrollToTop();
            Focus();
        }

        internal void AppendSearch(string text)
        {
            _search.Text += text;
            FocusSearchEnd();
        }

        private void FocusSearchEnd()
        {
            _search.Focus();
            Keyboard.Focus(_search);
            _search.CaretIndex = _search.Text.Length;
        }

        // Typing anywhere on Home goes into the search box.
        private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (_search.IsKeyboardFocusWithin || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]))
                return;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
                return;
            if (_search.Text.Length == 0 && string.IsNullOrWhiteSpace(e.Text))
                return;

            _search.Text += e.Text;
            _search.Focus();
            _search.CaretIndex = _search.Text.Length;
            e.Handled = true;
        }

        // Mouse back/forward buttons switch tabs.
        private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            // A click on the page closes the result list: with only the list, the search ends too; with both,
            // the filtered shelves stay.
            if (_panel.Expanded && e.OriginalSource is DependencyObject clicked && IsInside(clicked, _layout))
            {
                if (_state.HomeSearchMode == HomeSearchMode.List)
                    _search.Text = string.Empty;
                else
                    _panel.Expanded = false;
            }

            // A click on the page (not the card, its drop-downs or the gear) closes the settings card.
            if (_settingsPanel.Visibility == Visibility.Visible && e.OriginalSource is DependencyObject source
                && IsInside(source, _layout) && !IsInside(source, _gear))
                CloseSettings();

            if (e.ChangedButton == MouseButton.XButton1) { StepTab(-1); e.Handled = true; }
            else if (e.ChangedButton == MouseButton.XButton2) { StepTab(1); e.Handled = true; }
        }

        // ---------- search ----------

        // The text the shelves are filtered by: none when typing only shows the result list.
        private string FilterQuery => _state.HomeSearchMode == HomeSearchMode.List ? string.Empty : _search.Text.Trim();

        private bool _listWasOpen;
        private string _builtFilter = string.Empty;

        private void OnSearchChanged()
        {
            var showList = _state.HomeSearchMode != HomeSearchMode.Shelves && _search.Text.Trim().Length > 0;
            if (showList)
            {
                if (!_listWasOpen && _state.SearchWindowsApps)
                    _plugin.WindowsApps.Refresh(); // picks up apps installed since; the list updates when it's done
                _list.Refresh();
                _panel.Expanded = true;
            }
            else
            {
                _panel.Expanded = false;
            }
            _listWasOpen = showList;
            // With only the result list, typing leaves the page as it is.
            if (FilterQuery != _builtFilter)
            {
                Rebuild();
                BuildTabs();
            }
        }

        private const double BarWidth = 440;

        // The bar floats over its placeholder in the header, so opening it grows it down over the page without
        // moving anything. It narrows when the window leaves less room than that beside the tabs.
        private void PlaceSearch()
        {
            if (!_searchPlaceholder.IsVisible)
                return;
            var origin = _searchPlaceholder.TransformToAncestor(this).Transform(new Point(0, 0));
            var slotRight = origin.X + _searchPlaceholder.ActualWidth;
            var lastTab = _tabs.Children.OfType<FrameworkElement>().LastOrDefault();
            var tabsRight = lastTab == null ? 0 : lastTab.TransformToAncestor(this).Transform(new Point(lastTab.ActualWidth, 0)).X;
            var width = Math.Max(200, Math.Min(BarWidth, slotRight - tabsRight - 24));
            if (Math.Abs(_searchPlaceholder.Width - width) > 0.5)
                _searchPlaceholder.Width = width; // lays out again, which calls this again
            if (Math.Abs(_panel.Width - width) > 0.5)
                _panel.Width = width;
            var margin = new Thickness(0, origin.Y, Math.Max(0, ActualWidth - slotRight), 0);
            if (_panel.Margin != margin)
                _panel.Margin = margin;
        }

        private static bool IsInside(DependencyObject node, DependencyObject ancestor)
        {
            for (; node != null; node = node is Visual || node is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
                if (node == ancestor)
                    return true;
            return false;
        }

        // Moves the selection to the nearest tile in the given direction, by on-screen position.
        private void Move(int dx, int dy)
        {
            if (_tiles.Count == 0)
                return;
            if (_selectedFrame == null || !_tiles.Contains(_selectedFrame))
            {
                Select((Game)_tiles[0].Tag, _tiles[0], true);
                return;
            }

            var half = TileHeight / 2;
            var from = Center(_selectedFrame);
            Border best = null;
            var bestRow = double.MaxValue;
            var bestCol = double.MaxValue;

            foreach (var tile in _tiles)
            {
                if (tile == _selectedFrame)
                    continue;
                var p = Center(tile);
                var ox = p.X - from.X;
                var oy = p.Y - from.Y;
                double row, col;

                if (dx != 0)
                {
                    if (Math.Abs(oy) > half || ox * dx <= 1)
                        continue;
                    row = 0;
                    col = Math.Abs(ox);
                }
                else
                {
                    if (oy * dy <= half)
                        continue;
                    row = Math.Abs(oy);
                    col = Math.Abs(ox);
                }

                if (row < bestRow - 1 || (Math.Abs(row - bestRow) <= 1 && col < bestCol))
                {
                    best = tile;
                    bestRow = row;
                    bestCol = col;
                }
            }

            if (best != null)
                Select((Game)best.Tag, best, true);
        }

        private Point Center(Border tile) => tile.TranslatePoint(new Point(tile.ActualWidth / 2, tile.ActualHeight / 2), _sections);

        private void Launch(Game game) => _plugin.Launch(game);

        private void ShowDetails(Game game) => _plugin.ShowDetails(game);

        private void ToggleFavorite(Game game)
        {
            if (game == null)
                return;
            game.Favorite = !game.Favorite;
            _api.Database.Games.Update(game);
            Rebuild();
            if (_selected?.Id == game.Id)
                _banner.Show(game);
        }

        private void ToggleHidden(Game game)
        {
            if (!_state.Hidden.Remove(game.Id))
                _state.Hidden.Add(game.Id);
            _state.Save();
            Rebuild();
        }

        // ---------- data ----------

        private bool IsRarelyUsed(Game game)
        {
            if (_state.RarelyUsedDays <= 0 || game.Favorite)
                return false;
            var last = game.LastActivity ?? game.Added;
            return last.HasValue && last.Value < DateTime.Now.AddDays(-_state.RarelyUsedDays);
        }

        private static bool HasTag(Game game, Guid tagId) => game.TagIds != null && game.TagIds.Contains(tagId);

        private static string SortName(Game game) => string.IsNullOrEmpty(game.SortingName) ? game.Name : game.SortingName;

        // Favorites first, then the section's chosen order.
        private static List<Game> Order(IEnumerable<Game> games, SortMode mode)
        {
            var byFavorite = games.OrderByDescending(g => g.Favorite);
            IOrderedEnumerable<Game> sorted;
            switch (mode)
            {
                case SortMode.RecentlyPlayed: sorted = byFavorite.ThenByDescending(g => g.LastActivity ?? DateTime.MinValue); break;
                case SortMode.Playtime: sorted = byFavorite.ThenByDescending(g => g.Playtime); break;
                case SortMode.RecentlyAdded: sorted = byFavorite.ThenByDescending(g => g.Added ?? DateTime.MinValue); break;
                case SortMode.InstallSize: sorted = byFavorite.ThenByDescending(g => g.InstallSize ?? 0); break;
                default: sorted = byFavorite; break;
            }
            return sorted.ThenBy(SortName, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // Tags with the most games first, so the main tag leads.
        private List<Tag> OrderedTags()
        {
            var counts = new Dictionary<Guid, int>();
            foreach (var game in _visible.Where(g => g.TagIds != null))
                foreach (var id in game.TagIds)
                    counts[id] = counts.TryGetValue(id, out var n) ? n + 1 : 1;

            return _api.Database.Tags
                .Where(t => counts.ContainsKey(t.Id))
                .OrderByDescending(t => counts[t.Id])
                .ThenBy(t => t.Name)
                .ToList();
        }

        private BitmapImage LoadImage(string databasePath, int decodeWidth) =>
            string.IsNullOrEmpty(databasePath) ? null : LoadFile(_api.Database.GetFullFilePath(databasePath), decodeWidth);

        private BitmapImage LoadFile(string path, int decodeWidth)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            var key = path + "|" + decodeWidth;
            if (_images.TryGetValue(key, out var cached))
                return cached;

            BitmapImage image = null;
            if (File.Exists(path))
            {
                try
                {
                    image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = decodeWidth;
                    image.UriSource = new Uri(path);
                    image.EndInit();
                    image.Freeze();
                }
                catch (Exception e)
                {
                    LogManager.GetLogger().Warn(e, $"Home Shelves: couldn't load image {path}");
                    image = null;
                }
            }
            _images[key] = image;
            return image;
        }

        // ---------- small builders ----------

        private static TextBlock Glyph(string glyph, double size)
        {
            var icon = new TextBlock { Text = glyph, FontFamily = new FontFamily(IconFont), FontSize = size, VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.ForegroundProperty, "TextBrushDarker");
            return icon;
        }
    }
}
