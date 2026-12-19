using System;
using System.Runtime.InteropServices;

namespace Island
{
    /// Screens in physical pixels, for moving the dock and island between monitors.
    internal static class Monitors
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; public int Width => Right - Left; public int Height => Bottom - Top; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, int flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFO mi);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr h, int type, out uint x, out uint y);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, int flags);

        public struct Screen { public IntPtr Handle; public RECT Bounds; public double Scale; public bool Primary; }

        public static Screen At(int x, int y)
        {
            var h = MonitorFromPoint(new POINT { X = x, Y = y }, 2);   // nearest
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfo(h, ref mi);
            double scale = 1;
            try { if (GetDpiForMonitor(h, 0, out var dx, out _) == 0 && dx > 0) scale = dx / 96.0; } catch { }
            return new Screen { Handle = h, Bounds = mi.rcMonitor, Scale = scale, Primary = (mi.dwFlags & 1) != 0 };
        }

        public static Screen Primary => At(0, 0);
        public static int Count => Math.Max(1, GetSystemMetrics(80));   // SM_CMONITORS

        /// Moves a window to a pixel rectangle without activating it or changing its z-order.
        public static void Place(IntPtr hwnd, int x, int y, int w, int h) => SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, 0x0010 | 0x0004);   // NOACTIVATE | NOZORDER
    }
}
