using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace HomeShelves
{
    // Checks that manually added entries can actually launch: the play action's file or folder exists,
    // or, for Store apps opened through explorer.exe shell:AppsFolder\..., that the app package is installed.
    // Entries managed by a library plugin (Steam etc.) are left to that plugin.
    internal static class LaunchCheck
    {
        private const string AppsFolder = "shell:AppsFolder\\";

        // Null when the entry looks launchable, otherwise a short reason.
        public static string Problem(IPlayniteAPI api, Game game)
        {
            if (game.PluginId != Guid.Empty)
                return null;

            var actions = game.GameActions?.Where(a => a.IsPlayAction).ToList();
            if (actions == null || actions.Count == 0)
                return "No play action is set";

            string firstProblem = null;
            foreach (var action in actions)
            {
                var problem = Check(api, game, action);
                if (problem == null)
                    return null;
                firstProblem = firstProblem ?? problem;
            }
            return firstProblem;
        }

        private static string Check(IPlayniteAPI api, Game game, GameAction action)
        {
            if (action.Type != GameActionType.File)
                return null;
            if (string.IsNullOrWhiteSpace(action.Path))
                return "The play action has no path";

            var path = Resolve(api, game, action.Path, action.WorkingDir);
            var arguments = string.IsNullOrEmpty(action.Arguments) ? string.Empty : api.ExpandGameVariables(game, action.Arguments).Trim();

            if (Path.GetFileName(path).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) && arguments.Length > 0)
            {
                var target = arguments.Trim('"');
                if (target.StartsWith(AppsFolder, StringComparison.OrdinalIgnoreCase))
                {
                    var appId = target.Substring(AppsFolder.Length);
                    var bang = appId.IndexOf('!');
                    var family = bang > 0 ? appId.Substring(0, bang) : appId;
                    return PackageInstalled(family) ? null : "Store app isn't installed: " + family;
                }
                if (target.Contains("\\") && !target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
                    && !File.Exists(target) && !Directory.Exists(target))
                    return "Missing: " + target;
                return null;
            }

            if (File.Exists(path) || Directory.Exists(path))
                return null;
            return "Missing: " + path;
        }

        private static string Resolve(IPlayniteAPI api, Game game, string path, string workingDir)
        {
            var expanded = Environment.ExpandEnvironmentVariables(api.ExpandGameVariables(game, path)).Trim().Trim('"');
            if (Path.IsPathRooted(expanded))
                return expanded;
            var baseDir = !string.IsNullOrEmpty(workingDir)
                ? Environment.ExpandEnvironmentVariables(api.ExpandGameVariables(game, workingDir))
                : game.InstallDirectory;
            return string.IsNullOrEmpty(baseDir) ? expanded : Path.Combine(baseDir, expanded);
        }

        // GetPackagesByPackageFamily reports how many packages of the family are installed for the current user.
        private static bool PackageInstalled(string familyName)
        {
            uint count = 0, bufferLength = 0;
            var result = GetPackagesByPackageFamily(familyName, ref count, IntPtr.Zero, ref bufferLength, IntPtr.Zero);
            const int ERROR_INSUFFICIENT_BUFFER = 122;
            return (result == 0 || result == ERROR_INSUFFICIENT_BUFFER) && count > 0;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetPackagesByPackageFamily(string packageFamilyName, ref uint count, IntPtr packageFullNames, ref uint bufferLength, IntPtr buffer);
    }
}
