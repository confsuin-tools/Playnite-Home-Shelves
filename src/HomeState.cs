using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace HomeShelves
{
    internal enum HomeLayout { Rows, Grid }
    internal enum SortMode { Name, RecentlyPlayed, Playtime, RecentlyAdded, InstallSize }
    internal enum RecentScope { Everything, MainTag }
    internal enum WinKeyTarget { QuickSearch, Home }
    internal enum HomeSearchMode { List, Shelves, Both }
    // Middle is the upper middle (the original position, so its saved name stays); Start is from before the picker and
    // works like Bottom.
    internal enum QuickSearchPosition { Start, Top, Middle, Bottom, LowerMiddle, Centre }

    // Home page settings and per-section choices, kept between visits and restarts.
    internal class HomeState
    {
        private readonly string _file;

        public HomeLayout Layout { get; set; } = HomeLayout.Rows;
        public Guid? TagId { get; set; }
        public double TileScale { get; set; } = 1.0;
        public RecentScope RecentScope { get; set; } = RecentScope.Everything;
        public int RarelyUsedDays { get; set; } = 60;
        public bool OpenOnStart { get; set; } = true;
        public bool WinKeySearch { get; set; } = true;
        public WinKeyTarget WinKeyTarget { get; set; } = WinKeyTarget.QuickSearch;
        public HomeSearchMode HomeSearchMode { get; set; } = HomeSearchMode.List;
        public QuickSearchPosition QuickSearchPosition { get; set; } = QuickSearchPosition.Middle;
        public bool HomeKey { get; set; }
        public bool SearchWindowsApps { get; set; } = true;
        public bool HomeKeyScreenOnly { get; set; }
        public bool StayBehind { get; set; }
        public bool HideTaskbarButton { get; set; }
        public bool CheckUpdates { get; set; } = true;
        public Dictionary<string, SortMode> Sorts { get; } = new Dictionary<string, SortMode>();
        public HashSet<Guid> Hidden { get; } = new HashSet<Guid>();

        private HomeState(string dataDir)
        {
            _file = Path.Combine(dataDir, "home.txt");
        }

        public static HomeState Load(string dataDir)
        {
            var state = new HomeState(dataDir);
            if (!File.Exists(state._file))
                return state;

            foreach (var line in File.ReadAllLines(state._file))
            {
                var parts = line.Split(new[] { '=' }, 2);
                if (parts.Length != 2)
                    continue;
                var key = parts[0];
                var value = parts[1];

                if (key == "layout" && Enum.TryParse(value, out HomeLayout layout))
                    state.Layout = layout;
                else if (key == "tag" && Guid.TryParse(value, out var tag))
                    state.TagId = tag;
                else if (key == "tileScale" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale))
                    state.TileScale = Math.Max(0.6, Math.Min(1.6, scale));
                else if (key == "recent" && Enum.TryParse(value, out RecentScope recent))
                    state.RecentScope = recent;
                else if (key == "rarelyUsedDays" && int.TryParse(value, out var days))
                    state.RarelyUsedDays = Math.Max(0, days);
                else if (key == "openOnStart" && bool.TryParse(value, out var open))
                    state.OpenOnStart = open;
                else if (key == "winKeySearch" && bool.TryParse(value, out var winKey))
                    state.WinKeySearch = winKey;
                else if (key == "winKeyTarget" && Enum.TryParse(value, out WinKeyTarget target))
                    state.WinKeyTarget = target;
                else if (key == "homeSearch" && Enum.TryParse(value, out HomeSearchMode homeSearch))
                    state.HomeSearchMode = homeSearch;
                else if (key == "quickSearchPosition" && Enum.TryParse(value, out QuickSearchPosition position))
                    state.QuickSearchPosition = position;
                else if (key == "searchWindowsApps" && bool.TryParse(value, out var searchApps))
                    state.SearchWindowsApps = searchApps;
                else if (key == "homeKey" && bool.TryParse(value, out var homeKey))
                    state.HomeKey = homeKey;
                else if (key == "homeKeyScreenOnly" && bool.TryParse(value, out var screenOnly))
                    state.HomeKeyScreenOnly = screenOnly;
                else if (key == "checkUpdates" && bool.TryParse(value, out var checkUpdates))
                    state.CheckUpdates = checkUpdates;
                else if (key == "stayBehind" && bool.TryParse(value, out var stayBehind))
                    state.StayBehind = stayBehind;
                else if (key == "hideTaskbarButton" && bool.TryParse(value, out var hideTab))
                    state.HideTaskbarButton = hideTab;
                else if (key.StartsWith("sort.") && Enum.TryParse(value, out SortMode sort))
                    state.Sorts[key.Substring(5)] = sort;
                else if (key == "hidden" && Guid.TryParse(value, out var hidden))
                    state.Hidden.Add(hidden);
            }
            return state;
        }

        public SortMode SortFor(string sectionKey) => Sorts.TryGetValue(sectionKey, out var mode) ? mode : SortMode.Name;

        public void Save()
        {
            var lines = new List<string>
            {
                "layout=" + Layout,
                "tileScale=" + TileScale.ToString("0.##", CultureInfo.InvariantCulture),
                "recent=" + RecentScope,
                "rarelyUsedDays=" + RarelyUsedDays,
                "openOnStart=" + OpenOnStart,
                "winKeySearch=" + WinKeySearch,
                "winKeyTarget=" + WinKeyTarget,
                "homeSearch=" + HomeSearchMode,
                "quickSearchPosition=" + QuickSearchPosition,
                "searchWindowsApps=" + SearchWindowsApps,
                "homeKey=" + HomeKey,
                "homeKeyScreenOnly=" + HomeKeyScreenOnly,
                "stayBehind=" + StayBehind,
                "hideTaskbarButton=" + HideTaskbarButton,
                "checkUpdates=" + CheckUpdates
            };
            if (TagId.HasValue)
                lines.Add("tag=" + TagId.Value);
            lines.AddRange(Sorts.Select(s => "sort." + s.Key + "=" + s.Value));
            lines.AddRange(Hidden.Select(h => "hidden=" + h));

            Directory.CreateDirectory(Path.GetDirectoryName(_file));
            File.WriteAllLines(_file, lines);
        }
    }
}
