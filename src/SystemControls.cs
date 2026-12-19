using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Island
{
    /// Output / input devices (list, pick the default) and the microphone mute, through Core Audio.
    internal static class AudioDevices
    {
        public class Device { public string Id, Name; public bool Default; }

        // Made from the class id, not a [ComImport] class: other parts of the app declare the same class, and two such
        // declarations make .NET refuse the cast ("MMDeviceEnumeratorCom to MMDeviceEnumeratorCom").
        static object NewEnumerator() => Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int mask, out IMMDeviceCollection devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            int GetCount(out uint count);
            int Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            int OpenPropertyStore(int access, out IPropertyStore store);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetState(out int state);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            int GetCount(out uint count);
            int GetAt(uint index, out PropKey key);
            int GetValue(ref PropKey key, out PropVariant value);
        }

        [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid fmtid; public int pid; }
        [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort vt; ushort r1, r2, r3; public IntPtr p; IntPtr p2; }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant pv);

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

        // Undocumented but stable since Windows 7: the interface Windows' own sound settings use to change the default device.
        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfigCom { }
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr f);
            int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int def, IntPtr f);
            int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
            int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr a, IntPtr b);
            int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int def, IntPtr a, IntPtr b);
            int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr a);
            int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr m);
            int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr m);
            int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr k, IntPtr v);
            int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr k, IntPtr v);
            int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
            int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
        }

        static readonly Guid FriendlyName = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");

        /// flow 0 = speakers / headphones, 1 = microphones.
        public static List<Device> List(int flow)
        {
            var list = new List<Device>();
            try
            {
                var en = (IMMDeviceEnumerator)NewEnumerator();
                string def = null;
                if (en.GetDefaultAudioEndpoint(flow, 1, out var d) == 0) d.GetId(out def);
                if (en.EnumAudioEndpoints(flow, 1, out var col) != 0) return list;
                col.GetCount(out uint n);
                for (uint i = 0; i < n; i++)
                {
                    if (col.Item(i, out var dev) != 0) continue;
                    dev.GetId(out string id);
                    string name = id;
                    if (dev.OpenPropertyStore(0, out var ps) == 0)
                    {
                        var key = new PropKey { fmtid = FriendlyName, pid = 14 };
                        if (ps.GetValue(ref key, out var v) == 0)
                        {
                            if (v.vt == 31 && v.p != IntPtr.Zero) name = Marshal.PtrToStringUni(v.p);
                            PropVariantClear(ref v);
                        }
                    }
                    list.Add(new Device { Id = id, Name = name, Default = id == def });
                }
            }
            catch (Exception ex) { Diag("List", ex); }
            return list;
        }

        static void Diag(string where, Exception ex)
        {
            try { System.IO.File.AppendAllText(System.IO.Path.Combine(Settings.Folder, "log.txt"), DateTime.Now + " AudioDevices." + where + " thread=" + System.Threading.Thread.CurrentThread.GetApartmentState() + " " + ex + Environment.NewLine); } catch { }
        }

        public static string DefaultName(int flow) => List(flow).FirstOrDefault(x => x.Default)?.Name;

        public static bool SetDefault(string id)
        {
            try
            {
                var pc = (IPolicyConfig)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")));
                for (int role = 0; role < 3; role++) pc.SetDefaultEndpoint(id, role);
                return true;
            }
            catch { return false; }
        }

        static IAudioEndpointVolume Mic()
        {
            try
            {
                var en = (IMMDeviceEnumerator)NewEnumerator();
                if (en.GetDefaultAudioEndpoint(1, 1, out var dev) != 0) return null;
                var iid = typeof(IAudioEndpointVolume).GUID;
                dev.Activate(ref iid, 23, IntPtr.Zero, out object o);
                return o as IAudioEndpointVolume;
            }
            catch (Exception ex) { Diag("Mic", ex); return null; }
        }

        /// null when there's no microphone.
        public static bool? MicMuted
        {
            get { var e = Mic(); if (e == null) return null; e.GetMute(out bool m); return m; }
            set { var e = Mic(); if (e == null || value == null) return; var g = Guid.Empty; e.SetMute(value.Value, ref g); }
        }
    }

    /// Quick settings Windows has no simple public switch for.
    internal static class QuickSettings
    {
        // ---- Night light: Windows keeps its state in a CloudStore blob ----
        const string NightKey = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

        public static bool? NightLight
        {
            get
            {
                try
                {
                    using var k = Registry.CurrentUser.OpenSubKey(NightKey);
                    if (k?.GetValue("Data") is byte[] d && d.Length > 24) return d[18] == 0x15;
                }
                catch { }
                return null;
            }
        }

        /// Flips night light; false when the blob isn't in the shape we know (then the caller opens Settings).
        public static bool SetNightLight(bool on)
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(NightKey, true);
                if (!(k?.GetValue("Data") is byte[] d) || d.Length < 25) return false;
                bool isOn = d[18] == 0x15;
                if (isOn == on) return true;
                var b = d.ToList();
                // bump the timestamp so Windows takes the change as newer than its own copy
                for (int i = 10; i < 15; i++) { if (b[i] != 0xFF) { b[i]++; break; } }
                if (on) { b[18] = 0x15; b.InsertRange(23, new byte[] { 0x10, 0x00 }); }
                else { b[18] = 0x13; if (b[23] == 0x10 && b[24] == 0x00) b.RemoveRange(23, 2); }
                k.SetValue("Data", b.ToArray(), RegistryValueKind.Binary);
                return true;
            }
            catch { return false; }
        }

        // ---- Energy saver ----
        public static bool? EnergySaver
        {
            get
            {
                try
                {
                    var s = Windows.System.Power.PowerManager.EnergySaverStatus;
                    if (s == Windows.System.Power.EnergySaverStatus.Disabled) return null;
                    return s == Windows.System.Power.EnergySaverStatus.On;
                }
                catch { return null; }
            }
        }

        /// Turns energy saver on by raising its battery threshold to 100% (and back to 20%).
        public static void SetEnergySaver(bool on)
        {
            Hidden("powercfg", "/setdcvalueindex SCHEME_CURRENT SUB_ENERGYSAVER ESBATTTHRESHOLD " + (on ? 100 : 20));
            Hidden("powercfg", "/setactive SCHEME_CURRENT");
        }

        // ---- Mobile hotspot ----
        static Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager Tether()
        {
            try
            {
                var p = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
                return p == null ? null : Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager.CreateFromConnectionProfile(p);
            }
            catch { return null; }
        }

        public static bool? Hotspot
        {
            get
            {
                try { var t = Tether(); return t == null ? (bool?)null : t.TetheringOperationalState == Windows.Networking.NetworkOperators.TetheringOperationalState.On; }
                catch { return null; }
            }
        }

        public static async Task<bool> SetHotspot(bool on)
        {
            try
            {
                var t = Tether(); if (t == null) return false;
                var r = on ? await t.StartTetheringAsync() : await t.StopTetheringAsync();
                return r.Status == Windows.Networking.NetworkOperators.TetheringOperationStatus.Success;
            }
            catch { return false; }
        }

        // ---- Airplane mode: every radio off, and back on ----
        public static bool? Airplane
        {
            get
            {
                bool? w = Radios.IsOn(Windows.Devices.Radios.RadioKind.WiFi), b = Radios.IsOn(Windows.Devices.Radios.RadioKind.Bluetooth);
                if (w == null && b == null) return null;
                return w != true && b != true;
            }
        }

        public static async Task SetAirplane(bool on)
        {
            await Radios.Set(Windows.Devices.Radios.RadioKind.WiFi, !on);
            await Radios.Set(Windows.Devices.Radios.RadioKind.Bluetooth, !on);
            await Radios.Set(Windows.Devices.Radios.RadioKind.MobileBroadband, !on);
        }

        // ---- Power ----
        [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);
        public static void Sleep() => SetSuspendState(false, false, false);
        public static void Restart() => Hidden("shutdown", "/r /t 0");
        public static void ShutDown() => Hidden("shutdown", "/s /t 0");
        public static void SignOut() => Hidden("shutdown", "/l");

        public static void Hidden(string exe, string args)
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                p?.WaitForExit(4000);
            }
            catch { }
        }
    }
}
