using Microsoft.Win32;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HomeShelves
{
    // Reads the hero banner and logo the Steam client keeps in its local library cache,
    // at <Steam>\appcache\librarycache\<appid>\[<hash>\]library_hero.jpg and logo.png.
    internal static class SteamArt
    {
        private static readonly Guid SteamLibraryId = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private static readonly ILogger _logger = LogManager.GetLogger();
        private static readonly Dictionary<string, string> _found = new Dictionary<string, string>();
        private static string _cacheDir;
        private static bool _looked;

        public static string Hero(Game game) => Find(game, "library_hero.jpg");
        public static string Logo(Game game) => Find(game, "logo.png");

        private static string Find(Game game, string fileName)
        {
            if (game.PluginId != SteamLibraryId || string.IsNullOrEmpty(game.GameId) || CacheDir() == null)
                return null;

            var key = game.GameId + "/" + fileName;
            if (_found.TryGetValue(key, out var path))
                return path;

            path = null;
            var appDir = Path.Combine(_cacheDir, game.GameId);
            if (Directory.Exists(appDir))
            {
                var direct = Path.Combine(appDir, fileName);
                path = File.Exists(direct)
                    ? direct
                    : Directory.EnumerateDirectories(appDir)
                        .Select(d => Path.Combine(d, fileName))
                        .Where(File.Exists)
                        .OrderByDescending(File.GetLastWriteTimeUtc)
                        .FirstOrDefault();
            }
            _found[key] = path;
            return path;
        }

        private static string CacheDir()
        {
            if (_looked)
                return _cacheDir;
            _looked = true;

            var candidates = new List<string>();
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    if (key?.GetValue("SteamPath") is string steamPath)
                        candidates.Add(steamPath.Replace('/', '\\'));
                }
            }
            catch (Exception e)
            {
                _logger.Warn(e, "Home Shelves: couldn't read Steam's install path from the registry");
            }
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));

            _cacheDir = candidates
                .Select(c => Path.Combine(c, "appcache", "librarycache"))
                .FirstOrDefault(Directory.Exists);
            if (_cacheDir == null)
                _logger.Warn("Home Shelves: Steam's library cache wasn't found; banners use Playnite's own images.");
            return _cacheDir;
        }
    }
}
