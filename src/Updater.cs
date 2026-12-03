using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Playnite.SDK;
using Playnite.SDK.Data;

namespace HomeShelves
{
    // Checks the repository's GitHub releases when Playnite starts. A newer one shows a notification; clicking it shows
    // what changed in every release since the installed version, and installing downloads the .pext and hands it to
    // Playnite with --installext (what double-clicking a .pext runs), which brings up Playnite's own install prompt.
    internal static class Updater
    {
        private const string Releases = "https://api.github.com/repos/confsuin-tools/Playnite-Home-Shelves/releases?per_page=30";
        private const string NotificationId = "HomeShelves_update";

        private class Release
        {
            public string tag_name { get; set; }
            public string body { get; set; }
            public bool draft { get; set; }
            public bool prerelease { get; set; }
            public Asset[] assets { get; set; }
            public Version Version => Version.TryParse(tag_name?.TrimStart('v', 'V'), out var v) ? v : null;
        }

        internal class Asset
        {
            public string name { get; set; }
            public string browser_download_url { get; set; }
        }

        // The newer release found at startup, if any, for anything that wants to offer it (Home shows a button).
        internal class Update
        {
            public Version Version;
            public string Notes;
            public Asset Asset;
        }

        internal static Update Pending { get; private set; }
        internal static event Action PendingChanged;

        internal static void OfferPending(IPlayniteAPI api)
        {
            var update = Pending;
            if (update != null)
                Offer(api, update.Version, update.Notes, update.Asset);
        }

        public static void CheckInBackground(IPlayniteAPI api)
        {
            Task.Run(() =>
            {
                try
                {
                    var current = typeof(Updater).Assembly.GetName().Version;
                    var newer = (Serialization.FromJson<Release[]>(Download(Releases)) ?? new Release[0])
                        .Where(r => !r.draft && !r.prerelease && r.Version != null && r.Version > current)
                        .OrderByDescending(r => r.Version)
                        .ToList();
                    var latest = newer.FirstOrDefault();
                    var asset = latest?.assets?.FirstOrDefault(a => a.name.EndsWith(".pext", StringComparison.OrdinalIgnoreCase));
                    if (asset == null)
                        return;
                    var notes = string.Join("\n\n", newer.Select(r => r.Version.ToString(3) + "\n" + Notes(r.body)));
                    api.MainView.UIDispatcher.Invoke(() =>
                    {
                        Pending = new Update { Version = latest.Version, Notes = notes, Asset = asset };
                        PendingChanged?.Invoke();
                        api.Notifications.Add(new NotificationMessage(
                            NotificationId,
                            "Home Shelves " + latest.Version.ToString(3) + " is available. Click to see what's new.",
                            NotificationType.Info,
                            () => Offer(api, latest.Version, notes, asset)));
                    });
                }
                catch (Exception e)
                {
                    LogManager.GetLogger().Warn(e, "Home Shelves: the update check failed.");
                }
            });
        }

        private static void Offer(IPlayniteAPI api, Version version, string notes, Asset asset)
        {
            var answer = api.Dialogs.ShowMessage(
                notes + "\n\nInstall it now?",
                "Home Shelves " + version.ToString(3),
                System.Windows.MessageBoxButton.YesNo);
            if (answer == System.Windows.MessageBoxResult.Yes)
                Install(api, asset);
        }

        // A release's notes as plain text: headings and bullets kept readable, the install line at the end left out.
        private static string Notes(string body)
        {
            var lines = (body ?? string.Empty).Replace("\r", string.Empty).Split('\n')
                .TakeWhile(l => !l.StartsWith("Home Shelves 2.13.0 and later") && !l.StartsWith("To install"))
                .Select(l => l.StartsWith("### ") ? l.Substring(4) + ":" : l.StartsWith("- ") ? "  \u2022 " + l.Substring(2) : l)
                .Where(l => l.Trim().Length > 0);
            return string.Join("\n", lines);
        }

        private static void Install(IPlayniteAPI api, Asset asset)
        {
            api.Notifications.Remove(NotificationId);
            Task.Run(() =>
            {
                try
                {
                    var path = Path.Combine(Path.GetTempPath(), asset.name);
                    using (var client = NewClient())
                        client.DownloadFile(asset.browser_download_url, path);
                    var playnite = Path.Combine(api.Paths.ApplicationPath, "Playnite.DesktopApp.exe");
                    Process.Start(playnite, "--installext \"" + path + "\"");
                }
                catch (Exception e)
                {
                    LogManager.GetLogger().Error(e, "Home Shelves: the update download failed.");
                    api.MainView.UIDispatcher.Invoke(() => api.Notifications.Add(NotificationId, "Home Shelves couldn't install the update: " + e.Message, NotificationType.Error));
                }
            });
        }

        private static string Download(string url)
        {
            using (var client = NewClient())
                return client.DownloadString(url);
        }

        private static WebClient NewClient()
        {
            // .NET Framework 4.6.2 doesn't offer TLS 1.2 by default, and GitHub requires it.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new WebClient();
            client.Headers[HttpRequestHeader.UserAgent] = "HomeShelves";
            return client;
        }
    }
}
