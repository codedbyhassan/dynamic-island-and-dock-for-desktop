using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Island
{
    internal class Download
    {
        public string Partial;      // the file being written (.crdownload, .part …)
        public string Name;         // what it will be called
        public string Target;       // final path, when the browser told us
        public long Received, Total; // Total 0 = unknown
        public double Bps;
        public double Fraction => Total > 0 ? Math.Min(1, (double)Received / Total) : -1;
    }

    /// Downloads in progress, seen from the partial files browsers write into the Downloads folder.
    /// Chromium browsers (Chrome, Edge, Brave) also record the full size, which gives a real percentage.
    internal static class Downloads
    {
        static readonly string[] PartialExt = { ".crdownload", ".part", ".partial", ".download", ".opdownload" };
        public static readonly string Folder = KnownFolders.Downloads;
        public static List<Download> Active { get; private set; } = new List<Download>();
        public static event Action<string> Finished;   // final path

        static readonly Dictionary<string, (long size, DateTime at)> last = new Dictionary<string, (long, DateTime)>();
        static Dictionary<string, (string target, long total)> fromBrowser = new Dictionary<string, (string, long)>(StringComparer.OrdinalIgnoreCase);
        static DateTime lastDb = DateTime.MinValue;

        public static void Sample()
        {
            if (Demo.Has("download"))
            {
                // sample download for screenshots: 8.43 GB, moving along at ~4 MB/s
                long total = 9_051_683_000; double secs = (DateTime.Now - Demo.Started).TotalSeconds;
                Active = new List<Download> { new Download { Name = "ubuntu-26.04-desktop-amd64.iso", Received = Math.Min(total, 5_615_000_000 + (long)(secs * 4_200_000)), Total = total, Bps = 4_200_000 } };
                return;
            }
            List<string> partials;
            try { partials = Directory.EnumerateFiles(Folder).Where(f => PartialExt.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList(); }
            catch { partials = new List<string>(); }

            if (partials.Count > 0 && (DateTime.Now - lastDb).TotalSeconds > 3) { lastDb = DateTime.Now; ReadBrowsers(); }

            var now = DateTime.UtcNow; var list = new List<Download>();
            foreach (var p in partials)
            {
                long size; try { size = new FileInfo(p).Length; } catch { continue; }
                var d = new Download { Partial = p, Received = size, Name = Path.GetFileNameWithoutExtension(p) };
                if (fromBrowser.TryGetValue(p, out var b)) { d.Target = b.target; d.Total = b.total; if (!string.IsNullOrEmpty(b.target)) d.Name = Path.GetFileName(b.target); }
                if (d.Name.StartsWith("Unconfirmed ", StringComparison.OrdinalIgnoreCase) && d.Target == null) d.Name = "Download";
                if (last.TryGetValue(p, out var l) && (now - l.at).TotalSeconds > 0.2) d.Bps = Math.Max(0, (size - l.size) / (now - l.at).TotalSeconds);
                last[p] = (size, now);
                list.Add(d);
            }
            // a partial file that went away: the download finished (or was cancelled, then nothing is there)
            foreach (var gone in Active.Where(a => !partials.Contains(a.Partial)))
            {
                last.Remove(gone.Partial);
                string final = gone.Target ?? Path.Combine(Folder, gone.Name);
                if (!File.Exists(final))
                {
                    // Firefox / others: same name without the partial extension
                    var guess = Path.Combine(Folder, Path.GetFileNameWithoutExtension(gone.Partial));
                    final = File.Exists(guess) ? guess : null;
                }
                if (final != null) Finished?.Invoke(final);
            }
            Active = list;
        }

        /// The newest files in Downloads.
        public static List<FileInfo> Recent(int n)
        {
            try
            {
                return new DirectoryInfo(Folder).EnumerateFiles()
                    .Where(f => !PartialExt.Contains(f.Extension.ToLowerInvariant()) && (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                    .OrderByDescending(f => f.LastWriteTime).Take(n).ToList();
            }
            catch { return new List<FileInfo>(); }
        }

        /// Chromium keeps downloads in its History database; a copy of it gives each download's full size.
        static void ReadBrowsers()
        {
            var map = new Dictionary<string, (string, long)>(StringComparer.OrdinalIgnoreCase);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roots = new[] { @"Google\Chrome\User Data", @"Microsoft\Edge\User Data", @"BraveSoftware\Brave-Browser\User Data" };
            foreach (var r in roots)
            {
                var dir = Path.Combine(local, r);
                if (!Directory.Exists(dir)) continue;
                IEnumerable<string> profiles;
                try { profiles = Directory.GetDirectories(dir).Where(p => File.Exists(Path.Combine(p, "History"))); } catch { continue; }
                foreach (var prof in profiles)
                {
                    var tmp = Path.Combine(Path.GetTempPath(), "island-history-" + Guid.NewGuid().ToString("N") + ".db");
                    try
                    {
                        using (var src = new FileStream(Path.Combine(prof, "History"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var dst = File.Create(tmp)) src.CopyTo(dst);
                        using var con = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + tmp + ";Mode=ReadOnly;Pooling=False");
                        con.Open();
                        using var c = con.CreateCommand();
                        c.CommandText = "select current_path, target_path, total_bytes from downloads where state = 0";
                        using var rd = c.ExecuteReader();
                        while (rd.Read())
                        {
                            var cur = rd.IsDBNull(0) ? "" : rd.GetString(0);
                            if (cur.Length > 0) map[cur] = (rd.IsDBNull(1) ? null : rd.GetString(1), rd.IsDBNull(2) ? 0 : rd.GetInt64(2));
                        }
                    }
                    catch { }
                    finally { try { File.Delete(tmp); } catch { } }
                }
            }
            fromBrowser = map;
        }

        public static string Size(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.00") + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0.0") + " MB";
            if (b >= 1024) return (b / 1024.0).ToString("0") + " KB";
            return b + " B";
        }
    }

    internal class SensorUse { public string App; public DateTime Since; public bool Camera; }

    /// Which apps are using the microphone or camera right now (the same record Windows' privacy indicator reads).
    internal static class Sensors
    {
        const string Root = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
        public static List<SensorUse> InUse { get; private set; } = new List<SensorUse>();

        public static void Sample()
        {
            var list = new List<SensorUse>();
            if (Demo.Has("mic")) { InUse = new List<SensorUse> { new SensorUse { App = "Voice Recorder", Since = Demo.Started.AddSeconds(-14) } }; return; }
            Read("microphone", false, list);
            Read("webcam", true, list);
            InUse = list;
        }

        static void Read(string cap, bool camera, List<SensorUse> list)
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(Root + cap);
                if (k == null) return;
                foreach (var name in k.GetSubKeyNames())
                {
                    if (name == "NonPackaged")
                    {
                        using var np = k.OpenSubKey(name);
                        if (np == null) continue;
                        foreach (var n2 in np.GetSubKeyNames()) Check(np, n2, Path.GetFileNameWithoutExtension(n2.Replace('#', '\\')), camera, list);
                    }
                    else Check(k, name, name.Split('_')[0].Split('.').Last(), camera, list);
                }
            }
            catch { }
        }

        static void Check(RegistryKey parent, string sub, string app, bool camera, List<SensorUse> list)
        {
            try
            {
                using var a = parent.OpenSubKey(sub);
                if (a == null) return;
                long start = Convert.ToInt64(a.GetValue("LastUsedTimeStart") ?? 0L), stop = Convert.ToInt64(a.GetValue("LastUsedTimeStop") ?? 0L);
                if (start > 0 && stop == 0)
                {
                    if (app.Length > 0) app = char.ToUpper(app[0]) + app.Substring(1);
                    list.Add(new SensorUse { App = app, Since = DateTime.FromFileTime(start), Camera = camera });
                }
            }
            catch { }
        }
    }

    internal static class KnownFolders
    {
        [System.Runtime.InteropServices.DllImport("shell32.dll")]
        static extern int SHGetKnownFolderPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out string path);
        public static string Get(string guid, string fallback)
        {
            try { if (SHGetKnownFolderPath(new Guid(guid), 0, IntPtr.Zero, out var p) == 0) return p; } catch { }
            return fallback;
        }
        static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        // demo mode points the user folders at a folder of sample files
        static string D(string name, Func<string> real) => Demo.Home != null ? Path.Combine(Demo.Home, name) : real();
        public static string Downloads => D("Downloads", () => Get("374DE290-123F-4565-9164-39C4925E467B", Path.Combine(Home, "Downloads")));
        public static string Desktop => D("Desktop", () => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        public static string Documents => D("Documents", () => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        public static string Pictures => D("Pictures", () => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        public static string Music => D("Music", () => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        public static string Videos => D("Videos", () => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        public static string User => Demo.Home ?? Home;
    }

    // Sample data for screenshots: ISLAND_DEMO=download,mic and ISLAND_DEMO_HOME=<folder of sample files>.
    internal static class Demo
    {
        public static readonly DateTime Started = DateTime.Now;
        static readonly string[] parts = (Environment.GetEnvironmentVariable("ISLAND_DEMO") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        public static bool Has(string what) => Array.IndexOf(parts, what) >= 0;
        public static readonly string Home = Environment.GetEnvironmentVariable("ISLAND_DEMO_HOME") is string h && Directory.Exists(h) ? h : null;
        public static readonly string ShotDir = Environment.GetEnvironmentVariable("ISLAND_SHOTS");
        static string ShotName => Environment.GetEnvironmentVariable("ISLAND_SHOTS_NAME") ?? "shot";

        /// Renders a window (at 2x) to a PNG in the ISLAND_SHOTS folder, cropped to what's drawn.
        public static void Save(System.Windows.Window w, string what)
        {
            try
            {
                if (w == null || !w.IsVisible || !(w.Content is System.Windows.FrameworkElement root) || root.ActualWidth < 1) return;
                double s = 2;
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(root.ActualWidth * s), (int)(root.ActualHeight * s), 96 * s, 96 * s, System.Windows.Media.PixelFormats.Pbgra32);
                if (w.Background is System.Windows.Media.Brush bg && !(bg is System.Windows.Media.SolidColorBrush sc && sc.Color.A == 0))
                {
                    var dv = new System.Windows.Media.DrawingVisual();
                    using (var dc = dv.RenderOpen()) dc.DrawRectangle(bg, null, new System.Windows.Rect(0, 0, root.ActualWidth, root.ActualHeight));
                    rtb.Render(dv);
                }
                rtb.Render(root);
                // crop away the transparent margin around the content
                int W = rtb.PixelWidth, H = rtb.PixelHeight; var px = new byte[W * H * 4]; rtb.CopyPixels(px, W * 4, 0);
                int x0 = W, y0 = H, x1 = -1, y1 = -1;
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) if (px[(y * W + x) * 4 + 3] > 8) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
                if (x1 < 0) return;
                int pad = 24;
                x0 = Math.Max(0, x0 - pad); y0 = Math.Max(0, y0 - pad); x1 = Math.Min(W - 1, x1 + pad); y1 = Math.Min(H - 1, y1 + pad);
                var crop = new System.Windows.Media.Imaging.CroppedBitmap(rtb, new System.Windows.Int32Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1));
                Directory.CreateDirectory(ShotDir);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(crop));
                string file = Path.Combine(ShotDir, what + "-" + ShotName + ".png");
                for (int i = 2; File.Exists(file) && what == "files"; i++) file = Path.Combine(ShotDir, what + "-" + ShotName + "-" + i + ".png");
                using var fs = File.Create(file); enc.Save(fs);
            }
            catch { }
        }
    }
}
