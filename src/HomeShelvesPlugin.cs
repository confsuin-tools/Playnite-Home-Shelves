using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace HomeShelves
{
    internal enum RunState { None, Launching, Running }

    public class HomeShelvesPlugin : GenericPlugin
    {
        private static readonly TimeSpan LaunchTimeout = TimeSpan.FromMinutes(2);

        private readonly SidebarItem _homeItem;
        private readonly WinKeySearch _winKeySearch;
        private readonly Dictionary<Guid, RunEntry> _running = new Dictionary<Guid, RunEntry>();

        private class RunEntry
        {
            public RunState State;
            public DateTime Since;
            public int ProcessId;
        }
        private QuickSearchWindow _quickSearch;
        private string _pendingSearch;

        internal HomeState State { get; }
        internal HomeView CurrentHome { get; set; }

        public override Guid Id { get; } = Guid.Parse("3a7735da-5789-41d1-9a6f-c594cb495bb7");

        public HomeShelvesPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
            State = HomeState.Load(GetPluginUserDataPath());
            _homeItem = new SidebarItem
            {
                Title = "Home",
                Type = SiderbarItemType.View,
                Icon = new TextBlock { Text = "", FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"), FontSize = 20 },
                Opened = () => new HomeView(this)
            };
            _winKeySearch = new WinKeySearch(this);
            _desktop = new DesktopHome(State);
        }

        private readonly DesktopHome _desktop;

        public override IEnumerable<SidebarItem> GetSidebarItems()
        {
            yield return _homeItem;
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            if (State.OpenOnStart)
                Application.Current.Dispatcher.BeginInvoke(new Action(() => OpenHome()), DispatcherPriority.ApplicationIdle);
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                _desktop.Start();
                UpdateKeyboardHook();
            }), DispatcherPriority.ApplicationIdle);
            Application.Current.Dispatcher.BeginInvoke(new Action(ReportBrokenEntries), DispatcherPriority.ApplicationIdle);
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            _winKeySearch.Dispose();
            _desktop.Stop();
        }

        // ---------- running state ----------

        public override void OnGameStarting(OnGameStartingEventArgs args) => SetRunState(args.Game, RunState.Launching, 0);
        public override void OnGameStarted(OnGameStartedEventArgs args) => SetRunState(args.Game, RunState.Running, args.StartedProcessId);
        public override void OnGameStopped(OnGameStoppedEventArgs args) => SetRunState(args.Game, RunState.None, 0);

        private void SetRunState(Game game, RunState state, int processId)
        {
            if (state == RunState.None)
                _running.Remove(game.Id);
            else
                _running[game.Id] = new RunEntry { State = state, Since = DateTime.Now, ProcessId = processId };
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                CurrentHome?.RunStateChanged(game.Id);
                _quickSearch?.RunStateChanged();
            }));
        }

        // A launch that never reports back as started is treated as over after a while.
        internal RunState RunStateOf(Guid gameId)
        {
            if (!_running.TryGetValue(gameId, out var entry))
                return RunState.None;
            if (entry.State == RunState.Launching && DateTime.Now - entry.Since > LaunchTimeout)
                return RunState.None;
            return entry.State;
        }

        internal void Launch(Game game)
        {
            if (game == null)
                return;
            switch (RunStateOf(game.Id))
            {
                case RunState.Launching:
                    return;
                case RunState.Running:
                    SwitchToRunning(game.Id);
                    return;
            }
            if (game.IsInstalled)
                PlayniteApi.StartGame(game.Id);
            else
                PlayniteApi.InstallGame(game.Id);
        }

        // Best effort: brings the started process's window forward. Launcher-started games may have no window of their own.
        private void SwitchToRunning(Guid gameId)
        {
            if (!_running.TryGetValue(gameId, out var entry) || entry.ProcessId <= 0)
                return;
            try
            {
                using (var process = Process.GetProcessById(entry.ProcessId))
                {
                    if (process.MainWindowHandle != IntPtr.Zero)
                        Foreground.Bring(process.MainWindowHandle);
                }
            }
            catch (ArgumentException)
            {
                // The process has already exited.
            }
        }

        internal void ShowDetails(Game game)
        {
            if (game == null)
                return;
            Foreground.Bring(Application.Current.MainWindow);
            PlayniteApi.MainView.SwitchToLibraryView();
            PlayniteApi.MainView.SelectGame(game.Id);
        }

        // ---------- launch check ----------

        private void ReportBrokenEntries()
        {
            var broken = PlayniteApi.Database.Games
                .Where(g => !g.Hidden)
                .Select(g => new { g.Name, Problem = LaunchCheck.Problem(PlayniteApi, g) })
                .Where(x => x.Problem != null)
                .ToList();
            if (broken.Count == 0)
                return;
            PlayniteApi.Notifications.Add(
                "HomeShelves_broken",
                (broken.Count == 1 ? "1 item won't launch: " : broken.Count + " items won't launch: ")
                    + string.Join(", ", broken.Select(b => b.Name)) + ". They're marked with a red ! on Home.",
                NotificationType.Error);
        }

        // ---------- Win-key search ----------

        internal void SetWinKeySearch(bool on)
        {
            State.WinKeySearch = on;
            State.Save();
            UpdateKeyboardHook();
        }

        internal void SetHomeKey(bool on)
        {
            State.HomeKey = on;
            State.Save();
            UpdateKeyboardHook();
        }

        internal void SetHideTaskbarButton(bool on)
        {
            State.HideTaskbarButton = on;
            State.Save();
            _desktop.ApplyTaskbarButton();
        }

        internal void ToggleHome() => _desktop.ToggleHome();

        // One keyboard hook serves both Start menu typing and Win+D; it runs while either is on.
        private void UpdateKeyboardHook()
        {
            var searchProblem = State.WinKeySearch ? WinKeySearch.StartMenuProblem() : null;
            _winKeySearch.SearchEnabled = State.WinKeySearch && searchProblem == null;
            _winKeySearch.HomeKeyEnabled = State.HomeKey;
            PlayniteApi.Notifications.Remove("HomeShelves_winkey");

            string problem = null;
            if (!_winKeySearch.SearchEnabled && !_winKeySearch.HomeKeyEnabled)
                _winKeySearch.Stop();
            else
                _winKeySearch.Start(out problem);

            problem = problem ?? searchProblem;
            if (problem != null)
                PlayniteApi.Notifications.Add("HomeShelves_winkey", "Home Shelves can't use the keyboard shortcuts: " + problem + ".", NotificationType.Error);
        }

        internal void SetQuickSearchHandle(IntPtr handle) => _winKeySearch.QuickSearchHandle = handle;
        internal void QuickSearchType(string text) => _quickSearch?.Append(text);
        internal void QuickSearchKey(System.Windows.Input.Key key, bool ctrl) => _quickSearch?.TypeKey(key, ctrl);
        internal void CloseQuickSearch() => _quickSearch?.Hide();

        // Called with the first key typed into the Start menu, then with each key typed while focus moves over.
        internal void StartMenuTyping(string text, bool first, IntPtr startWindow)
        {
            if (State.WinKeyTarget == WinKeyTarget.QuickSearch)
            {
                if (_quickSearch == null)
                    _quickSearch = new QuickSearchWindow(this);
                if (first)
                {
                    if (!_quickSearch.Open(text, startWindow))
                        WarnFocus();
                }
                else
                {
                    _quickSearch.Append(text);
                }
                return;
            }

            if (first)
            {
                if (!Foreground.Bring(Application.Current.MainWindow))
                    WarnFocus();
                OpenHomeSearch(text);
            }
            else
            {
                AppendHomeSearch(text);
            }
        }

        private bool _warnedFocus;

        private void WarnFocus()
        {
            if (_warnedFocus)
                return;
            _warnedFocus = true;
            PlayniteApi.Notifications.Add("HomeShelves_focus",
                "Start menu typing couldn't bring Playnite's search to the front: Windows kept focus on another app.",
                NotificationType.Error);
        }

        // Opens Home (unless it's already showing) and starts a search there.
        // Brings Playnite forward on Home with this game selected.
        internal void ShowInHome(Game game)
        {
            if (game == null)
                return;
            _pendingSelect = game.Id;
            Foreground.Bring(Application.Current.MainWindow);
            if (CurrentHome == null || !CurrentHome.IsVisible)
                OpenHome();
            if (CurrentHome != null && CurrentHome.IsLoaded)
                CurrentHome.TakePendingSelect();
        }

        private Guid? _pendingSelect;

        internal Guid? TakePendingSelect()
        {
            var id = _pendingSelect;
            _pendingSelect = null;
            return id;
        }

        internal void OpenHomeSearch(string text)
        {
            _pendingSearch = text;
            if (CurrentHome == null || !CurrentHome.IsVisible)
                OpenHome();
            if (CurrentHome != null && CurrentHome.IsLoaded)
                CurrentHome.TakePendingSearch();
        }

        private void AppendHomeSearch(string text)
        {
            if (CurrentHome != null && CurrentHome.IsLoaded && _pendingSearch == null)
                CurrentHome.AppendSearch(text);
            else
                _pendingSearch = (_pendingSearch ?? string.Empty) + text;
        }

        internal string TakePendingSearch()
        {
            var text = _pendingSearch;
            _pendingSearch = null;
            return text;
        }

        // Playnite's API has no call for opening a sidebar page, so this presses the Home entry in the sidebar.
        internal void OpenHome()
        {
            if (!SidebarOpener.Open(Application.Current.MainWindow, _homeItem))
            {
                PlayniteApi.Notifications.Add(
                    "HomeShelves_open",
                    "Home Shelves couldn't open the Home page: its sidebar entry wasn't found. The theme may have changed how the sidebar is built.",
                    NotificationType.Error);
            }
        }
    }
}
