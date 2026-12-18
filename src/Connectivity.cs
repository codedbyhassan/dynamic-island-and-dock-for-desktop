using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.WiFi;
using Windows.Security.Credentials;

namespace Island
{
    internal class WifiNet
    {
        public string Ssid; public int Bars; public bool Secure, Connected, Saved;
        public WiFiAvailableNetwork Raw;
    }

    /// Wi-Fi scanning and connecting through Windows' Wi-Fi API.
    internal static class Wifi
    {
        static WiFiAdapter adapter;
        public static string Error;

        public static async Task<bool> Init()
        {
            if (adapter != null) return true;
            try
            {
                var access = await WiFiAdapter.RequestAccessAsync();
                if (access != WiFiAccessStatus.Allowed) { Error = "Windows didn't allow access to Wi-Fi (" + access + ")."; return false; }
                adapter = (await WiFiAdapter.FindAllAdaptersAsync()).FirstOrDefault();
                if (adapter == null) { Error = "No Wi-Fi adapter found."; return false; }
                return true;
            }
            catch (Exception e) { Error = e.Message; return false; }
        }

        public static async Task<string> CurrentSsid()
        {
            try
            {
                if (adapter == null) return null;
                var p = await adapter.NetworkAdapter.GetConnectedProfileAsync();
                if (p == null) return null;
                if (p.IsWlanConnectionProfile) return p.WlanConnectionProfileDetails.GetConnectedSsid();
                return p.ProfileName;
            }
            catch { return null; }
        }

        public static async Task<List<WifiNet>> Scan(bool fresh = true)
        {
            var result = new List<WifiNet>();
            if (!await Init()) return result;
            if (fresh) try { await adapter.ScanAsync(); } catch (Exception e) { Error = e.Message; }
            string current = await CurrentSsid();
            var saved = new HashSet<string>(StringComparer.Ordinal);
            try { foreach (var p in Windows.Networking.Connectivity.NetworkInformation.GetConnectionProfiles()) if (p.IsWlanConnectionProfile) saved.Add(p.ProfileName); } catch { }
            var nets = adapter.NetworkReport?.AvailableNetworks;
            if (nets == null) return result;
            foreach (var g in nets.Where(n => !string.IsNullOrWhiteSpace(n.Ssid)).GroupBy(n => n.Ssid))
            {
                var best = g.OrderByDescending(n => n.SignalBars).First();
                var auth = best.SecuritySettings.NetworkAuthenticationType;
                result.Add(new WifiNet
                {
                    Ssid = best.Ssid, Bars = best.SignalBars, Raw = best,
                    Secure = auth != Windows.Networking.Connectivity.NetworkAuthenticationType.Open80211 && auth != Windows.Networking.Connectivity.NetworkAuthenticationType.None,
                    Connected = best.Ssid == current, Saved = saved.Contains(best.Ssid)
                });
            }
            return result.OrderByDescending(n => n.Connected).ThenByDescending(n => n.Saved).ThenByDescending(n => n.Bars).ToList();
        }

        /// Returns null on success, or a message saying what went wrong.
        public static async Task<string> Connect(WifiNet n, string password)
        {
            try
            {
                WiFiConnectionResult r = string.IsNullOrEmpty(password)
                    ? await adapter.ConnectAsync(n.Raw, WiFiReconnectionKind.Automatic)
                    : await adapter.ConnectAsync(n.Raw, WiFiReconnectionKind.Automatic, new PasswordCredential { Password = password });
                return r.ConnectionStatus switch
                {
                    WiFiConnectionStatus.Success => null,
                    WiFiConnectionStatus.InvalidCredential => "Wrong password.",
                    WiFiConnectionStatus.NetworkNotAvailable => "Network is out of range.",
                    WiFiConnectionStatus.Timeout => "Connection timed out.",
                    WiFiConnectionStatus.AccessRevoked => "Access was blocked by Windows.",
                    _ => "Couldn't connect."
                };
            }
            catch (Exception e) { return e.Message; }
        }

        public static void Disconnect() { try { adapter?.Disconnect(); } catch { } }

        public static string LocalIp()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var props = ni.GetIPProperties();
                    if (props.GatewayAddresses.Count == 0) continue;
                    var a = props.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
                    if (a != null) return a.Address.ToString();
                }
            }
            catch { }
            return null;
        }
    }

    internal class BtDev
    {
        public string Name, Kind; public bool Paired, Connected;
        public DeviceInformation Info;
    }

    /// Bluetooth devices: paired list, nearby scan, pair and remove.
    internal static class Bluetooth
    {
        public static async Task<List<BtDev>> Paired()
        {
            var list = new List<BtDev>();
            try
            {
                foreach (var d in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)))
                {
                    bool conn = false;
                    try { using var dev = await BluetoothDevice.FromIdAsync(d.Id); conn = dev?.ConnectionStatus == BluetoothConnectionStatus.Connected; } catch { }
                    list.Add(new BtDev { Name = Clean(d.Name), Paired = true, Connected = conn, Info = d, Kind = "Classic" });
                }
                foreach (var d in await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)))
                {
                    if (list.Any(x => x.Name == Clean(d.Name))) continue;
                    bool conn = false;
                    try { using var dev = await BluetoothLEDevice.FromIdAsync(d.Id); conn = dev?.ConnectionStatus == BluetoothConnectionStatus.Connected; } catch { }
                    list.Add(new BtDev { Name = Clean(d.Name), Paired = true, Connected = conn, Info = d, Kind = "LE" });
                }
            }
            catch { }
            return list.OrderByDescending(d => d.Connected).ThenBy(d => d.Name).ToList();
        }

        public static async Task<List<BtDev>> Nearby()
        {
            var list = new List<BtDev>();
            try
            {
                var classic = DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(false)).AsTask();
                var le = DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(false)).AsTask();
                await Task.WhenAny(Task.WhenAll(classic, le), Task.Delay(12000));
                if (classic.IsCompletedSuccessfully) foreach (var d in classic.Result) list.Add(new BtDev { Name = Clean(d.Name), Info = d, Kind = "Classic" });
                if (le.IsCompletedSuccessfully) foreach (var d in le.Result) if (!string.IsNullOrWhiteSpace(d.Name) && !list.Any(x => x.Name == Clean(d.Name))) list.Add(new BtDev { Name = Clean(d.Name), Info = d, Kind = "LE" });
            }
            catch { }
            return list.Where(d => !string.IsNullOrWhiteSpace(d.Name) && !d.Name.StartsWith("Bluetooth ")).OrderBy(d => d.Name).ToList();
        }

        /// Returns null on success, or a message.
        public static async Task<string> Pair(BtDev d)
        {
            try
            {
                var custom = d.Info.Pairing.Custom;
                custom.PairingRequested += (s, a) => a.Accept();
                var r = await custom.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.ConfirmPinMatch | DevicePairingKinds.DisplayPin);
                return r.Status == DevicePairingResultStatus.Paired || r.Status == DevicePairingResultStatus.AlreadyPaired ? null : "Pairing failed (" + r.Status + ").";
            }
            catch (Exception e) { return e.Message; }
        }

        public static async Task<string> Remove(BtDev d)
        {
            try
            {
                var r = await d.Info.Pairing.UnpairAsync();
                return r.Status == DeviceUnpairingResultStatus.Unpaired ? null : "Couldn't remove (" + r.Status + ").";
            }
            catch (Exception e) { return e.Message; }
        }

        static string Clean(string n) => string.IsNullOrWhiteSpace(n) ? "Unknown device" : n.Trim();
    }
}
