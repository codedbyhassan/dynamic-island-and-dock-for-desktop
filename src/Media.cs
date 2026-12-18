using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WMC = Windows.Media.Control;

namespace Island
{
    /// What is playing and how to control it.
    ///  - Apps that report to Windows' media controls (Spotify, browsers, Media Player...): full control.
    ///  - VLC with its local web remote turned on: full control, position, seek, artwork.
    ///  - VLC without it: title from the window, playing state from its sound, and control by
    ///    briefly focusing VLC and pressing its own shortcut keys.
    internal class Media
    {
        enum Source { None, Smtc, VlcWeb, VlcKeys }

        readonly Settings settings;
        WMC.GlobalSystemMediaTransportControlsSessionManager mgr;
        WMC.GlobalSystemMediaTransportControlsSession session;
        Source source;

        public string Title = "", Artist = "", App = "";
        public bool Playing, HasSession, IsVideo, CanSeek;
        public ImageSource Art;
        public double Position, Duration;
        /// The player's window (for the live video view and "open app") and process (for its own volume).
        public IntPtr Window; public uint Pid;
        /// VLC is playing but its web remote is off: offer to turn it on for full control.
        public bool VlcCanUpgrade => source == Source.VlcKeys;
        public string VlcSetupMessage;

        string lastKey = "";
        bool busy;
        DateTime lastSound = DateTime.MinValue, posStamp = DateTime.Now, holdPlaying = DateTime.MinValue;
        readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(700) };

        public Media(Settings settings = null) { this.settings = settings; }

        public async Task Init()
        {
            try { mgr = await WMC.GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); } catch { mgr = null; }
        }

        /// Smoothly advancing position between polls.
        public double LivePosition => Playing && Duration > 0 ? Math.Min(Duration, Position + (DateTime.Now - posStamp).TotalSeconds) : Position;

        // ================= polling =================
        public async Task Poll()
        {
            if (busy) return;
            busy = true;
            try
            {
                // 1. the best Windows media session: one that is playing, else the current one
                WMC.GlobalSystemMediaTransportControlsSession best = null; bool smtcPlaying = false;
                try
                {
                    foreach (var s in mgr?.GetSessions() ?? (System.Collections.Generic.IReadOnlyList<WMC.GlobalSystemMediaTransportControlsSession>)Array.Empty<WMC.GlobalSystemMediaTransportControlsSession>())
                        if (s.GetPlaybackInfo().PlaybackStatus == WMC.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) { best = s; smtcPlaying = true; break; }
                    best ??= mgr?.GetCurrentSession();
                }
                catch { }

                // 2. VLC (does not report to Windows' media controls)
                var vlc = FindVlc();
                bool vlcPlaying = false; JsonElement? web = null;
                if (vlc != null)
                {
                    web = await VlcStatus();
                    if (web.HasValue) vlcPlaying = Str(web.Value, "state") == "playing";
                    else
                    {
                        if (AppAudio.Peak(vlc.Value.pid) > 0.0005f) lastSound = DateTime.Now;
                        vlcPlaying = (DateTime.Now - lastSound).TotalSeconds < 1.5;
                    }
                }

                if (vlc != null && (vlcPlaying || !smtcPlaying)) await FromVlc(vlc.Value, web, vlcPlaying);
                else if (best != null) await FromSmtc(best);
                else { source = Source.None; HasSession = false; Playing = false; session = null; Window = IntPtr.Zero; Pid = 0; }
            }
            catch { }
            finally { busy = false; }
        }

        async Task FromSmtc(WMC.GlobalSystemMediaTransportControlsSession s)
        {
            source = Source.Smtc; session = s; HasSession = true; FilePath = null; VideoAspect = 0; Fraction = 0;
            var pb = s.GetPlaybackInfo();
            if (DateTime.Now > holdPlaying) Playing = pb.PlaybackStatus == WMC.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            CanSeek = pb.Controls.IsPlaybackPositionEnabled;
            IsVideo = pb.PlaybackType == Windows.Media.MediaPlaybackType.Video;
            var tl = s.GetTimelineProperties();
            Duration = (tl.EndTime - tl.StartTime).TotalSeconds;
            Position = tl.Position.TotalSeconds;
            posStamp = Playing ? tl.LastUpdatedTime.LocalDateTime : DateTime.Now;
            if (posStamp > DateTime.Now || posStamp < DateTime.Now.AddHours(-6)) posStamp = DateTime.Now;
            CanSeek &= Duration > 0;

            var p = await s.TryGetMediaPropertiesAsync();
            if (p == null) return;
            if (p.PlaybackType.HasValue && p.PlaybackType.Value == Windows.Media.MediaPlaybackType.Video) IsVideo = true;
            string key = s.SourceAppUserModelId + "|" + p.Title + "|" + p.Artist;
            if (key == lastKey) return;
            lastKey = key;
            Title = p.Title ?? ""; Artist = p.Artist ?? "";
            App = FriendlyApp(s.SourceAppUserModelId);
            FindWindowFor(s.SourceAppUserModelId, Title);
            Art = null;
            if (p.Thumbnail != null)
            {
                try
                {
                    using var ras = await p.Thumbnail.OpenReadAsync();
                    using var st = ras.AsStreamForRead();
                    var ms = new MemoryStream(); await st.CopyToAsync(ms); ms.Position = 0;
                    Art = Decode(ms);
                }
                catch { Art = null; }
            }
        }

        async Task FromVlc((IntPtr hwnd, uint pid, string title) v, JsonElement? web, bool playing)
        {
            Window = v.hwnd; Pid = v.pid; HasSession = true; App = "VLC";
            if (DateTime.Now > holdPlaying) Playing = playing;
            if (web.HasValue)
            {
                source = Source.VlcWeb; CanSeek = true;
                var j = web.Value;
                Duration = Num(j, "length"); Position = Num(j, "time"); posStamp = DateTime.Now;
                // "time" is whole seconds only; "position" (0–1) is precise, so use it for smooth progress and video sync
                Fraction = Num(j, "position");
                if (Fraction > 0 && Duration > 0) Position = Fraction * Duration;
                string title = null, artist = null; IsVideo = false; VideoAspect = 0;
                if (j.TryGetProperty("information", out var info) && info.TryGetProperty("category", out var cat))
                {
                    if (cat.TryGetProperty("meta", out var meta))
                    {
                        title = Str(meta, "title") ?? Str(meta, "filename"); artist = Str(meta, "artist");
                    }
                    foreach (var c in cat.EnumerateObject())
                        if (c.Value.ValueKind == JsonValueKind.Object && Str(c.Value, "Type") == "Video")
                        {
                            IsVideo = true;
                            var res = Str(c.Value, "Video_resolution") ?? Str(c.Value, "Buffer_dimensions");
                            var wh = res?.Split('x');
                            if (wh != null && wh.Length == 2 && double.TryParse(wh[0], out var vw) && double.TryParse(wh[1], out var vh) && vw > 0 && vh > 0) VideoAspect = vw / vh;
                        }
                }
                title = Clean(title ?? v.title);
                string key = "vlcweb|" + title;
                if (key != lastKey)
                {
                    lastKey = key; Title = title; Artist = artist ?? (IsVideo ? "Video" : "Local file"); Art = null;
                    FilePath = await VlcCurrentFile();
                    try
                    {
                        var bytes = await http.SendAsync(Req("/art"));
                        if (bytes.IsSuccessStatusCode) { var ms = new MemoryStream(await bytes.Content.ReadAsByteArrayAsync()); Art = Decode(ms); }
                    }
                    catch { }
                }
            }
            else
            {
                source = Source.VlcKeys; CanSeek = false; Duration = 0; Position = 0; VideoAspect = 0; FilePath = null; Fraction = 0;
                string t = v.title;
                IsVideo = new[] { ".mkv", ".mp4", ".avi", ".mov", ".webm", ".wmv", ".m4v", ".flv", ".ts", ".mpg", ".mpeg", ".3gp" }
                          .Any(x => t.EndsWith(x, StringComparison.OrdinalIgnoreCase));
                string key = "vlc|" + t;
                if (key != lastKey) { lastKey = key; Title = Clean(t); Artist = IsVideo ? "Video" : "Local file"; Art = null; }
            }
        }

        static string Clean(string t)
        {
            if (string.IsNullOrEmpty(t)) return "";
            string ext = Path.GetExtension(t);
            return ext.Length > 1 && ext.Length <= 5 && !ext.Contains(' ') ? Path.GetFileNameWithoutExtension(t) : t;
        }

        static (IntPtr hwnd, uint pid, string title)? FindVlc()
        {
            foreach (var w in WindowTracker.List())
            {
                if (!w.Path.EndsWith("vlc.exe", StringComparison.OrdinalIgnoreCase)) continue;
                int i = w.Title.LastIndexOf(" - VLC media player", StringComparison.Ordinal);
                if (i <= 0) continue;
                Native.GetWindowThreadProcessId(w.Hwnd, out uint pid);
                return (w.Hwnd, pid, w.Title.Substring(0, i));
            }
            return null;
        }

        void FindWindowFor(string aumid, string title)
        {
            Window = IntPtr.Zero; Pid = 0;
            string exe = (aumid ?? "").Split('!')[0];
            var wins = WindowTracker.List();
            var match = wins.Where(w => Path.GetFileName(w.Path).Equals(exe, StringComparison.OrdinalIgnoreCase)
                                     || (exe.Length > 3 && w.Path.IndexOf(Path.GetFileNameWithoutExtension(exe).Split('.')[0], StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            var w0 = match.FirstOrDefault(w => !string.IsNullOrEmpty(title) && w.Title.IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0) ?? match.FirstOrDefault();
            if (w0 == null) return;
            Window = w0.Hwnd;
            Native.GetWindowThreadProcessId(w0.Hwnd, out uint pid); Pid = pid;
        }

        static BitmapImage Decode(MemoryStream ms)
        {
            var bi = new BitmapImage();
            bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 240; bi.StreamSource = ms; bi.EndInit(); bi.Freeze();
            return bi;
        }

        static string FriendlyApp(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            string s = id.ToLowerInvariant();
            if (s.Contains("spotify")) return "Spotify";
            if (s.Contains("msedge")) return "Edge";
            if (s.Contains("chrome")) return "Chrome";
            if (s.Contains("firefox")) return "Firefox";
            if (s.Contains("vlc")) return "VLC";
            if (s.Contains("zune") || s.Contains("media")) return "Media Player";
            var name = Path.GetFileNameWithoutExtension(id.Split('!')[0]);
            return name.Length > 18 ? name.Substring(0, 18) : name;
        }

        // ================= controls =================
        public void Toggle()
        {
            Playing = !Playing; holdPlaying = DateTime.Now.AddSeconds(1.2); // show the new state at once
            if (Playing) posStamp = DateTime.Now; else Position = LivePosition;
            switch (source)
            {
                case Source.Smtc: Smtc(s => s.TryTogglePlayPauseAsync()); break;
                case Source.VlcWeb: _ = VlcCmd("pl_pause"); break;
                case Source.VlcKeys: VlcKey(0x20); break;                       // Space
            }
        }

        public void Next()
        {
            switch (source)
            {
                case Source.Smtc: Smtc(s => s.TrySkipNextAsync()); break;
                case Source.VlcWeb: _ = VlcCmd("pl_next"); break;
                case Source.VlcKeys: VlcKey(0x4E); break;                       // N
            }
            lastKey = "";
        }

        public void Prev()
        {
            switch (source)
            {
                case Source.Smtc: Smtc(s => s.TrySkipPreviousAsync()); break;
                case Source.VlcWeb: _ = VlcCmd("pl_previous"); break;
                case Source.VlcKeys: VlcKey(0x50); break;                       // P
            }
            lastKey = "";
        }

        /// Jump forwards or back by a number of seconds.
        public void Skip(int seconds)
        {
            if (source == Source.VlcKeys) { VlcKey(seconds > 0 ? (byte)0x27 : (byte)0x25, alt: true); return; } // Alt+Right/Left = 10 s
            SeekTo(LivePosition + seconds);
        }

        public void SeekTo(double seconds)
        {
            if (!CanSeek) return;
            seconds = Math.Max(0, Duration > 0 ? Math.Min(Duration - 1, seconds) : seconds);
            Position = seconds; posStamp = DateTime.Now;
            switch (source)
            {
                case Source.Smtc: Smtc(s => s.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(seconds).Ticks)); break;
                case Source.VlcWeb: _ = VlcCmd("seek&val=" + (int)seconds); break;
            }
        }

        public double? AppVolume => Pid != 0 ? AppAudio.GetVolume(Pid) : null;
        public void SetAppVolume(double v) { if (Pid != 0) AppAudio.SetVolume(Pid, v); }

        /// Width ÷ height of the video picture, when the player tells us (0 = unknown).
        public double VideoAspect;
        /// The file being played, when the player tells us (VLC's web remote does).
        public string FilePath;
        /// Exact playback point as a fraction of the file (0–1), from the player; 0 when unknown.
        public double Fraction;
        /// Seconds since the position was last read from the player.
        public double SinceRead => (DateTime.Now - posStamp).TotalSeconds;

        public void OpenApp() { if (Window != IntPtr.Zero) Native.BringToFront(Window); }

        async void Smtc(Func<WMC.GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> call)
        {
            try { if (session != null) await call(session); } catch { }
            lastKey = "";
        }

        /// Focus VLC for a moment, press its own shortcut, and give focus back.
        void VlcKey(byte vk, bool alt = false)
        {
            if (Window == IntPtr.Zero) return;
            var prev = Native.GetForegroundWindow();
            Native.BringToFront(Window);
            if (alt) Native.keybd_event(0x12, 0, 0, UIntPtr.Zero);
            uint ext = vk >= 0x21 && vk <= 0x28 ? 1u : 0u;
            Native.keybd_event(vk, 0, ext, UIntPtr.Zero);
            Native.keybd_event(vk, 0, ext | 2, UIntPtr.Zero);
            if (alt) Native.keybd_event(0x12, 0, 2, UIntPtr.Zero);
            if (prev != IntPtr.Zero && prev != Window)
            {
                var keep = prev;
                _ = Task.Delay(120).ContinueWith(_ => Native.SetForegroundWindow(keep));
            }
        }

        // ================= VLC web remote =================
        HttpRequestMessage Req(string path)
        {
            var r = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{settings?.VlcPort ?? 8089}{path}");
            r.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + settings?.VlcPassword)));
            return r;
        }

        async Task<JsonElement?> VlcStatus()
        {
            if (string.IsNullOrEmpty(settings?.VlcPassword)) return null;
            try
            {
                var res = await http.SendAsync(Req("/requests/status.json"));
                if (!res.IsSuccessStatusCode) return null;
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                return doc.RootElement.Clone();
            }
            catch { return null; }
        }

        /// The file VLC is playing, from its playlist.
        async Task<string> VlcCurrentFile()
        {
            try
            {
                var res = await http.SendAsync(Req("/requests/playlist.json"));
                if (!res.IsSuccessStatusCode) return null;
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                var uri = FindCurrent(doc.RootElement);
                if (uri == null || !uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return null;
                var path = new Uri(uri).LocalPath;
                return File.Exists(path) ? path : null;
            }
            catch { return null; }
        }

        static string FindCurrent(JsonElement e)
        {
            if (e.ValueKind != JsonValueKind.Object) return null;
            if (e.TryGetProperty("current", out _) && Str(e, "uri") is string u) return u;
            if (e.TryGetProperty("children", out var kids) && kids.ValueKind == JsonValueKind.Array)
                foreach (var k in kids.EnumerateArray()) { var r = FindCurrent(k); if (r != null) return r; }
            return null;
        }

        async Task VlcCmd(string cmd)
        {
            try { await http.SendAsync(Req("/requests/status.json?command=" + cmd)); } catch { }
            lastKey = lastKey.StartsWith("vlcweb") && (cmd == "pl_next" || cmd == "pl_previous") ? "" : lastKey;
        }

        static string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        static double Num(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

        /// Turn on VLC's built-in web remote, reachable only from this PC and protected by a random password.
        /// Takes effect the next time VLC starts.
        public bool EnableVlcRemote()
        {
            try
            {
                string rc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "vlc", "vlcrc");
                if (string.IsNullOrEmpty(settings.VlcPassword))
                {
                    var bytes = new byte[12]; System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
                    settings.VlcPassword = Convert.ToBase64String(bytes).Replace('+', 'x').Replace('/', 'y').TrimEnd('=');
                    settings.Save();
                }
                var lines = File.Exists(rc) ? File.ReadAllLines(rc).ToList() : new System.Collections.Generic.List<string>();
                Set(lines, "core", "extraintf", "http");
                Set(lines, "core", "http-host", "127.0.0.1");
                Set(lines, "core", "http-port", settings.VlcPort.ToString());
                Set(lines, "lua", "http-password", settings.VlcPassword);
                Directory.CreateDirectory(Path.GetDirectoryName(rc));
                if (File.Exists(rc)) File.Copy(rc, rc + ".island-backup", true);
                File.WriteAllLines(rc, lines, new UTF8Encoding(false));
                VlcSetupMessage = "Done. Close VLC and open your file again to get the full controls.";
                return true;
            }
            catch (Exception ex) { VlcSetupMessage = "Couldn't change VLC's settings: " + ex.Message; return false; }
        }

        /// Set `key=value` inside `[section]` of vlcrc, replacing an existing (or commented-out) line.
        static void Set(System.Collections.Generic.List<string> lines, string section, string key, string value)
        {
            int idx = lines.FindIndex(l => l.StartsWith(key + "=") || l.StartsWith("#" + key + "="));
            if (idx >= 0) { lines[idx] = key + "=" + value; return; }
            int sec = lines.FindIndex(l => l.StartsWith("[" + section + "]"));
            if (sec < 0) { lines.Add(""); lines.Add("[" + section + "]"); lines.Add(key + "=" + value); return; }
            lines.Insert(sec + 1, key + "=" + value);
        }
    }
}
