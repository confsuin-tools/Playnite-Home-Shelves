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
                "winKeyTarget=" + WinKeyTarget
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
