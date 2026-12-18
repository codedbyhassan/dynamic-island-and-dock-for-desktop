using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Island
{
    /// Windows stops drawing a minimised window, so there is nothing to mirror. While the island
    /// shows a minimised player's video, the player is restored just past the edge of the screen
    /// (out of sight, without taking focus) and put back exactly as it was afterwards.
    internal static class Parking
    {
        class Spot { public Native.WINDOWPLACEMENT Was; public bool Held; }
        static readonly System.Collections.Generic.Dictionary<IntPtr, Spot> parked = new System.Collections.Generic.Dictionary<IntPtr, Spot>();

        public static bool IsParked(IntPtr h) => parked.ContainsKey(h);

        /// Keep this minimised window drawable for the island (held until Release).
        public static void Hold(IntPtr h) { Park(h, false); if (parked.TryGetValue(h, out var s)) s.Held = true; }

        /// The island no longer needs it: minimise it again.
        public static void Release(IntPtr h)
        {
            if (!parked.TryGetValue(h, out var s)) return;
            s.Held = false; Unpark(h);
        }

        public static void Park(IntPtr h, bool temporary)
        {
            if (h == IntPtr.Zero || parked.ContainsKey(h) || !Native.IsIconic(h)) return;
            var wp = new Native.WINDOWPLACEMENT { length = Marshal.SizeOf<Native.WINDOWPLACEMENT>() };
            if (!Native.GetWindowPlacement(h, ref wp)) return;
            var spot = new Spot { Was = wp };
            parked[h] = spot;
            int off = 1; Native.DwmSetWindowAttribute(h, 3, ref off, 4);           // no restore/minimise animation
            int w = wp.rcNormal.right - wp.rcNormal.left, ht = wp.rcNormal.bottom - wp.rcNormal.top;
            if (w < 200 || ht < 150) { w = 960; ht = 560; }
            int x = Native.GetSystemMetrics(76) + Native.GetSystemMetrics(78) + 400;  // right of every screen
            var away = wp; away.flags = 0; away.showCmd = 4;                         // SW_SHOWNOACTIVATE
            away.rcNormal = new Native.RECT { left = x, top = 0, right = x + w, bottom = ht };
            Native.SetWindowPlacement(h, ref away);
            if (temporary)
            {
                var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                t.Tick += (s, e) => { t.Stop(); if (parked.TryGetValue(h, out var sp) && !sp.Held) Unpark(h); };
                t.Start();
            }
        }

        /// Minimise it again, with its old position and size.
        static void Unpark(IntPtr h)
        {
            if (!parked.TryGetValue(h, out var s)) return;
            parked.Remove(h);
            var wp = s.Was; wp.showCmd = 7;                                          // SW_SHOWMINNOACTIVE
            Native.SetWindowPlacement(h, ref wp);
            int on = 0; Native.DwmSetWindowAttribute(h, 3, ref on, 4);
        }

        /// Put a parked window back on screen and in front. Returns false if it wasn't parked.
        public static bool Reveal(IntPtr h)
        {
            if (!parked.TryGetValue(h, out var s)) return false;
            parked.Remove(h);
            var wp = s.Was; wp.showCmd = (s.Was.flags & 2) != 0 ? 3 : 1;           // maximised or normal, as before
            int on = 0; Native.DwmSetWindowAttribute(h, 3, ref on, 4);
            Native.SetWindowPlacement(h, ref wp);
            Native.Focus(h);
            return true;
        }

        /// A parked window that got focus some other way (Alt+Tab) comes back on screen.
        public static void Check()
        {
            var fg = Native.GetForegroundWindow();
            if (parked.ContainsKey(fg) && !Busy) Reveal(fg);
        }
        public static bool Busy;   // set while we focus it ourselves to press a key

        public static void ReleaseAll() { foreach (var h in new System.Collections.Generic.List<IntPtr>(parked.Keys)) { parked[h].Held = false; Unpark(h); } }
    }

    /// Shows another app's window live inside one of our elements, using Windows' own
    /// thumbnail compositor (the same thing Alt+Tab and taskbar previews use). The video
    /// keeps playing in the real app; this is a live mirror of it, so it costs almost nothing.
    internal class LiveVideo
    {
        readonly Window host;
        public FrameworkElement Box;
        public Func<double> Aspect;
        /// Width ÷ height of what is being shown (0 until known).
        public double SourceAspect { get; private set; }
        IntPtr surfaceFor, surface; DateTime surfaceAt;

        /// The child window the player draws the video into (VLC: "VLC video output").
        IntPtr VideoSurface()
        {
            if (surfaceFor == source && (DateTime.Now - surfaceAt).TotalMilliseconds < 700) return surface;
            surfaceFor = source; surfaceAt = DateTime.Now; surface = IntPtr.Zero;
            IntPtr main = IntPtr.Zero, output = IntPtr.Zero;
            Native.EnumChildWindows(source, (h, l) =>
            {
                if (!Native.IsWindowVisible(h)) return true;
                var sb = new System.Text.StringBuilder(64); Native.GetClassName(h, sb, 64);
                var c = sb.ToString();
                if (c.StartsWith("VLC video output")) output = h;
                else if (c.StartsWith("VLC video main")) main = h;
                return true;
            }, IntPtr.Zero);
            surface = output != IntPtr.Zero ? output : main;
            return surface;
        }
        IntPtr thumb, source, held; bool cropVlc, hooked;

        public LiveVideo(Window host) { this.host = host; }

        public void Show(IntPtr window, bool isVlc)
        {
            if (window != source)
            {
                Stop();
                var h = new WindowInteropHelper(host).Handle;
                if (h == IntPtr.Zero || Native.DwmRegisterThumbnail(h, window, out thumb) != 0) { thumb = IntPtr.Zero; return; }
                source = window; cropVlc = isVlc;
            }
            if (!hooked) { CompositionTarget.Rendering += Frame; hooked = true; }
            Update();
        }

        public void Stop()
        {
            if (hooked) { CompositionTarget.Rendering -= Frame; hooked = false; }
            if (thumb != IntPtr.Zero) Native.DwmUnregisterThumbnail(thumb);
            thumb = IntPtr.Zero; source = IntPtr.Zero;
            if (held != IntPtr.Zero) { Parking.Release(held); held = IntPtr.Zero; }
        }


        void Frame(object s, EventArgs e) => Update();   // follows the island while it animates

        void Update()
        {
            if (thumb == IntPtr.Zero) return;
            var p = new Native.DWM_THUMBNAIL_PROPERTIES { dwFlags = 0x8, fVisible = false };
            if (Box == null || !Box.IsVisible || Box.ActualWidth < 4 || PresentationSource.FromVisual(Box) == null)
            {
                Native.DwmUpdateThumbnailProperties(thumb, ref p); return;
            }
            var dpi = VisualTreeHelper.GetDpi(host);
            Point o;
            try { o = Box.TransformToAncestor(host).Transform(new Point(0, 0)); } catch { return; }
            double bx = o.X * dpi.DpiScaleX, by = o.Y * dpi.DpiScaleY, bw = Box.ActualWidth * dpi.DpiScaleX, bh = Box.ActualHeight * dpi.DpiScaleY;

            // only once the island is big enough to contain the video (it does not clip to our rounded shape)
            var parent = host.Content as FrameworkElement;
            if (parent != null && (o.Y + Box.ActualHeight > parent.ActualHeight || IslandTooSmall())) { Native.DwmUpdateThumbnailProperties(thumb, ref p); return; }

            if (!Native.GetClientRect(source, out var cr)) return;
            int cw = cr.right - cr.left, ch = cr.bottom - cr.top;
            if (cw < 10 || ch < 10) { Native.DwmUpdateThumbnailProperties(thumb, ref p); return; }
            // just the picture: the player's own video surface, not its menus, buttons or borders
            var src = new Native.RECT { left = 0, top = 0, right = cw, bottom = ch };
            var surface = VideoSurface();
            if (surface != IntPtr.Zero && Native.GetWindowRect(surface, out var vr))
            {
                var origin = new Native.POINT(); Native.ClientToScreen(source, ref origin);
                src = new Native.RECT { left = vr.left - origin.x, top = vr.top - origin.y, right = vr.right - origin.x, bottom = vr.bottom - origin.y };
                src.left = Math.Max(0, src.left); src.top = Math.Max(0, src.top); src.right = Math.Min(cw, src.right); src.bottom = Math.Min(ch, src.bottom);
            }
            else if (cropVlc) src.top = Math.Min(ch / 4, (int)(21 * dpi.DpiScaleY));
            // trim black bars when we know the video's shape
            double a = Aspect?.Invoke() ?? 0;
            if (a > 0.2)
            {
                double w0 = src.right - src.left, h0 = src.bottom - src.top;
                if (w0 / h0 > a + 0.01) { int nw = (int)(h0 * a); src.left += (int)((w0 - nw) / 2); src.right = src.left + nw; }
                else if (w0 / h0 < a - 0.01) { int nh = (int)(w0 / a); src.top += (int)((h0 - nh) / 2); src.bottom = src.top + nh; }
            }
            cw = src.right - src.left; int sh = src.bottom - src.top;
            if (cw < 10 || sh < 10) { Native.DwmUpdateThumbnailProperties(thumb, ref p); return; }
            SourceAspect = (double)cw / sh;

            double scale = Math.Min(bw / cw, bh / sh);
            if (Math.Abs(bw / cw - bh / sh) / Math.Max(bw / cw, bh / sh) < 0.12) scale = Math.Max(bw / cw, bh / sh);   // nearly the same shape: fill the box
            double dw = cw * scale, dh = sh * scale;
            double dx = bx + (bw - dw) / 2, dy = by + (bh - dh) / 2;
            p.dwFlags = 0x1 | 0x2 | 0x4 | 0x8 | 0x10;
            p.rcDestination = new Native.RECT { left = (int)dx, top = (int)dy, right = (int)(dx + dw), bottom = (int)(dy + dh) };
            p.rcSource = src;
            p.opacity = 255; p.fVisible = true; p.fSourceClientAreaOnly = true;
            Native.DwmUpdateThumbnailProperties(thumb, ref p);
        }

        /// The pill around the video is still growing.
        bool IslandTooSmall()
        {
            FrameworkElement e = Box;
            while (e != null && !(e is System.Windows.Controls.Border b && b.Background == Brushes.Black && b.ClipToBounds)) e = VisualTreeHelper.GetParent(e) as FrameworkElement;
            if (e == null) return false;
            try
            {
                var bo = Box.TransformToAncestor(e).Transform(new Point(0, 0));
                return bo.Y + Box.ActualHeight > e.ActualHeight - 4 || bo.X + Box.ActualWidth > e.ActualWidth;
            }
            catch { return false; }
        }
    }
}
