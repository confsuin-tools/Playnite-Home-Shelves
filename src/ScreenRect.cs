using System;
using System.Runtime.InteropServices;

namespace HomeShelves
{
    // A window's rectangle on screen, in the physical pixels SetWindowPos uses.
    internal struct ScreenRect
    {
        public int Left, Top, Right, Bottom;

        public static readonly ScreenRect Empty = new ScreenRect();
        public bool IsEmpty => Right <= Left || Bottom <= Top;
        public int Width => Right - Left;
        public int Height => Bottom - Top;

        public static ScreenRect Of(IntPtr window) =>
            window != IntPtr.Zero && GetWindowRect(window, out var rect) ? rect : Empty;

        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out ScreenRect rect);
    }
}
