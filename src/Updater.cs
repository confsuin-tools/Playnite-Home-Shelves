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
    // Checks the repository's latest GitHub release when Playnite starts. A newer one shows a notification; clicking it
    // downloads the .pext and hands it to Playnite with --installext (what double-clicking a .pext runs), which brings up
    // Playnite's own install prompt.
    internal static class Updater
    {
        private const string LatestRelease = "https://api.github.com/repos/confsuin-tools/playnite-home-shelves/releases/latest";
        private const string NotificationId = "HomeShelves_update";

        private class Release
        {
            public string tag_name { get; set; }
            public Asset[] assets { get; set; }
        }

        private class Asset
        {
            public string name { get; set; }
            public string browser_download_url { get; set; }
        }

        public static void CheckInBackground(IPlayniteAPI api)
        {
            Task.Run(() =>
            {
                try
                {
                    var release = Serialization.FromJson<Release>(Download(LatestRelease));
                    var asset = release?.assets?.FirstOrDefault(a => a.name.EndsWith(".pext", StringComparison.OrdinalIgnoreCase));
                    if (asset == null || !Version.TryParse(release.tag_name?.TrimStart('v', 'V'), out var latest))
                        return;
                    var current = typeof(Updater).Assembly.GetName().Version;
                    if (latest <= current)
                        return;
                    api.MainView.UIDispatcher.Invoke(() => api.Notifications.Add(new NotificationMessage(
                        NotificationId,
                        "Home Shelves " + latest.ToString(3) + " is available. Click to install it.",
                        NotificationType.Info,
                        () => Install(api, asset))));
                }
                catch (Exception e)
                {
                    LogManager.GetLogger().Warn(e, "Home Shelves: the update check failed.");
                }
            });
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
