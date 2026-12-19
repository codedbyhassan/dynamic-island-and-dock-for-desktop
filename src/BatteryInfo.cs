using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Threading.Tasks;

namespace Island
{
    /// What the battery itself reports (through Windows' battery driver): energy left, full and design capacity,
    /// and how fast it's charging or draining. Windows' own "time left" is often missing or wild on worn batteries,
    /// so time left here comes from the actual drain, smoothed over the last minute or so.
    internal static class BatteryInfo
    {
        public static bool Valid;
        public static int RemainingMWh, FullMWh, DesignMWh, RateMW;   // RateMW: + charging, − draining
        public static int HealthPct => DesignMWh > 0 && FullMWh > 0 ? (int)Math.Round(100.0 * FullMWh / DesignMWh) : -1;

        static DateTime last = DateTime.MinValue; static bool busy;
        static readonly Queue<int> drains = new Queue<int>();   // recent draining rates, for a steadier estimate

        /// Seconds until empty (draining) or full (charging), or -1.
        public static int SecondsLeft
        {
            get
            {
                if (!Valid || RateMW == 0) return -1;
                if (RateMW < 0)
                {
                    double avg = drains.Count > 0 ? drains.Average() : -RateMW;
                    return avg > 100 ? (int)(RemainingMWh / avg * 3600) : -1;
                }
                return FullMWh > RemainingMWh ? (int)((FullMWh - RemainingMWh) / (double)RateMW * 3600) : 0;
            }
        }

        /// Reads at most every 10 seconds, off the UI thread.
        public static void Refresh(bool force = false)
        {
            if (busy || (!force && (DateTime.Now - last).TotalSeconds < 10)) return;
            busy = true; last = DateTime.Now;
            Task.Run(() =>
            {
                try
                {
                    int rem = 0, rate = 0, full = 0, design = 0; bool any = false;
                    using (var s = new ManagementObjectSearcher("root\\WMI", "SELECT RemainingCapacity, ChargeRate, DischargeRate, Charging, Discharging FROM BatteryStatus"))
                        foreach (ManagementObject o in s.Get())
                        {
                            any = true;
                            rem += Convert.ToInt32(o["RemainingCapacity"]);
                            if ((bool)o["Discharging"]) rate -= Convert.ToInt32(o["DischargeRate"]);
                            else if ((bool)o["Charging"]) rate += Convert.ToInt32(o["ChargeRate"]);
                        }
                    using (var s = new ManagementObjectSearcher("root\\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity"))
                        foreach (ManagementObject o in s.Get()) full += Convert.ToInt32(o["FullChargedCapacity"]);
                    if (DesignMWh == 0)
                        using (var s = new ManagementObjectSearcher("root\\WMI", "SELECT DesignedCapacity FROM BatteryStaticData"))
                            foreach (ManagementObject o in s.Get()) design += Convert.ToInt32(o["DesignedCapacity"]);
                    else design = DesignMWh;
                    lock (drains)
                    {
                        if (rate < 0) { drains.Enqueue(-rate); while (drains.Count > 6) drains.Dequeue(); }
                        else drains.Clear();
                    }
                    RemainingMWh = rem; RateMW = rate; FullMWh = full; DesignMWh = design; Valid = any && full > 0;
                }
                catch { Valid = false; }
                finally { busy = false; }
            });
        }

        public static string Duration(int secs) => secs < 0 ? "" : secs >= 3600 ? $"{secs / 3600}h {secs % 3600 / 60}m" : secs >= 60 ? $"{secs / 60}m" : $"{Math.Max(1, secs)}s";
        public static string Wh(int mwh) => (mwh / 1000.0).ToString(mwh < 10000 ? "0.0" : "0") + " Wh";
    }
}
