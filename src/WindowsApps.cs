using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HomeShelves
{
    // An app from Windows' own app list (the Start menu's "All apps"), so the quick search finds what Windows search finds.
    internal class WindowsApp
    {
        public string Name;
        public string Id;          // its parsing name inside shell:AppsFolder
        public string ExePath;     // the program file, when there is one
        public string Keyword;     // the program's file name, so "cmd" finds Command Prompt
    }

    internal class WindowsApps
    {
        private static readonly ILogger _logger = LogManager.GetLogger();
        private readonly string _usageFile;
        private readonly Dictionary<string, KeyValuePair<int, DateTime>> _usage = new Dictionary<string, KeyValuePair<int, DateTime>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, BitmapSource> _icons = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private List<WindowsApp> _apps = new List<WindowsApp>();
        private int _refreshing;

        // Raised on the UI thread when a refresh found a different list.
        public event Action Changed;

        public WindowsApps(string dataFolder)
        {
            _usageFile = Path.Combine(dataFolder, "apps.txt");
            LoadUsage();
        }

        public IReadOnlyList<WindowsApp> Apps => _apps;

        // Reads the list again in the background. The Shell's app list has to be read on an STA thread.
        public void Refresh()
        {
            if (Interlocked.Exchange(ref _refreshing, 1) == 1)
                return;
            var thread = new Thread(() =>
            {
                try
                {
                    var apps = Enumerate();
                    var changed = apps.Count != _apps.Count || !apps.Select(a => a.Id).SequenceEqual(_apps.Select(a => a.Id));
                    if (changed)
                    {
                        _apps = apps;
                        Application.Current?.Dispatcher.BeginInvoke(new Action(() => Changed?.Invoke()));
                    }
                }
                catch (Exception e)
                {
                    _logger.Error(e, "Home Shelves: couldn't read Windows' app list.");
                }
                finally
                {
                    Interlocked.Exchange(ref _refreshing, 0);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
        }

        private static List<WindowsApp> Enumerate()
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            var shell = Activator.CreateInstance(shellType);
            try
            {
                var folder = Call(shell, "NameSpace", "shell:AppsFolder");
                var items = Call(folder, "Items");
                var count = (int)Get(items, "Count");
                var apps = new List<WindowsApp>(count);
                for (var i = 0; i < count; i++)
                {
                    var item = Call(items, "Item", i);
                    var name = Get(item, "Name") as string;
                    var id = Get(item, "Path") as string;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id) || id.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var exe = ExeFor(id, item);
                    var keyword = exe != null ? Path.GetFileNameWithoutExtension(exe) : null;
                    apps.Add(new WindowsApp { Name = name, Id = id, ExePath = exe, Keyword = keyword });
                    Marshal.ReleaseComObject(item);
                }
                return apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            finally
            {
                Marshal.ReleaseComObject(shell);
            }
        }

        // Classic programs show up as "{known folder}\path\program.exe" or as a shortcut; Store apps have neither.
        private static string ExeFor(string id, object item)
        {
            string path = null;
            if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                path = ResolveKnownFolder(id);
            if (path == null)
            {
                try { path = Call(item, "ExtendedProperty", "System.Link.TargetParsingPath") as string; }
                catch (Exception) { }
            }
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return null;
            return path;
        }

        private static string ResolveKnownFolder(string id)
        {
            if (!id.StartsWith("{"))
                return File.Exists(id) ? id : null;
            var end = id.IndexOf('}');
            if (end < 0 || !Guid.TryParse(id.Substring(0, end + 1), out var folderId))
                return null;
            if (SHGetKnownFolderPath(ref folderId, 0, IntPtr.Zero, out var folderPtr) != 0)
                return null;
            try
            {
                var folder = Marshal.PtrToStringUni(folderPtr);
                return Path.Combine(folder, id.Substring(end + 1).TrimStart('\\'));
            }
            finally
            {
                Marshal.FreeCoTaskMem(folderPtr);
            }
        }

        private static object Call(object target, string method, params object[] args) =>
            target.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, target, args);

        private static object Get(object target, string property) =>
            target.GetType().InvokeMember(property, BindingFlags.GetProperty, null, target, null);

        // ---------- launching ----------

        public void Open(WindowsApp app, bool asAdmin)
        {
            RecordUse(app);
            var target = "shell:AppsFolder\\" + app.Id;
            try
            {
                var native = InSystem32(app);
                _logger.Debug("Home Shelves: opening " + app.Name + " (" + (app.ExePath ?? app.Id) + ")" + (asAdmin ? " as admin" : "") + (native ? " through the native System32" : ""));
                if (asAdmin && app.ExePath != null)
                {
                    var admin = new ProcessStartInfo(app.ExePath) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(app.ExePath) };
                    if (!native)
                        Process.Start(admin);
                    else
                    {
                        // An admin launch through Sysnative shows no UAC prompt and starts nothing, so redirection is turned
                        // off for this one call instead, as Microsoft's file system redirector documentation describes.
                        if (!Wow64DisableWow64FsRedirection(out var previous))
                            throw new Win32Exception(Marshal.GetLastWin32Error(), "couldn't turn off System32 redirection");
                        try { Process.Start(admin); }
                        finally { Wow64RevertWow64FsRedirection(previous); }
                    }
                }
                else if (Redirected)
                    Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + target + "\""));
                else
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223)
            {
                // The UAC prompt was cancelled.
            }
            catch (Exception e)
            {
                _logger.Error(e, "Home Shelves: couldn't open " + app.Name);
                // A dialog, since Playnite's notifications aren't visible on Home or from the quick search.
                API.Instance?.Dialogs.ShowErrorMessage(e.Message, "Home Shelves couldn't open " + app.Name);
            }
        }

        // Playnite runs as 32-bit, and Windows redirects a 32-bit process's System32 launches to SysWOW64, which opens
        // the 32-bit copies ("Task Manager (32 bit)", an x86 Command Prompt), with or without a UAC prompt. A 32-bit
        // process also reads "Program Files" in a Start menu shortcut as "Program Files (x86)", so a shortcut that stores
        // its target that way (Chrome's does) points at a file that doesn't exist. So on 64-bit Windows, apps open
        // through 64-bit Explorer, which uses their Start menu entry as normal.
        private static readonly bool Redirected = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess;
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool Wow64DisableWow64FsRedirection(out IntPtr previous);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool Wow64RevertWow64FsRedirection(IntPtr previous);

        // Everything under System32, plus regedit.exe in the Windows folder, the paths Microsoft's file system redirector
        // documentation lists.
        private static bool InSystem32(WindowsApp app)
        {
            if (!Redirected || app.ExePath == null)
                return false;
            var path = Path.GetFullPath(app.ExePath);
            var system32 = Environment.SystemDirectory.TrimEnd('\\') + "\\";
            var regedit = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe");
            return path.StartsWith(system32, StringComparison.OrdinalIgnoreCase) || string.Equals(path, regedit, StringComparison.OrdinalIgnoreCase);
        }

        public bool CanShowLocation(WindowsApp app) => app.ExePath != null && File.Exists(app.ExePath);

        public void ShowLocation(WindowsApp app)
        {
            if (CanShowLocation(app))
                Process.Start("explorer.exe", "/select,\"" + app.ExePath + "\"");
        }

        // ---------- usage ----------

        // How often and how recently an app was opened from the search, so the ones in use rank higher.
        public int UseCount(WindowsApp app) => _usage.TryGetValue(app.Id, out var u) ? u.Key : 0;

        private void RecordUse(WindowsApp app)
        {
            _usage[app.Id] = new KeyValuePair<int, DateTime>(UseCount(app) + 1, DateTime.Now);
            try
            {
                File.WriteAllLines(_usageFile, _usage.Select(u => u.Value.Key + "\t" + u.Value.Value.Ticks + "\t" + u.Key));
            }
            catch (Exception e)
            {
                _logger.Warn(e, "Home Shelves: couldn't save app usage.");
            }
        }

        private void LoadUsage()
        {
            if (!File.Exists(_usageFile))
                return;
            foreach (var line in File.ReadAllLines(_usageFile))
            {
                var parts = line.Split(new[] { '\t' }, 3);
                if (parts.Length == 3 && int.TryParse(parts[0], out var count) && long.TryParse(parts[1], out var ticks))
                    _usage[parts[2]] = new KeyValuePair<int, DateTime>(count, new DateTime(ticks));
            }
        }

        // ---------- icons ----------

        // The app's own icon, as Windows draws it. Call on the UI thread.
        public BitmapSource Icon(WindowsApp app, int pixels)
        {
            if (_icons.TryGetValue(app.Id, out var cached))
                return cached;
            BitmapSource image = null;
            IntPtr bitmap = IntPtr.Zero;
            try
            {
                var iid = typeof(IShellItemImageFactory).GUID;
                SHCreateItemFromParsingName("shell:AppsFolder\\" + app.Id, IntPtr.Zero, ref iid, out var factory);
                // A Store app's logo comes back as an image rather than an icon, so asking for an icon only gets
                // Windows' blank file icon. Store apps are the ones whose id is "package family name!app id".
                var flags = app.Id.Contains("!") ? SIIGBF_BIGGERSIZEOK : SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK;
                if (factory.GetImage(new SIZE { cx = pixels, cy = pixels }, flags, out bitmap) == 0)
                    image = FromHBitmap(bitmap);
                Marshal.ReleaseComObject(factory);
            }
            catch (Exception)
            {
                image = null;
            }
            finally
            {
                if (bitmap != IntPtr.Zero)
                    DeleteObject(bitmap);
            }
            _icons[app.Id] = image;
            return image;
        }

        // Copies the bitmap's pixels with their transparency, which the usual conversion drops.
        private static BitmapSource FromHBitmap(IntPtr bitmap)
        {
            var section = new DIBSECTION();
            if (GetObject(bitmap, Marshal.SizeOf(typeof(DIBSECTION)), ref section) == 0 || section.dsBm.bmBits == IntPtr.Zero || section.dsBm.bmBitsPixel != 32)
                return null;
            var width = section.dsBm.bmWidth;
            var height = section.dsBm.bmHeight;
            var stride = section.dsBm.bmWidthBytes;
            var pixels = new byte[stride * height];
            Marshal.Copy(section.dsBm.bmBits, pixels, 0, pixels.Length);
            if (section.dsBmih.biHeight > 0) // bottom-up rows
            {
                var flipped = new byte[pixels.Length];
                for (var y = 0; y < height; y++)
                    Buffer.BlockCopy(pixels, y * stride, flipped, (height - 1 - y) * stride, stride);
                pixels = flipped;
            }
            var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            image.Freeze();
            return image;
        }

        private const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;

        [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAP
        {
            public int bmType, bmWidth, bmHeight, bmWidthBytes;
            public ushort bmPlanes, bmBitsPixel;
            public IntPtr bmBits;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth, biHeight;
            public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter;
            public uint biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DIBSECTION
        {
            public BITMAP dsBm;
            public BITMAPINFOHEADER dsBmih;
            public uint dsBitfields0, dsBitfields1, dsBitfields2;
            public IntPtr dshSection;
            public uint dsOffset;
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid folderId, uint flags, IntPtr token, out IntPtr path);

        [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr handle, int size, ref DIBSECTION section);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    }
}
