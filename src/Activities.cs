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
            ReadIdm(list, now);
            // a download that went away: it finished (or was cancelled, then nothing is there)
            foreach (var gone in Active.Where(a => !list.Any(x => x.Partial == a.Partial)))
            {
                last.Remove(gone.Partial);
                if (gone.Partial.StartsWith("idm:")) { if (gone.Target != null && File.Exists(gone.Target)) Report(gone.Target); continue; }
                string final = gone.Target ?? Path.Combine(Folder, gone.Name);
                if (!File.Exists(final))
                {
                    // Firefox / others: same name without the partial extension
                    var guess = Path.Combine(Folder, Path.GetFileNameWithoutExtension(gone.Partial));
                    final = File.Exists(guess) ? guess : null;
                }
                if (final != null) Report(final);
            }
            Active = list;
            WatchFolder();
            CheckArrivals();
        }

        // ---------- downloads too quick to see ----------
        // A small file (an image, a PDF) is done in well under a second, before the check above ever sees its
        // .crdownload. So we also watch Downloads for new files. Only ones carrying the browser's "came from the
        // internet" mark (the Zone.Identifier stream Chrome, Edge, Firefox and IDM add) count, so files you
        // copy or save into Downloads yourself don't set it off.
        static FileSystemWatcher watcher;
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> arrivals = new System.Collections.Concurrent.ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, DateTime> reported = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, DateTime> ignored = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        /// Our own Save box moving a file into Downloads shouldn't count as a new download.
        public static void Ignore(string path) { lock (ignored) ignored[path] = DateTime.Now; }

        static void Report(string path)
        {
            lock (reported)
            {
                foreach (var k in reported.Where(kv => (DateTime.Now - kv.Value).TotalMinutes > 10).Select(kv => kv.Key).ToList()) reported.Remove(k);
                if (reported.ContainsKey(path)) return;
                reported[path] = DateTime.Now;
            }
            arrivals.TryRemove(path, out _);
            Finished?.Invoke(path);
        }

        static void WatchFolder()
        {
            if (watcher != null || Demo.Home != null || !Directory.Exists(Folder)) return;
            try
            {
                watcher = new FileSystemWatcher(Folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName };
                watcher.Created += (s, e) => Arrived(e.FullPath);
                watcher.Renamed += (s, e) => Arrived(e.FullPath);   // Chrome: x.crdownload → x.jpg
                watcher.EnableRaisingEvents = true;
            }
            catch { watcher = null; }
        }

        static void Arrived(string p)
        {
            var ext = Path.GetExtension(p).ToLowerInvariant();
            if (PartialExt.Contains(ext) || ext == ".tmp" || ext == ".ini" || Path.GetFileName(p).StartsWith("~$") || Path.GetFileName(p).StartsWith(".")) return;
            // Downloads itself or one folder down (IDM's Compressed, Video, …)
            var parent = Path.GetDirectoryName(p);
            if (!string.Equals(parent, Folder, StringComparison.OrdinalIgnoreCase) && !string.Equals(Path.GetDirectoryName(parent), Folder, StringComparison.OrdinalIgnoreCase)) return;
            arrivals[p] = DateTime.Now;
        }

        /// Runs with the 1-second update: a new file counts once it's settled and carries the internet mark.
        static void CheckArrivals()
        {
            foreach (var kv in arrivals.ToArray())
            {
                var p = kv.Key; var age = (DateTime.Now - kv.Value).TotalSeconds;
                if (age > 20 || !File.Exists(p)) { arrivals.TryRemove(p, out _); continue; }
                lock (ignored)
                {
                    foreach (var k in ignored.Where(x => (DateTime.Now - x.Value).TotalSeconds > 30).Select(x => x.Key).ToList()) ignored.Remove(k);
                    if (ignored.ContainsKey(p)) { arrivals.TryRemove(p, out _); continue; }
                }
                if (age < 0.8) continue;   // let the browser finish writing and add its mark
                bool marked = false, free = false;
                try { marked = File.Exists(p + ":Zone.Identifier"); } catch { }
                if (!marked) { if (age > 6) arrivals.TryRemove(p, out _); continue; }
                try { using (new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read)) free = true; } catch { }
                if (free) Report(p);
            }
        }

        // ---------- Internet Download Manager ----------
        // IDM builds files in its own folder and only puts them in place at the end, so nothing shows up in
        // Downloads while it works. It keeps each download in HKCU\Software\DownloadManager\<id>:
        // LocalFileName (where it will be saved), FileSize and Downloaded (8-byte numbers) and Speed.
        static readonly Dictionary<string, DateTime> idmMoved = new Dictionary<string, DateTime>();

        static void ReadIdm(List<Download> list, DateTime now)
        {
            try
            {
                using var root = Registry.CurrentUser.OpenSubKey(@"Software\DownloadManager");
                if (root == null) return;
                string data = null;
                try { var app = root.GetValue("AppDataIDMFolder") as string; if (!string.IsNullOrEmpty(app)) data = Path.Combine(app, "DwnlData"); } catch { }
                foreach (var id in root.GetSubKeyNames())
                {
                    if (!id.All(char.IsDigit)) continue;
                    using var k = root.OpenSubKey(id);
                    if (k == null) continue;
                    long total = Num(k.GetValue("FileSize")), got = Num(k.GetValue("Downloaded"));
                    var target = k.GetValue("LocalFileName") as string;
                    if (total <= 0 || string.IsNullOrEmpty(target) || got >= total) continue;   // finished ones: no disk scan
                    // the pieces IDM has on disk can be ahead of what it last wrote to the registry
                    if (data != null) got = Math.Max(got, PieceBytes(data, id));
                    if (got >= total) continue;
                    string key = "idm:" + id;
                    double bps = 0;
                    if (last.TryGetValue(key, out var l))
                    {
                        if (got != l.size) idmMoved[key] = now;
                        if ((now - l.at).TotalSeconds > 0.2) bps = Math.Max(0, (got - l.size) / (now - l.at).TotalSeconds);
                    }
                    last[key] = (got, now);
                    // only downloads that are actually moving (paused or failed ones stay quiet)
                    if (!idmMoved.TryGetValue(key, out var moved) || (now - moved).TotalSeconds > 8) continue;
                    if (bps <= 0) bps = Num(k.GetValue("Speed"));
                    list.Add(new Download { Partial = key, Name = Path.GetFileName(target), Target = target, Received = got, Total = total, Bps = bps });
                }
            }
            catch { }
        }

        static long PieceBytes(string data, string id)
        {
            try
            {
                long sum = 0;
                foreach (var dir in Directory.EnumerateDirectories(data, "*_" + id, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true }))
                    foreach (var f in Directory.EnumerateFiles(dir)) try { sum += new FileInfo(f).Length; } catch { }
                return sum;
            }
            catch { return 0; }
        }

        static long Num(object v) => v switch
        {
            byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
            byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0),
            int i => (uint)i,
            long l => l,
            string s when long.TryParse(s, out var n) => n,
            _ => 0
        };

        /// The newest files in Downloads.
        /// Only files that arrived after "since" (the island's Clear button).
        public static List<FileInfo> Recent(int n, DateTime since, ISet<string> hidden = null)
        {
            // a download's arrival is when the file was created here (some browsers keep the server's modified date)
            static DateTime Arrived(FileInfo f) => f.CreationTime > f.LastWriteTime ? f.CreationTime : f.LastWriteTime;
            return Recent(200).Where(f => Arrived(f) > since && (hidden == null || !hidden.Contains(f.FullName))).OrderByDescending(Arrived).Take(n).ToList();
        }

        public static List<FileInfo> Recent(int n)
        {
            try
            {
                // one level down too: IDM files downloads into category folders (Compressed, Documents, Programs…)
                return new DirectoryInfo(Folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true })
                    .Where(f => !f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) && !PartialExt.Contains(f.Extension.ToLowerInvariant()) && (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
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
        static extern int SHGetKnownFolderPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
        public static string Get(string guid, string fallback)
        {
            // the path comes back as UTF-16 that we must free; reading it as a plain string gave a broken path
            try
            {
                if (SHGetKnownFolderPath(new Guid(guid), 0, IntPtr.Zero, out var ptr) == 0 && ptr != IntPtr.Zero)
                {
                    var p = System.Runtime.InteropServices.Marshal.PtrToStringUni(ptr);
                    System.Runtime.InteropServices.Marshal.FreeCoTaskMem(ptr);
                    if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) return p;
                }
            }
            catch { }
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

    // ISLAND_PROFILE=<file>: every 30 s writes how long each part of the 1-second update took and which
    // threads used the CPU (UI thread, WPF's render thread, workers). Off unless the variable is set.
    internal static class Prof
    {
        static readonly string file = Environment.GetEnvironmentVariable("ISLAND_PROFILE");
        static readonly Dictionary<string, (double ms, int n)> parts = new Dictionary<string, (double, int)>();
        static readonly System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        static Dictionary<int, double> lastThreads = new Dictionary<int, double>();
        static int uiThread; static DateTime since;
        public static bool On => file != null;
        public static double Now => sw.Elapsed.TotalMilliseconds;
        public static void Add(string name, double t0) { if (!On) return; var d = Now - t0; parts.TryGetValue(name, out var v); parts[name] = (v.ms + d, v.n + 1); }
        public static void Time(string name, Action a) { if (!On) { a(); return; } var t0 = Now; a(); Add(name, t0); }
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern int GetCurrentThreadId();

        public static void Start()
        {
            if (!On) return;
            uiThread = GetCurrentThreadId(); since = DateTime.Now; lastThreads = Snapshot();
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            t.Tick += (s, e) => Dump();
            t.Start();
        }

        static Dictionary<int, double> Snapshot()
        {
            var d = new Dictionary<int, double>();
            foreach (System.Diagnostics.ProcessThread th in System.Diagnostics.Process.GetCurrentProcess().Threads)
                try { d[th.Id] = th.TotalProcessorTime.TotalMilliseconds; } catch { }
            return d;
        }

        static void Dump()
        {
            var now = Snapshot(); double wall = (DateTime.Now - since).TotalMilliseconds;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"--- {DateTime.Now:HH:mm:ss}  window {wall / 1000:0}s  (CPU % of one core)");
            foreach (var x in now.Select(kv => (id: kv.Key, ms: kv.Value - (lastThreads.TryGetValue(kv.Key, out var p) ? p : 0))).Where(x => x.ms > 1).OrderByDescending(x => x.ms).Take(8))
                sb.AppendLine($"  thread {x.id}{(x.id == uiThread ? " (UI)" : "")}: {x.ms / wall * 100:0.00}%");
            foreach (var kv in parts.OrderByDescending(p => p.Value.ms))
                sb.AppendLine($"  {kv.Key}: {kv.Value.ms / wall * 100:0.00}%  avg {kv.Value.ms / Math.Max(1, kv.Value.n):0.0} ms x{kv.Value.n}");
            try { File.AppendAllText(file, sb.ToString()); } catch { }
            parts.Clear(); lastThreads = now; since = DateTime.Now;
        }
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
