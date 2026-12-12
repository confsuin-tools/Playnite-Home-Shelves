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
            public bool External;     // found running by the process check, not started through Playnite
            public int FoundProcessId; // the entry's own process, as last seen by the process check
        }

        private ProcessWatch _processWatch;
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
            WindowsApps = new WindowsApps(GetPluginUserDataPath());
        }

        private readonly DesktopHome _desktop;
        internal readonly WindowsApps WindowsApps;

        public override IEnumerable<SidebarItem> GetSidebarItems()
        {
            yield return _homeItem;
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            UiWatchdog.Start(Application.Current.Dispatcher);
            if (State.OpenOnStart)
                Application.Current.Dispatcher.BeginInvoke(new Action(() => OpenHome()), DispatcherPriority.ApplicationIdle);
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                _desktop.Start();
                _desktop.ForegroundChanged += hwnd =>
                {
                    // Windows search was handed some text: Start menu typing goes to Windows again once Start closes.
                    if (_winKeySearch.WindowsSearchActive && !WinKeySearch.IsStartWindow(hwnd))
                        _winKeySearch.WindowsSearchActive = false;
                };
                _processWatch = new ProcessWatch(PlayniteApi, OnProcessesFound);
                _processWatch.Start();
                if (State.SearchWindowsApps)
                    WindowsApps.Refresh();
                UpdateKeyboardHook();
            }), DispatcherPriority.ApplicationIdle);
            Application.Current.Dispatcher.BeginInvoke(new Action(ReportBrokenEntries), DispatcherPriority.ApplicationIdle);
            if (State.CheckUpdates)
                Updater.CheckInBackground(PlayniteApi);
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            UiWatchdog.Stop();
            _winKeySearch.Dispose();
            _desktop.Stop();
            _processWatch?.Stop();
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

        // Entries running without Playnite knowing show as running too, and stop showing once their process is gone.
        private void OnProcessesFound(Dictionary<Guid, int> found)
        {
            var changed = new List<Guid>();
            foreach (var hit in found)
            {
                if (_running.TryGetValue(hit.Key, out var entry))
                {
                    entry.FoundProcessId = hit.Value;
                    if (entry.External)
                        entry.ProcessId = hit.Value;
                    continue;
                }
                _running[hit.Key] = new RunEntry { State = RunState.Running, Since = DateTime.Now, ProcessId = hit.Value, FoundProcessId = hit.Value, External = true };
                changed.Add(hit.Key);
            }
            foreach (var gone in _running.Where(r => r.Value.External && !found.ContainsKey(r.Key)).Select(r => r.Key).ToList())
            {
                _running.Remove(gone);
                changed.Add(gone);
            }
            foreach (var id in changed)
                CurrentHome?.RunStateChanged(id);
            if (changed.Count > 0)
                _quickSearch?.RunStateChanged();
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
                    if (SwitchToRunning(game.Id))
                        return;
                    // Running with every window hidden, like Steam in the tray. Launching it again makes most such
                    // programs show their window; Playnite itself ignores the start of a game it's already tracking.
                    LogManager.GetLogger().Info("Home Shelves: " + game.Name + " is running without a window, so it's launched again.");
                    break;
            }
            if (game.IsInstalled)
                PlayniteApi.StartGame(game.Id);
            else
                PlayniteApi.InstallGame(game.Id);
        }

        // Best effort: brings the started process's window forward. Launcher-started games may have no window of their own.
        // Returns false when none of the entry's processes has a window to bring forward.
        private bool SwitchToRunning(Guid gameId)
        {
            if (!_running.TryGetValue(gameId, out var entry))
                return false;
            // The process Playnite started may be a launcher without a window; the one found running is the program itself.
            foreach (var id in new[] { entry.ProcessId, entry.FoundProcessId }.Where(i => i > 0).Distinct())
            {
                try
                {
                    using (var process = Process.GetProcessById(id))
                    {
                        if (process.MainWindowHandle != IntPtr.Zero)
                        {
                            Foreground.Restore(process.MainWindowHandle);
                            Foreground.Bring(process.MainWindowHandle);
                            return true;
                        }
                    }
                }
                catch (ArgumentException)
                {
                    // The process has already exited.
                }
            }
            return false;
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

        // Hands the text to Windows' own search: opens Start and types it there once Start is in front.
        internal void SearchWindows(string text)
        {
            // Opens Start by asking the taskbar for it (WM_SYSCOMMAND SC_TASKLIST), which no held key can interfere with.
            // If Start isn't in front shortly after, it falls back to pressing Win, once Shift, Ctrl and Alt are released
            // (Win pressed together with Shift doesn't bring Start up).
            Foreground.StartMenuMessage();
            var waited = 0;
            var winSent = false;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            timer.Tick += (s, e) =>
            {
                waited += 30;
                if (WinKeySearch.StartMenuInFront())
                {
                    timer.Stop();
                    if (winSent)
                        LogManager.GetLogger().Warn("Home Shelves: Start didn't open through the taskbar, so the Win key fallback opened it.");
                    _winKeySearch.WindowsSearchActive = true; // further typing stays in Windows search
                    Foreground.SendText(text);
                }
                else if (!winSent && waited >= 600 && (!Foreground.ModifierHeld() || waited >= 1500))
                {
                    Foreground.SendKeys(new KeyStroke(0x5B, false), new KeyStroke(0x5B, true)); // Win, injected, so the hook leaves it alone
                    winSent = true;
                    waited = 0;
                }
                else if (winSent && waited >= 2000)
                {
                    timer.Stop();
                    LogManager.GetLogger().Warn("Home Shelves: the Start menu didn't open, so the search text wasn't passed on.");
                }
            };
            timer.Start();
        }

        internal void SetQuickSearchHandle(IntPtr handle) => _winKeySearch.QuickSearchHandle = handle;
        internal void QuickSearchType(string text) => _quickSearch?.Append(text);
        internal void QuickSearchKey(System.Windows.Input.Key key, bool ctrl, bool shift) => _quickSearch?.TypeKey(key, ctrl, shift);
        internal void CloseQuickSearch() => _quickSearch?.Dismiss();

        // Called with the first key typed into the Start menu, then with each key typed while focus moves over.
        internal void StartMenuTyping(string text, bool first, ScreenRect start)
        {
            if (State.WinKeyTarget == WinKeyTarget.QuickSearch)
            {
                if (_quickSearch == null)
                    _quickSearch = new QuickSearchWindow(this);
                if (first)
                {
                    if (State.SearchWindowsApps)
                        WindowsApps.Refresh(); // picks up apps installed since; the results update when it's done
                    if (!UiWatchdog.Timed("opening the quick search", () => _quickSearch.Open(text, start)))
                        WarnFocus();
                    LogManager.GetLogger().Debug($"Home Shelves: quick search opened for '{text}', in front: {HomeShelves.Foreground.ForegroundDescription()}.");
                }
                else
                {
                    if (!_quickSearch.IsVisible)
                        LogManager.GetLogger().Warn($"Home Shelves: '{text}' typed in Start went to the quick search while it was hidden.");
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
