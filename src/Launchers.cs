using Playnite.SDK.Models;
using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace HomeShelves
{
    // Links into the stores' own apps, from each app's documented protocol: Valve's Steam browser protocol and Epic's
    // protocol activation document. The itch app's documented game link opens the game's web page after an account
    // prompt, not its library entry, so itch games get no button.
    internal static class Launchers
    {
        private static readonly Guid SteamLibrary = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");

        internal class Page
        {
            public string Launcher;
            public string Uri;
        }

        // The game's library page in the launcher it came from, or null when that launcher has no documented link to
        // one or isn't installed.
        internal static Page LibraryPage(Game game)
        {
            if (string.IsNullOrEmpty(game.GameId))
                return null;
            if (game.PluginId == SteamLibrary && game.GameId.All(char.IsDigit) && Registered("steam"))
                return new Page { Launcher = "Steam", Uri = "steam://nav/games/details/" + game.GameId };
            return null;
        }

        // Store and community pages open in their app when it's installed, and in the web browser otherwise.
        internal static string LaunchUrl(string url)
        {
            var uri = new Uri(url);
            var host = uri.Host.ToLowerInvariant();
            string app = null, scheme = null;
            if (host == "store.steampowered.com" || host == "steamcommunity.com")
            {
                scheme = "steam";
                app = "steam://openurl/" + url;
            }
            else if (host == "www.epicgames.com" || host == "store.epicgames.com")
            {
                var slug = Regex.Match(uri.AbsolutePath, @"/(?:product|p)/([^/]+)");
                if (!slug.Success)
                    return url;
                scheme = "com.epicgames.launcher";
                app = "com.epicgames.launcher://store/product/" + slug.Groups[1].Value;
            }
            if (app == null)
                return url;
            if (Registered(scheme))
                return app;
            Playnite.SDK.LogManager.GetLogger().Warn("Home Shelves: the " + scheme + ":// protocol isn't registered, so " + url + " opens in the browser.");
            return url;
        }

        private static bool Registered(string scheme)
        {
            using (var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(scheme))
                return key != null;
        }
    }
}
