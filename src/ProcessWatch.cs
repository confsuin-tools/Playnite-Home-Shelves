using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace HomeShelves
{
    // Finds games and apps that are running without Playnite knowing: started before Playnite was (re)started, or
    // started outside it. A process counts when it's the entry's program file, or, for games a library imported,
    // when it runs from the game's install folder. A program file only counts when it identifies the entry: not one
    // of Windows' own programs (explorer.exe opening a folder or a document runs anyway) and not one several
    // entries share.
    internal class ProcessWatch
    {
        private static readonly ILogger _logger = LogManager.GetLogger();
        private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

        private readonly IPlayniteAPI _api;
        private readonly Action<Dictionary<Guid, int>> _found;
        private readonly DispatcherTimer _timer;
        private bool _scanning;

        // found receives, on the UI thread, every entry seen running with one of its process IDs.
        public ProcessWatch(IPlayniteAPI api, Action<Dictionary<Guid, int>> found)
        {
            _api = api;
            _found = found;
            _timer = new DispatcherTimer { Interval = Interval };
            _timer.Tick += (s, e) => Scan();
        }

        public void Start()
        {
            Scan();
            _timer.Start();
        }

        public void Stop() => _timer.Stop();

        private void Scan()
        {
            if (_scanning)
                return;
            _scanning = true;
            var targets = Targets(); // read Playnite's database on the UI thread
            Task.Run(() =>
            {
                try
                {
                    var running = Match(targets);
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => _found(running)));
                }
                catch (Exception e)
                {
                    _logger.Error(e, "Home Shelves: checking running programs failed.");
                }
                finally
                {
                    _scanning = false;
                }
            });
        }

        private class Target
        {
            public Guid GameId;
            public HashSet<string> Files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public string Folder; // with a trailing separator
        }

        private List<Target> Targets()
        {
            var broad = new HashSet<string>(new[]
            {
                Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.Windows,
                Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData,
                Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.Desktop
            }.Select(f => Normalize(Environment.GetFolderPath(f))).Where(f => f != null), StringComparer.OrdinalIgnoreCase);

            var windows = Normalize(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            var targets = new List<Target>();
            foreach (var game in _api.Database.Games.Where(g => g.IsInstalled))
            {
                var target = new Target { GameId = game.Id };
                foreach (var action in game.GameActions ?? Enumerable.Empty<GameAction>())
                {
                    if (!action.IsPlayAction || action.Type != GameActionType.File || string.IsNullOrWhiteSpace(action.Path))
                        continue;
                    var file = Expand(game, action.Path);
                    if (file != null && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        && !(windows != null && file.StartsWith(windows + "\\", StringComparison.OrdinalIgnoreCase)))
                        target.Files.Add(file);
                }
                if (game.PluginId != Guid.Empty && !string.IsNullOrWhiteSpace(game.InstallDirectory))
                {
                    var folder = Expand(game, game.InstallDirectory);
                    // A drive or a shared folder like Program Files would match unrelated programs.
                    if (folder != null && Path.GetPathRoot(folder) != folder && !broad.Contains(folder))
                        target.Folder = folder.TrimEnd('\\') + "\\";
                }
                targets.Add(target);
            }

            var shared = targets.SelectMany(t => t.Files).GroupBy(f => f, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            foreach (var target in targets)
                target.Files.ExceptWith(shared);
            return targets.Where(t => t.Files.Count > 0 || t.Folder != null).ToList();
        }

        private string Expand(Game game, string path)
        {
            try
            {
                var expanded = Environment.ExpandEnvironmentVariables(_api.ExpandGameVariables(game, path)).Trim().Trim('"');
                return Normalize(expanded);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
                return null;
            try { return Path.GetFullPath(path).TrimEnd('\\'); }
            catch (Exception) { return null; }
        }

        private static Dictionary<Guid, int> Match(List<Target> targets)
        {
            var own = Process.GetCurrentProcess().Id;
            var running = new Dictionary<Guid, int>();
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    if (process.Id == own || process.Id == 0)
                        continue;
                    var file = ImagePath(process.Id);
                    if (file == null)
                        continue;
                    foreach (var target in targets)
                    {
                        if (running.ContainsKey(target.GameId))
                            continue;
                        if (target.Files.Contains(file) || (target.Folder != null && file.StartsWith(target.Folder, StringComparison.OrdinalIgnoreCase)))
                            running[target.GameId] = process.Id;
                    }
                }
            }
            return running;
        }

        // Works for 64-bit processes from 32-bit Playnite, where Process.MainModule doesn't.
        private static string ImagePath(int processId)
        {
            var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (handle == IntPtr.Zero)
                return null;
            try
            {
                var buffer = new StringBuilder(1024);
                var size = buffer.Capacity;
                return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString() : null;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    }
}
