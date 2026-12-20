using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Island
{
    /// High-quality app icons with transparency, via the shell's image factory.
    internal static class Icons
    {
        static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        public static ImageSource Get(string parsingName, int px = 96)
        {
            if (string.IsNullOrEmpty(parsingName)) return null;
            if (cache.TryGetValue(parsingName, out var img)) return img;
            img = Load(parsingName, px);
            cache[parsingName] = img;
            return img;
        }

        /// flags: 0x4 icon only, 0x8 thumbnail only, 0 thumbnail or icon.
        public static ImageSource Load(string name, int px, int flags = 0x4)
        {
            IntPtr hbm = IntPtr.Zero;
            try
            {
                Native.SHCreateItemFromParsingName(name, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var f);
                if (f.GetImage(new NativeSize { cx = px, cy = px }, flags, out hbm) != 0 || hbm == IntPtr.Zero) return null;
                Native.GetObject(hbm, Marshal.SizeOf<Native.BITMAP>(), out var bm);
                int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
                var bi = new Native.BITMAPINFOHEADER { biSize = Marshal.SizeOf<Native.BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
                var bits = new byte[w * h * 4];
                IntPtr dc = Native.GetDC(IntPtr.Zero);
                Native.GetDIBits(dc, hbm, 0, (uint)h, bits, ref bi, 0);
                Native.ReleaseDC(IntPtr.Zero, dc);
                bool anyAlpha = false;
                for (int i = 3; i < bits.Length; i += 4) if (bits[i] != 0) { anyAlpha = true; break; }
                if (!anyAlpha) for (int i = 3; i < bits.Length; i += 4) bits[i] = 255;
                var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, bits, w * 4);
                src.Freeze();
                return src;
            }
            catch { return null; }
            finally { if (hbm != IntPtr.Zero) Native.DeleteObject(hbm); }
        }
    }

    internal class AppWindow { public IntPtr Hwnd; public string Path; public string Title; }

    /// Finds the top-level windows that would appear on a taskbar.
    internal static class WindowTracker
    {
        static readonly HashSet<string> skipClasses = new HashSet<string> { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow" };

        public static List<AppWindow> List()
        {
            var result = new List<AppWindow>();
            uint self = (uint)Environment.ProcessId;
            Native.EnumWindows((h, l) =>
            {
                if (!Native.IsWindowVisible(h)) return true;
                long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64();
                bool owned = Native.GetWindow(h, 4) != IntPtr.Zero;
                if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
                if (owned && (ex & Native.WS_EX_APPWINDOW) == 0) return true;
                if ((ex & Native.WS_EX_NOACTIVATE) != 0 && (ex & Native.WS_EX_APPWINDOW) == 0) return true;
                if (Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
                int len = Native.GetWindowTextLength(h);
                if (len == 0) return true;
                var cls = new StringBuilder(256); Native.GetClassName(h, cls, 256);
                if (skipClasses.Contains(cls.ToString())) return true;
                Native.GetWindowThreadProcessId(h, out uint pid);
                var title = new StringBuilder(len + 1); Native.GetWindowText(h, title, len + 1);
                if (pid == self)
                {
                    // our Files windows sit with File Explorer in the dock
                    if (title.ToString().EndsWith(" - Files")) result.Add(new AppWindow { Hwnd = h, Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), Title = title.ToString() });
                    return true;
                }
                string path = ProcessPath(pid);
                if (path != null && path.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                {
                    string inner = null;
                    Native.EnumChildWindows(h, (c, ll) =>
                    {
                        Native.GetWindowThreadProcessId(c, out uint cp);
                        if (cp != pid) { inner = ProcessPath(cp); return false; }
                        return true;
                    }, IntPtr.Zero);
                    if (inner != null) path = inner;
                }
                result.Add(new AppWindow { Hwnd = h, Path = path ?? "", Title = title.ToString() });
                return true;
            }, IntPtr.Zero);
            return result;
        }

        static readonly Dictionary<uint, string> pathCache = new Dictionary<uint, string>();
        public static string ProcessPath(uint pid)
        {
            if (pathCache.TryGetValue(pid, out var p)) return p;
            IntPtr h = Native.OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024); int size = sb.Capacity;
                p = Native.QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { Native.CloseHandle(h); }
            if (pathCache.Count > 500) pathCache.Clear();
            pathCache[pid] = p;
            return p;
        }
    }

    /// CPU, memory, disk and network figures, sampled once a second.
    internal class Stats
    {
        long lastIdle, lastTotal, lastRx, lastTx; DateTime lastNet = DateTime.MinValue, lastDisk = DateTime.MinValue, nicsAt;
        NetworkInterface[] nics;
        public double Cpu, MemUsedGb, MemTotalGb, MemFrac, DiskFrac, DownBps, UpBps;

        public void Sample()
        {
            if (Native.GetSystemTimes(out long idle, out long kernel, out long user))
            {
                long total = kernel + user;
                long dt = total - lastTotal, di = idle - lastIdle;
                if (lastTotal != 0 && dt > 0) Cpu = Math.Max(0, Math.Min(1, 1.0 - (double)di / dt));
                lastIdle = idle; lastTotal = total;
            }
            var m = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
            if (Native.GlobalMemoryStatusEx(ref m))
            {
                MemTotalGb = m.ullTotalPhys / 1073741824.0;
                MemUsedGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
                MemFrac = MemUsedGb / MemTotalGb;
            }
            // disk space barely moves: every 10 s is plenty
            if ((DateTime.UtcNow - lastDisk).TotalSeconds >= 10)
            {
                lastDisk = DateTime.UtcNow;
                try { var d = new DriveInfo("C"); DiskFrac = 1.0 - (double)d.AvailableFreeSpace / d.TotalSize; } catch { }
            }
            try
            {
                // listing the network adapters is the slow part (~50 ms); the list rarely changes, so refresh it every 15 s
                if (nics == null || (DateTime.UtcNow - nicsAt).TotalSeconds >= 15)
                {
                    nicsAt = DateTime.UtcNow;
                    nics = NetworkInterface.GetAllNetworkInterfaces().Where(ni => ni.OperationalStatus == OperationalStatus.Up && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback).ToArray();
                }
                long rx = 0, tx = 0;
                foreach (var ni in nics)
                {
                    try { var s = ni.GetIPv4Statistics(); rx += s.BytesReceived; tx += s.BytesSent; } catch { }
                }
                var now = DateTime.UtcNow;
                if (lastNet != DateTime.MinValue)
                {
                    double sec = (now - lastNet).TotalSeconds;
                    if (sec > 0) { DownBps = Math.Max(0, (rx - lastRx) / sec); UpBps = Math.Max(0, (tx - lastTx) / sec); }
                }
                lastRx = rx; lastTx = tx; lastNet = now;
            }
            catch { }
        }

        public static string Rate(double bps)
        {
            if (bps >= 1048576) return (bps / 1048576).ToString("0.0") + " MB/s";
            if (bps >= 1024) return (bps / 1024).ToString("0") + " KB/s";
            return bps.ToString("0") + " B/s";
        }
    }

    internal static class Power
    {
        public static bool OnAc, Charging, HasBattery; public static int Percent = 100; public static int SecondsLeft = -1;
        public static void Sample()
        {
            if (!Native.GetSystemPowerStatus(out var s)) return;
            OnAc = s.ACLineStatus == 1;
            HasBattery = s.BatteryFlag != 128 && s.BatteryFlag != 255;
            Percent = s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : 100;
            Charging = OnAc && (s.BatteryFlag & 8) != 0;
            SecondsLeft = s.BatteryLifeTime;
        }
    }

    /// Current connection for the status icons: Wi-Fi with signal strength, Ethernet, or none.
    internal static class Net
    {
        public static (bool wifi, bool wired, bool internet, int bars) Status()
        {
            try
            {
                var p = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
                if (p == null) return (false, false, false, 0);
                bool internet = p.GetNetworkConnectivityLevel() == Windows.Networking.Connectivity.NetworkConnectivityLevel.InternetAccess;
                if (p.IsWlanConnectionProfile)
                {
                    int raw = p.GetSignalBars() ?? 5;              // 0-5
                    int bars = raw >= 4 ? 3 : raw >= 2 ? 2 : 1;      // 3 arcs
                    return (true, false, internet, bars);
                }
                return (false, true, internet, 0);
            }
            catch { return (false, false, false, 0); }
        }
    }

    /// Per-app audio: whether an app is actually making sound right now, and its own volume.
    internal static class AppAudio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator { int EnumAudioEndpoints(int f, int m, out IntPtr d); int GetDefaultAudioEndpoint(int f, int r, out IMMDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice { int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2
        {
            int GetAudioSessionControl(IntPtr g, int f, out IntPtr c);
            int GetSimpleAudioVolume(IntPtr g, int f, out IntPtr v);
            int GetSessionEnumerator(out IAudioSessionEnumerator e);
        }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator { int GetCount(out int n); int GetSession(int i, out IAudioSessionControl2 s); }
        [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2
        {
            int GetState(out int s); int GetDisplayName(out IntPtr n); int SetDisplayName(string n, ref Guid g);
            int GetIconPath(out IntPtr p); int SetIconPath(string p, ref Guid g); int GetGroupingParam(out Guid g); int SetGroupingParam(ref Guid g, ref Guid c);
            int RegisterAudioSessionNotification(IntPtr n); int UnregisterAudioSessionNotification(IntPtr n);
            int GetSessionIdentifier(out IntPtr s); int GetSessionInstanceIdentifier(out IntPtr s); int GetProcessId(out uint pid);
        }
        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation { int GetPeakValue(out float p); }
        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISimpleAudioVolume
        {
            int SetMasterVolume(float v, ref Guid g); int GetMasterVolume(out float v);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid g); int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
        }

        static IEnumerable<IAudioSessionControl2> Sessions(uint pid)
        {
            var list = new List<IAudioSessionControl2>();
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                if (en.GetDefaultAudioEndpoint(0, 1, out var dev) != 0) return list;
                var iid = typeof(IAudioSessionManager2).GUID;
                dev.Activate(ref iid, 23, IntPtr.Zero, out object o);
                ((IAudioSessionManager2)o).GetSessionEnumerator(out var se);
                se.GetCount(out int n);
                for (int i = 0; i < n; i++)
                {
                    se.GetSession(i, out var s);
                    s.GetProcessId(out uint p);
                    if (p == pid) list.Add(s);
                }
            }
            catch { }
            return list;
        }

        /// Loudest level the app is playing right now (0 = silent or paused).
        public static float Peak(uint pid)
        {
            float best = 0;
            foreach (var s in Sessions(pid)) try { ((IAudioMeterInformation)s).GetPeakValue(out float p); best = Math.Max(best, p); } catch { }
            return best;
        }

        public static double? GetVolume(uint pid)
        {
            foreach (var s in Sessions(pid)) try { ((ISimpleAudioVolume)s).GetMasterVolume(out float v); return v; } catch { }
            return null;
        }

        public static void SetVolume(uint pid, double v)
        {
            var g = Guid.Empty;
            foreach (var s in Sessions(pid)) try { ((ISimpleAudioVolume)s).SetMasterVolume((float)Math.Max(0, Math.Min(1, v)), ref g); } catch { }
        }
    }

    /// Master volume through Windows Core Audio.
    internal static class Audio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int mask, out IntPtr devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr n);
            int UnregisterControlChangeNotify(IntPtr n);
            int GetChannelCount(out uint c);
            int SetMasterVolumeLevel(float db, ref Guid ctx);
            int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            int GetMasterVolumeLevel(out float db);
            int GetMasterVolumeLevelScalar(out float level);
            int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
            int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
            int GetChannelVolumeLevel(uint ch, out float db);
            int GetChannelVolumeLevelScalar(uint ch, out float level);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        // Creating the device enumerator and endpoint costs a few ms; the volume is read 5 times a second,
        // so keep the endpoint and only look it up again every few seconds (in case the output device changed).
        static IAudioEndpointVolume cached; static DateTime cachedAt;
        static IAudioEndpointVolume Endpoint()
        {
            if (cached != null && (DateTime.UtcNow - cachedAt).TotalSeconds < 3) return cached;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                if (en.GetDefaultAudioEndpoint(0, 1, out var dev) != 0) return cached = null;
                var iid = typeof(IAudioEndpointVolume).GUID;
                dev.Activate(ref iid, 23, IntPtr.Zero, out object o);
                cachedAt = DateTime.UtcNow;
                return cached = o as IAudioEndpointVolume;
            }
            catch { return cached = null; }
        }

        public static double Volume
        {
            get { var e = Endpoint(); if (e == null) return 0; e.GetMasterVolumeLevelScalar(out float v); return v; }
            set { var e = Endpoint(); if (e == null) return; var g = Guid.Empty; e.SetMasterVolumeLevelScalar((float)Math.Max(0, Math.Min(1, value)), ref g); }
        }

        public static bool Muted
        {
            get { var e = Endpoint(); if (e == null) return false; e.GetMute(out bool m); return m; }
            set { var e = Endpoint(); if (e == null) return; var g = Guid.Empty; e.SetMute(value, ref g); }
        }
    }

    /// Built-in display brightness through WMI (laptop panels).
    internal static class Brightness
    {
        public static int Get()
        {
            try
            {
                using var s = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
                foreach (ManagementObject o in s.Get()) return Convert.ToInt32(o["CurrentBrightness"]);
            }
            catch { }
            return -1;
        }

        public static void Set(int percent)
        {
            Task.Run(() =>
            {
                try
                {
                    using var s = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
                    foreach (ManagementObject o in s.Get()) o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)Math.Max(0, Math.Min(100, percent)) });
                }
                catch { }
            });
        }
    }

    /// Wi-Fi and Bluetooth on/off through Windows' radio API.
    internal static class Radios
    {
        static IReadOnlyList<Windows.Devices.Radios.Radio> radios;

        public static async Task Load()
        {
            try
            {
                await Windows.Devices.Radios.Radio.RequestAccessAsync();
                radios = await Windows.Devices.Radios.Radio.GetRadiosAsync();
            }
            catch { radios = null; }
        }

        static Windows.Devices.Radios.Radio Find(Windows.Devices.Radios.RadioKind k) => radios?.FirstOrDefault(r => r.Kind == k);

        public static bool? IsOn(Windows.Devices.Radios.RadioKind k)
        {
            var r = Find(k);
            if (r == null) return null;
            return r.State == Windows.Devices.Radios.RadioState.On;
        }

        public static async Task Set(Windows.Devices.Radios.RadioKind k, bool on)
        {
            var r = Find(k);
            if (r == null) return;
            try { await r.SetStateAsync(on ? Windows.Devices.Radios.RadioState.On : Windows.Devices.Radios.RadioState.Off); } catch { }
        }
    }

    internal static class Theme
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        public static bool IsDark()
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k != null && Convert.ToInt32(k.GetValue("AppsUseLightTheme", 1)) == 0;
        }
        public static void SetDark(bool dark)
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            k.SetValue("AppsUseLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
            k.SetValue("SystemUsesLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
            Native.SendMessageTimeout(new IntPtr(0xFFFF), 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 200, out _);
        }
    }

    /// Hides or restores Windows' own taskbar, and reserves screen space for the dock.
    internal static class Taskbar
    {
        const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3, ABM_GETSTATE = 4, ABM_SETSTATE = 10;
        static IntPtr appBar = IntPtr.Zero;
        static int originalState = -1;
        public static bool Hidden { get; private set; }

        static IEnumerable<IntPtr> Trays()
        {
            var main = Native.FindWindow("Shell_TrayWnd", null);
            if (main != IntPtr.Zero) yield return main;
            IntPtr h = IntPtr.Zero;
            while ((h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) yield return h;
        }

        public static void Hide()
        {
            var tray = Native.FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero) return;
            var d = new Native.APPBARDATA { cbSize = Marshal.SizeOf<Native.APPBARDATA>(), hWnd = tray };
            if (originalState < 0) originalState = (int)Native.SHAppBarMessage(ABM_GETSTATE, ref d).ToUInt32();
            d.lParam = new IntPtr(1);
            Native.SHAppBarMessage(ABM_SETSTATE, ref d);
            foreach (var t in Trays()) Native.ShowWindow(t, 0);
            Hidden = true;
        }

        static Native.WinEventDelegate hookProc;
        static IntPtr hook;

        /// Keep the taskbar hidden for good: hide it again the instant Windows tries to show it
        /// (Start menu, mouse at the screen edge, Explorer restarting).
        public static void Enforce()
        {
            if (hook == IntPtr.Zero)
            {
                hookProc = (h, ev, hwnd, idObject, idChild, thread, time) =>
                {
                    if (!Hidden || idObject != 0 || hwnd == IntPtr.Zero) return;
                    var cls = new StringBuilder(64); Native.GetClassName(hwnd, cls, 64);
                    string c = cls.ToString();
                    if (c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") Native.ShowWindow(hwnd, 0);
                };
                hook = Native.SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, hookProc, 0, 0, 0);
            }
            if (!Hidden) return;
            foreach (var t in Trays())
                if (Native.IsWindowVisible(t)) { Hide(); break; }
        }

        public static void Restore()
        {
            var tray = Native.FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero) return;
            foreach (var t in Trays()) Native.ShowWindow(t, 5);
            var d = new Native.APPBARDATA { cbSize = Marshal.SizeOf<Native.APPBARDATA>(), hWnd = tray, lParam = new IntPtr(2) };
            Native.SHAppBarMessage(ABM_SETSTATE, ref d);
            Hidden = false;
        }

        /// Reserve a strip at the bottom so maximised windows stop above the dock.
        public static void Reserve(IntPtr hwnd, int screenW, int screenH, int heightPx)
        {
            var d = new Native.APPBARDATA { cbSize = Marshal.SizeOf<Native.APPBARDATA>(), hWnd = hwnd, uCallbackMessage = 0x8000 + 77 };
            if (appBar == IntPtr.Zero) { Native.SHAppBarMessage(ABM_NEW, ref d); appBar = hwnd; }
            d.uEdge = 3;
            d.rc = new Native.RECT { left = 0, right = screenW, top = screenH - heightPx, bottom = screenH };
            Native.SHAppBarMessage(ABM_QUERYPOS, ref d);
            d.rc.top = d.rc.bottom - heightPx;
            Native.SHAppBarMessage(ABM_SETPOS, ref d);
        }

        public static void Release()
        {
            if (appBar == IntPtr.Zero) return;
            var d = new Native.APPBARDATA { cbSize = Marshal.SizeOf<Native.APPBARDATA>(), hWnd = appBar };
            Native.SHAppBarMessage(ABM_REMOVE, ref d);
            appBar = IntPtr.Zero;
        }
    }

    internal class PinnedApp
    {
        public string Name { get; set; }
        public string Launch { get; set; }
        public string Args { get; set; }
        public string Icon { get; set; }
        public string Match { get; set; }
    }

    internal class Settings
    {
        public List<PinnedApp> Pinned { get; set; } = new List<PinnedApp>();
        public bool HideWindowsTaskbar { get; set; } = true;
        public bool DockAutoHide { get; set; } = true;
        /// The app's folder-style icons on Windows' own folders, desktop items and drives (see WindowsIcons).
        public bool WindowsIcons { get; set; }
        /// The user tucked the dock away into the small bar.
        public bool DockCollapsed { get; set; }
        /// Password for VLC's local web remote (only reachable from this PC), once the user turns it on.
        public string VlcPassword { get; set; }
        public int VlcPort { get; set; } = 8089;
        /// Show notifications as banners in the island.
        public bool IslandToasts { get; set; } = true;
        public bool DoNotDisturb { get; set; }            // no notification banners in the island
        public static Settings Current;
        public DateTime LastUpdateCheck { get; set; }
        public string SkippedUpdate { get; set; }
        public bool Welcomed { get; set; }               // the settings window has been shown once, as a welcome
        public bool ReplaceWindowsFlyouts { get; set; } = true;   // volume/media keys, Win+A, Win+N go to the island instead of Windows' popups
        /// The island is tucked away into a small bar.
        public bool IslandHidden { get; set; }
        /// Apps whose Windows banner we turned off (so it can be given back).
        public List<string> QuietedApps { get; set; } = new List<string>();
        /// Apps whose notifications don't pop up in the island (still listed in the Notifications tab).
        public List<string> MutedApps { get; set; } = new List<string>();
        public bool StartWithWindows { get; set; } = true;

        // Files window
        public string FilesStyle { get; set; } = "dashboard";   // dashboard | midnight | minimal
        public string FilesTheme { get; set; } = "system";      // system | light | dark
        public string FilesView { get; set; } = "icons";        // icons | list | details | gallery
        public string FilesSort { get; set; } = "name";         // name | modified | size | type
        public bool FilesSortDesc { get; set; }
        public DateTime DownloadsClearedAt { get; set; }        // the island's Downloads list shows only what came after this
        public List<string> DownloadsHidden { get; set; } = new List<string>();   // downloads taken off the island's list one by one
        public List<string> DownloadMoveTargets { get; set; } = new List<string>();   // folders downloads were moved to from the island, newest first
        public bool AskWhereToSave { get; set; } = true;   // open our Save dialog when a download finishes (turn off "Ask where to save" in the browser)
        public double? DockX { get; set; }     // where the dock was dragged to (screen units); null = its usual place at the bottom
        public double? DockY { get; set; }
        public double? IslandX { get; set; }   // where the island was dragged to; null = top centre
        public double? IslandY { get; set; }
        public string FilesDownloadsSort { get; set; } = "modified"; public bool FilesDownloadsSortDesc { get; set; }
        public bool FilesHidden { get; set; }
        public bool FilesExtensions { get; set; } = true;
        public bool FilesDetailsPane { get; set; }
        public string FilesColumns { get; set; } = "180,160,90";   // Details view: Date modified, Type, Size widths
        public List<string> FilesPins { get; set; } = new List<string>();
        public bool FilesReplaceExplorer { get; set; } = true;   // the dock's File Explorer and folder links open the Files window
        public bool FilesOpenFolders { get; set; } = true;       // folders opened anywhere in Windows open in the Files window

        public static void ApplyStartup(bool on)
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                if (on) k.SetValue("IslandDock", "\"" + Environment.ProcessPath + "\"");
                else k.DeleteValue("IslandDock", false);
            }
            catch { }
            ApplyNoStartupDelay(on);
        }

        // Windows holds back sign-in apps (the Run list) by several seconds, so the normal taskbar showed first.
        // StartupDelayInMSec=0 under Explorer\Serialize lifts that wait for this user. We only remove what we added.
        const string SerializeKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize";
        static void ApplyNoStartupDelay(bool on)
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(SerializeKey);
                bool ours = Equals(k.GetValue("IslandDockSet"), 1);
                if (on && k.GetValue("StartupDelayInMSec") == null)
                {
                    k.SetValue("StartupDelayInMSec", 0, RegistryValueKind.DWord);
                    k.SetValue("WaitForIdleState", 0, RegistryValueKind.DWord);
                    k.SetValue("IslandDockSet", 1, RegistryValueKind.DWord);
                }
                else if (!on && ours)
                {
                    k.DeleteValue("StartupDelayInMSec", false); k.DeleteValue("WaitForIdleState", false); k.DeleteValue("IslandDockSet", false);
                }
            }
            catch { }
        }

        static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IslandDock");
        public static string Folder => Dir;
        static string FilePath => Path.Combine(Dir, "settings.json");

        public static Settings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath));
                    if (s != null && s.Pinned != null) return s;
                }
            }
            catch { }
            var d = new Settings { Pinned = Defaults() };
            d.Save();
            return d;
        }

        public void Save()
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); } catch { }
        }

        static List<PinnedApp> Defaults()
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var list = new List<PinnedApp>
            {
                new PinnedApp { Name = "File Explorer", Launch = "explorer.exe", Icon = @"C:\Windows\explorer.exe", Match = "explorer.exe" }
            };
            void Exe(string name, params string[] paths)
            {
                var p = paths.FirstOrDefault(File.Exists);
                if (p != null) list.Add(new PinnedApp { Name = name, Launch = p, Icon = p, Match = Path.GetFileName(p) });
            }
            Exe("Microsoft Edge", Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe"), Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe"));
            if (File.Exists(Path.Combine(local, @"Microsoft\WindowsApps\wt.exe")))
                list.Add(new PinnedApp { Name = "Terminal", Launch = "wt.exe", Icon = @"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", Match = "WindowsTerminal.exe" });
            else
                list.Add(new PinnedApp { Name = "PowerShell", Launch = "powershell.exe", Icon = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", Match = "powershell.exe" });
            Exe("Notepad++", Path.Combine(pf, @"Notepad++\notepad++.exe"));
            Exe("VLC", Path.Combine(pf, @"VideoLAN\VLC\vlc.exe"));
            Exe("Claude", Path.Combine(local, @"AnthropicClaude\claude.exe"));
            list.Add(new PinnedApp { Name = "Settings", Launch = "ms-settings:", Icon = @"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel", Match = "SystemSettings.exe" });
            return list;
        }
    }
}
