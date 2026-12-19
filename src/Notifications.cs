using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Microsoft.Win32;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Island
{
    /// One button on a notification (toast schema &lt;action&gt;).
    internal class ToastAction
    {
        public string Content, Arguments, Type = "foreground", Placement, InputId, Style; public ImageSource Icon;
        public bool InMenu => Placement == "contextMenu";
    }

    /// A text box or choice list on a notification (toast schema &lt;input&gt;).
    internal class ToastInput
    {
        public string Id, Type = "text", Placeholder, Title, Default; public List<(string id, string content)> Choices = new List<(string, string)>();
    }

    /// Everything a Windows notification carries, as the app sent it.
    internal class Toast
    {
        public uint Id; public string App, Aumid; public DateTime When;
        public string Title, Body, Attribution, Header;
        public string Launch, LaunchType = "foreground", Scenario, Duration;
        public ImageSource AppIcon, Logo, Hero, Inline; public bool LogoCircle;
        public List<ToastAction> Actions = new List<ToastAction>();
        public List<ToastInput> Inputs = new List<ToastInput>();
        public (string title, double value, string valueText, string status)? Progress;
        /// Stays until dismissed (reminders, alarms, calls) or shows longer (duration="long").
        public bool Sticky => Scenario == "reminder" || Scenario == "alarm" || Scenario == "incomingCall" || Scenario == "urgent";
        public int Seconds => Sticky ? 0 : Duration == "long" ? 25 : 7;
    }

    /// Windows notifications, handled the way Windows' own notification centre does:
    ///  - reads them with the notification listener (needs the user's OK once),
    ///  - reads the full content (link, pictures, buttons, reply boxes) from Windows' notification store,
    ///  - clicking one, or one of its buttons, activates the app the way Windows does:
    ///    a link opens, a desktop app gets its toast activator called (Chrome opens the exact chat or page),
    ///    a Store app is launched with the notification's arguments,
    ///  - dismissing removes it from Windows' notification centre too.
    internal class Notifications
    {
        readonly Settings settings;
        UserNotificationListener listener;
        readonly Dictionary<uint, Toast> current = new Dictionary<uint, Toast>();
        bool primed, busy;
        readonly Dictionary<string, ImageSource> appIcons = new Dictionary<string, ImageSource>();
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        public event Action<Toast> Arrived;
        public event Action Changed;

        const string SettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
        static string Store => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");

        public Notifications(Settings settings) { this.settings = settings; }

        /// Notifications in Windows' notification centre, newest first.
        public List<Toast> All => current.Values.OrderByDescending(t => t.When).ToList();

        public async Task<bool> Init()
        {
            try
            {
                listener = UserNotificationListener.Current;
                var status = listener.GetAccessStatus();
                if (status != UserNotificationListenerAccessStatus.Allowed) status = await listener.RequestAccessAsync();
                bool ok = status == UserNotificationListenerAccessStatus.Allowed;
                // quiet Windows' own banner for every app it knows up front, not only after that app's first
                // notification (which used to show twice: Windows' banner and the island's)
                if (ok && settings.IslandToasts)
                    try { using var k = Registry.CurrentUser.OpenSubKey(SettingsKey); foreach (var a in k?.GetSubKeyNames() ?? Array.Empty<string>()) QuietWindowsBanner(a); } catch { }
                return ok;
            }
            catch { listener = null; return false; }
        }

        DateTime lastStamp, lastFull;
        public async Task Poll()
        {
            if (listener == null || busy) return;
            // Asking Windows for every notification is the costly part. Windows writes its notification database
            // whenever one arrives or goes, so only ask when that changed (and every 15 s anyway, to be safe).
            DateTime stamp = DateTime.MinValue;
            try { stamp = new[] { Store, Store + "-wal" }.Where(File.Exists).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty().Max(); } catch { }
            if (primed && stamp != DateTime.MinValue && stamp == lastStamp && (DateTime.UtcNow - lastFull).TotalSeconds < 15 && clearing.Count == 0) return;
            lastStamp = stamp; lastFull = DateTime.UtcNow;
            busy = true;
            try
            {
                var list = await listener.GetNotificationsAsync(NotificationKinds.Toast);
                var ids = new HashSet<uint>(list.Select(n => n.Id));
                bool changed = false;
                foreach (var gone in current.Keys.Where(k => !ids.Contains(k)).ToList()) { current.Remove(gone); changed = true; }
                lock (clearing) clearing.IntersectWith(ids);                       // forget ids Windows has finished removing
                var fresh = list.Where(n => !current.ContainsKey(n.Id) && !IsClearing(n.Id)).OrderBy(n => n.CreationTime).ToList();
                if (fresh.Count > 0)
                {
                    var payloads = ReadPayloads(fresh.Select(n => n.Id));
                    foreach (var n in fresh)
                    {
                        string aumid = null;
                        try { aumid = n.AppInfo?.AppUserModelId; } catch { }
                        if (settings.IslandToasts && aumid != null) QuietWindowsBanner(aumid);
                        var t = await Make(n, aumid, payloads.TryGetValue(n.Id, out var p) ? p : null);
                        current[n.Id] = t; changed = true;
                        if (primed && (DateTimeOffset.Now - n.CreationTime).TotalSeconds < 60 && !settings.MutedApps.Contains(aumid ?? "")) Arrived?.Invoke(t);
                    }
                }
                primed = true;
                if (changed) Changed?.Invoke();
            }
            catch { }
            finally { busy = false; }
        }

        // ---------- reading ----------
        static Dictionary<uint, string> ReadPayloads(IEnumerable<uint> ids)
        {
            var map = new Dictionary<uint, string>();
            try
            {
                using var con = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + Store + ";Mode=ReadOnly");
                con.Open();
                using var c = con.CreateCommand();
                c.CommandText = "select Id, cast(Payload as text) from Notification where Type = 'toast' and Id in (" + string.Join(",", ids.Select(i => i.ToString())) + ")";
                using var r = c.ExecuteReader();
                while (r.Read()) if (!r.IsDBNull(1)) map[(uint)r.GetInt64(0)] = r.GetString(1);
            }
            catch { }
            return map;
        }

        async Task<Toast> Make(UserNotification n, string aumid, string payload)
        {
            var t = new Toast { Id = n.Id, Aumid = aumid, When = n.CreationTime.LocalDateTime };
            try { t.App = n.AppInfo.DisplayInfo.DisplayName; } catch { t.App = "Notification"; }
            t.AppIcon = await AppIcon(n, aumid);
            XElement toast = null;
            if (payload != null) try { toast = XElement.Parse(payload); } catch { }
            if (toast != null) await Task.Run(() => Parse(t, toast));   // pictures may need loading: off the UI thread
            else
            {
                try
                {
                    var b = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                    var texts = b?.GetTextElements().Select(x => x.Text).Where(x => !string.IsNullOrWhiteSpace(x)).ToList() ?? new List<string>();
                    t.Title = texts.FirstOrDefault(); t.Body = string.Join("\n", texts.Skip(1));
                }
                catch { }
            }
            if (string.IsNullOrWhiteSpace(t.Title)) t.Title = t.App;
            return t;
        }

        void Parse(Toast t, XElement toast)
        {
            t.Launch = (string)toast.Attribute("launch");
            t.LaunchType = ((string)toast.Attribute("activationType") ?? "foreground").ToLowerInvariant();
            t.Scenario = (string)toast.Attribute("scenario");
            t.Duration = (string)toast.Attribute("duration");
            if (DateTime.TryParse((string)toast.Attribute("displayTimestamp") ?? (string)toast.Attribute("displayTimeStamp"), out var ts)) t.When = ts.ToLocalTime();
            t.Header = (string)toast.Element("header")?.Attribute("title");
            var binding = toast.Element("visual")?.Elements("binding").FirstOrDefault(b => ((string)b.Attribute("template") ?? "").StartsWith("ToastGeneric", StringComparison.OrdinalIgnoreCase))
                          ?? toast.Element("visual")?.Elements("binding").FirstOrDefault();
            string baseUri = (string)binding?.Attribute("baseUri");
            if (binding != null)
            {
                var texts = new List<string>();
                foreach (var e in binding.Descendants("text"))
                {
                    if ((string)e.Attribute("placement") == "attribution") t.Attribution = e.Value;
                    else if (!string.IsNullOrWhiteSpace(e.Value)) texts.Add(e.Value.Trim());
                }
                t.Title = texts.FirstOrDefault(); t.Body = string.Join("\n", texts.Skip(1));
                foreach (var img in binding.Elements("image"))
                {
                    var src = Image((string)img.Attribute("src"), baseUri, t.Aumid);
                    if (src == null) continue;
                    switch ((string)img.Attribute("placement"))
                    {
                        case "appLogoOverride": t.Logo = src; t.LogoCircle = (string)img.Attribute("hint-crop") == "circle"; break;
                        case "hero": t.Hero = src; break;
                        default: if (t.Inline == null) t.Inline = src; break;
                    }
                }
                var pr = binding.Element("progress");
                if (pr != null)
                {
                    double.TryParse((string)pr.Attribute("value"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v);
                    t.Progress = ((string)pr.Attribute("title"), (string)pr.Attribute("value") == "indeterminate" ? -1 : v, (string)pr.Attribute("valueStringOverride"), (string)pr.Attribute("status"));
                }
            }
            var actions = toast.Element("actions");
            if (actions != null)
            {
                foreach (var i in actions.Elements("input"))
                {
                    var inp = new ToastInput { Id = (string)i.Attribute("id"), Type = (string)i.Attribute("type") ?? "text", Placeholder = (string)i.Attribute("placeHolderContent"), Title = (string)i.Attribute("title"), Default = (string)i.Attribute("defaultInput") };
                    foreach (var s in i.Elements("selection")) inp.Choices.Add(((string)s.Attribute("id"), (string)s.Attribute("content")));
                    if (inp.Id != null) t.Inputs.Add(inp);
                }
                foreach (var a in actions.Elements("action"))
                {
                    var act = new ToastAction
                    {
                        Content = (string)a.Attribute("content") ?? "", Arguments = (string)a.Attribute("arguments") ?? "",
                        Type = ((string)a.Attribute("activationType") ?? "foreground").ToLowerInvariant(), Placement = (string)a.Attribute("placement"),
                        InputId = (string)a.Attribute("hint-inputId"), Style = (string)a.Attribute("hint-buttonStyle"),
                    };
                    var icon = (string)a.Attribute("imageUri");
                    if (icon != null) act.Icon = Image(icon, baseUri, t.Aumid);
                    // "system" actions (snooze / dismiss) are handled by us directly
                    if (act.Type == "system") act.Type = act.Arguments == "snooze" ? "snooze" : "dismiss";
                    t.Actions.Add(act);
                }
            }
        }

        /// Load a notification picture: a file on disk, a web address, or a file inside the app's package.
        ImageSource Image(string src, string baseUri, string aumid)
        {
            if (string.IsNullOrWhiteSpace(src)) return null;
            try
            {
                if (!Uri.TryCreate(src, UriKind.Absolute, out var u) && baseUri != null) Uri.TryCreate(new Uri(baseUri), src, out u);
                if (u == null && File.Exists(src)) u = new Uri(src);
                if (u == null) return null;
                byte[] bytes = null;
                if (u.IsFile) { if (File.Exists(u.LocalPath)) bytes = File.ReadAllBytes(u.LocalPath); }
                else if (u.Scheme == "http" || u.Scheme == "https") bytes = http.GetByteArrayAsync(u).GetAwaiter().GetResult();
                else if (u.Scheme == "ms-appx" && aumid != null && aumid.Contains('!'))
                {
                    var family = aumid.Substring(0, aumid.IndexOf('!'));
                    var pkg = new Windows.Management.Deployment.PackageManager().FindPackagesForUser("", family).FirstOrDefault();
                    var path = pkg != null ? Path.Combine(pkg.InstalledLocation.Path, u.AbsolutePath.TrimStart('/').Replace('/', '\\')) : null;
                    if (path != null && File.Exists(path)) bytes = File.ReadAllBytes(path);
                }
                if (bytes == null || bytes.Length > 12_000_000) return null;
                var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 480; bi.StreamSource = new MemoryStream(bytes); bi.EndInit(); bi.Freeze();
                return bi;
            }
            catch { return null; }
        }

        async Task<ImageSource> AppIcon(UserNotification n, string aumid)
        {
            string key = aumid ?? "";
            if (appIcons.TryGetValue(key, out var cached)) return cached;
            ImageSource img = null;
            try
            {
                var stream = await n.AppInfo.DisplayInfo.GetLogo(new Windows.Foundation.Size(64, 64)).OpenReadAsync();
                using var s = stream.AsStreamForRead();
                var ms = new MemoryStream(); await s.CopyToAsync(ms); ms.Position = 0;
                var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 64; bi.StreamSource = ms; bi.EndInit(); bi.Freeze();
                img = bi;
            }
            catch { }
            if (img == null && aumid != null) img = Icons.Get("shell:AppsFolder\\" + aumid, 64);   // e.g. Chrome: its icon from the Start menu
            appIcons[key] = img;
            return img;
        }

        // ---------- acting on a notification ----------

        /// Click on the notification itself.
        public void Open(Toast t) => Invoke(t, t.Launch, t.LaunchType, null);

        /// Click on one of its buttons (with whatever the user typed or chose).
        public void Press(Toast t, ToastAction a, Dictionary<string, string> inputs)
        {
            if (a.Type == "dismiss") { Dismiss(t); return; }
            if (a.Type == "snooze") { Dismiss(t); return; }
            Invoke(t, a.Arguments, a.Type, inputs);
        }

        void Invoke(Toast t, string args, string type, Dictionary<string, string> inputs)
        {
            Dismiss(t);   // Windows removes a notification once it has been acted on
            var aumid = t.Aumid; var data = inputs?.Select(kv => new INPUT_DATA { Key = kv.Key, Value = kv.Value }).ToArray() ?? new INPUT_DATA[0];
            AllowSetForegroundWindow(-1);   // let the app bring itself to the front
            Task.Run(() =>
            {
                try
                {
                    if (type == "protocol")
                    {
                        if (Uri.TryCreate(args, UriKind.Absolute, out var u) && !u.IsFile && !u.IsUnc)
                            Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
                        return;
                    }
                    if (string.IsNullOrEmpty(aumid)) return;
                    var clsid = Activator(aumid);
                    if (clsid != Guid.Empty)
                    {
                        var cb = (INotificationActivationCallback)System.Activator.CreateInstance(Type.GetTypeFromCLSID(clsid, true));
                        cb.Activate(aumid, args ?? "", data, (uint)data.Length);
                        Marshal.ReleaseComObject(cb);
                        return;
                    }
                    if (aumid.Contains('!'))
                    {
                        var am = (IApplicationActivationManager)new ApplicationActivationManager();
                        am.ActivateApplication(aumid, args ?? "", 0, out _);
                        return;
                    }
                    Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + aumid) { UseShellExecute = true });
                }
                catch
                {
                    try { Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + aumid) { UseShellExecute = true }); } catch { }
                }
            });
        }

        /// Remove it from Windows' notification centre too.
        public void Dismiss(Toast t)
        {
            try { listener?.RemoveNotification(t.Id); } catch { }
            if (current.Remove(t.Id)) Changed?.Invoke();
        }

        /// Clear every notification. ClearNotifications() quietly does nothing for an unpackaged app like this one
        /// (they all came back on the next poll), so remove them one by one, the way a single clear does.
        public void ClearAll()
        {
            var ids = current.Keys.ToList();
            lock (clearing) clearing.UnionWith(ids);                               // so a poll mid-way doesn't bring them back
            current.Clear(); Changed?.Invoke();
            if (listener == null) return;
            Task.Run(() =>
            {
                foreach (var id in ids) { try { listener.RemoveNotification(id); } catch { } }
                try { listener.ClearNotifications(); } catch { }
            });
        }

        readonly HashSet<uint> clearing = new HashSet<uint>();
        bool IsClearing(uint id) { lock (clearing) return clearing.Contains(id); }

        /// Stop showing this app's notifications in the island (they still reach Windows' notification centre).
        public void Mute(Toast t)
        {
            if (string.IsNullOrEmpty(t.Aumid) || settings.MutedApps.Contains(t.Aumid)) return;
            settings.MutedApps.Add(t.Aumid); settings.Save();
        }

        /// The COM class an app registered to receive its notification clicks (what Windows calls).
        static readonly Dictionary<string, Guid> activators = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        static Guid Activator(string aumid)
        {
            if (activators.TryGetValue(aumid, out var g)) return g;
            g = Guid.Empty;
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\AppUserModelId\" + aumid);
                if (k?.GetValue("CustomActivator") is string s && Guid.TryParse(s, out var r)) g = r;
            }
            catch { }
            if (g == Guid.Empty) g = ShortcutActivator("shell:AppsFolder\\" + aumid);
            if (g == Guid.Empty)
            {
                foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) })
                {
                    try
                    {
                        foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                            if (string.Equals(ShortcutString(lnk, 5), aumid, StringComparison.OrdinalIgnoreCase)) { g = ShortcutActivator(lnk); if (g != Guid.Empty) break; }
                    }
                    catch { }
                    if (g != Guid.Empty) break;
                }
            }
            activators[aumid] = g;
            return g;
        }

        // System.AppUserModel.* property set: ID = 5, ToastActivatorCLSID = 26
        static readonly Guid AppUserModelProps = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

        static Guid ShortcutActivator(string parsingName)
        {
            var v = Prop(parsingName, 26);
            try { if (v.vt == 72 && v.p != IntPtr.Zero) return Marshal.PtrToStructure<Guid>(v.p); }
            finally { PropVariantClear(ref v); }
            return Guid.Empty;
        }

        static string ShortcutString(string parsingName, uint pid)
        {
            var v = Prop(parsingName, pid);
            try { if (v.vt == 31 && v.p != IntPtr.Zero) return Marshal.PtrToStringUni(v.p); }
            finally { PropVariantClear(ref v); }
            return null;
        }

        static PROPVARIANT Prop(string parsingName, uint pid)
        {
            var v = new PROPVARIANT();
            try
            {
                var iid = typeof(IPropertyStore).GUID;
                if (SHGetPropertyStoreFromParsingName(parsingName, IntPtr.Zero, 0, ref iid, out var store) == 0 && store != null)
                {
                    var key = new PROPERTYKEY { fmtid = AppUserModelProps, pid = pid };
                    store.GetValue(ref key, out v);
                    Marshal.ReleaseComObject(store);
                }
            }
            catch { }
            return v;
        }

        /// Turn off Windows' own pop-up banner for this app (its notifications still go to the notification centre).
        /// We remember which apps we changed so it can be undone.
        void QuietWindowsBanner(string aumid)
        {
            if (settings.QuietedApps.Contains(aumid)) return;
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(SettingsKey + "\\" + aumid);
                if (k.GetValue("ShowBanner") is int v && v == 0) return;      // the user had already turned it off
                k.SetValue("ShowBanner", 0, RegistryValueKind.DWord);
                settings.QuietedApps.Add(aumid); settings.Save();
            }
            catch { }
        }

        /// Give every app its Windows banner back.
        public void RestoreWindowsBanners()
        {
            foreach (var aumid in settings.QuietedApps.ToList())
            {
                try { using var k = Registry.CurrentUser.OpenSubKey(SettingsKey + "\\" + aumid, true); k?.DeleteValue("ShowBanner", false); } catch { }
            }
            settings.QuietedApps.Clear(); settings.Save();
        }

        // ---------- interop ----------
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct INPUT_DATA { [MarshalAs(UnmanagedType.LPWStr)] public string Key; [MarshalAs(UnmanagedType.LPWStr)] public string Value; }

        [ComImport, Guid("53E31837-6600-4A81-9395-75CFFE746F94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface INotificationActivationCallback
        {
            void Activate([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, [MarshalAs(UnmanagedType.LPWStr)] string invokedArgs,
                          [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 3)] INPUT_DATA[] data, uint count);
        }

        [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IApplicationActivationManager
        {
            void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, [MarshalAs(UnmanagedType.LPWStr)] string arguments, int options, out uint processId);
        }
        [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")] class ApplicationActivationManager { }

        [StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmtid; public uint pid; }
        [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort vt, r1, r2, r3; public IntPtr p; public IntPtr p2; }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            void GetCount(out uint c); void GetAt(uint i, out PROPERTYKEY k);
            void GetValue(ref PROPERTYKEY key, out PROPVARIANT v);
            void SetValue(ref PROPERTYKEY key, ref PROPVARIANT v); void Commit();
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bindCtx, int flags, ref Guid iid, out IPropertyStore store);
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    }
}
