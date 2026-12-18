using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using LibVLCSharp.Shared;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace Island
{
    /// Plays the same file as the user's VLC, muted, inside the island, using VLC's own engine
    /// (the installed VLC's libvlc: hardware decoding, smooth playback). It follows VLC's position
    /// and play / pause, so the island shows the video while VLC makes the sound, even when VLC is
    /// minimised. The picture is drawn in a small borderless window kept exactly over the island's
    /// video box (a layered window like the island cannot host video itself).
    internal class IslandVideo
    {
        static LibVLC lib; static bool tried;
        readonly Window island;
        Window surface; IntPtr hwnd;
        MediaPlayer mp;
        string file; bool shown;
        Native.RECT lastRect; int lastRadius;
        public FrameworkElement Box;
        public double Radius = 18;
        public event Action Clicked;
        public bool Failed { get; private set; }

        public IslandVideo(Window island) { this.island = island; }

        /// libvlc from the installed VLC (64-bit VLC 3.0).
        public static bool Available
        {
            get
            {
                if (tried) return lib != null;
                tried = true;
                try
                {
                    string dir = VlcFolder();
                    if (dir == null) return false;
                    Core.Initialize(dir);
                    lib = new LibVLC("--quiet", "--no-osd", "--no-video-title-show", "--no-snapshot-preview", "--no-stats", "--no-sub-autodetect-file");
                }
                catch { lib = null; }
                return lib != null;
            }
        }

        static string VlcFolder()
        {
            try
            {
                using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\VideoLAN\VLC");
                var d = k?.GetValue("InstallDir") as string;
                if (d != null && File.Exists(Path.Combine(d, "libvlc.dll"))) return d;
            }
            catch { }
            var def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC");
            return File.Exists(Path.Combine(def, "libvlc.dll")) ? def : null;
        }

        void EnsureSurface()
        {
            if (surface != null) return;
            surface = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
                Background = Brushes.Black, Topmost = true, Owner = island, Width = 10, Height = 10, Left = -2000, Top = -2000,
                Title = "Island video", Cursor = System.Windows.Input.Cursors.Hand
            };
            surface.SourceInitialized += (s, e) => { hwnd = new WindowInteropHelper(surface).Handle; Native.MakeOverlay(hwnd); };
            surface.MouseLeftButtonUp += (s, e) => Clicked?.Invoke();
            surface.Show();
            Native.ShowWindow(hwnd, 0);
            mp = new MediaPlayer(lib) { EnableHardwareDecoding = true, EnableMouseInput = false, EnableKeyInput = false, Hwnd = hwnd };
            mp.EncounteredError += (s, e) => island.Dispatcher.BeginInvoke(new Action(() => { Failed = true; Hide(); }));
        }

        /// Start (or keep) playing this file, paused until Sync says otherwise.
        public void Load(string path)
        {
            if (!Available || path == file) return;
            EnsureSurface();
            file = path; Failed = false; playing = false; lastRate = 1;
            var m = new LibVLCSharp.Shared.Media(lib, new Uri(path));
            m.AddOption(":no-audio");
            m.AddOption(":input-repeat=0");
            mp.Play(m);
            m.Dispose();
            pausePending = true;
        }

        bool playing, pausePending; float lastRate = 1;

        /// Follow the real player: target position in seconds, playing or paused.
        /// Small differences are closed by playing a touch faster or slower (no visible jump);
        /// only a big difference (a seek) jumps.
        public void Sync(double target, bool shouldPlay)
        {
            if (mp == null || file == null || Failed) return;
            long len = mp.Length;
            if (len <= 0) return;                                   // still opening
            double at = mp.Time / 1000.0;
            double diff = at - target;
            if (!shouldPlay)
            {
                if (playing || pausePending || mp.IsPlaying) { mp.SetPause(true); playing = false; pausePending = false; }
                if (Math.Abs(diff) > 0.08) mp.Time = (long)(target * 1000);
                SetRate(1);
                return;
            }
            if (!playing || pausePending) { mp.SetPause(false); playing = true; pausePending = false; }
            if (Math.Abs(diff) > 1.2) { mp.Time = (long)((target + 0.05) * 1000); SetRate(1); }
            else if (Math.Abs(diff) > 0.15) SetRate(diff > 0 ? 0.93f : 1.07f);
            else if (Math.Abs(diff) < 0.05) SetRate(1);
        }

        void SetRate(float r) { if (Math.Abs(r - lastRate) > 0.001f) { mp.SetRate(r); lastRate = r; } }

        /// Length of the file in seconds as our copy sees it (exact), 0 until known.
        public double Length => mp != null && mp.Length > 0 ? mp.Length / 1000.0 : 0;

        /// Width ÷ height of the picture, 0 until known.
        public double Aspect
        {
            get
            {
                if (mp == null) return 0;
                uint w = 0, h = 0;
                try { if (mp.Size(0, ref w, ref h) && w > 0 && h > 0) return (double)w / h; } catch { }
                return 0;
            }
        }

        /// Keep the picture over the box (called every frame while the island is open).
        public void Place(bool visible)
        {
            if (surface == null || hwnd == IntPtr.Zero) return;
            if (!visible || Box == null || !Box.IsVisible || PresentationSource.FromVisual(Box) == null || Failed) { Hide(); return; }
            Point o;
            try { o = Box.PointToScreen(new Point(0, 0)); } catch { Hide(); return; }
            var dpi = VisualTreeHelper.GetDpi(island);
            var r = new Native.RECT { left = (int)Math.Round(o.X), top = (int)Math.Round(o.Y), right = (int)Math.Round(o.X + Box.ActualWidth * dpi.DpiScaleX), bottom = (int)Math.Round(o.Y + Box.ActualHeight * dpi.DpiScaleY) };
            int rad = (int)Math.Round(Radius * dpi.DpiScaleX);
            int w = r.right - r.left, h = r.bottom - r.top;
            if (w < 8 || h < 8) { Hide(); return; }
            if (r.left != lastRect.left || r.top != lastRect.top || r.right != lastRect.right || r.bottom != lastRect.bottom)
            {
                SetWindowPos(hwnd, IntPtr.Zero, r.left, r.top, w, h, 0x0010 | 0x0004);         // NOACTIVATE | NOZORDER
                if (w != lastRect.right - lastRect.left || h != lastRect.bottom - lastRect.top || rad != lastRadius)
                {
                    SetWindowRgn(hwnd, CreateRoundRectRgn(0, 0, w + 1, h + 1, rad * 2, rad * 2), true);
                    // fill the box edge to edge (trim a little off the picture rather than show black bars)
                    try { mp.CropGeometry = w + ":" + h; } catch { }
                }
                lastRect = r; lastRadius = rad;
            }
            if (!shown) { Native.ShowWindow(hwnd, 4); shown = true; }
        }

        public void Hide() { if (shown && hwnd != IntPtr.Zero) Native.ShowWindow(hwnd, 0); shown = false; }

        /// Island closed: hide and pause our copy (kept loaded, so reopening is instant).
        public void Stop()
        {
            Hide();
            if (mp != null && file != null && playing) { mp.SetPause(true); playing = false; }
        }

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
    }
}
