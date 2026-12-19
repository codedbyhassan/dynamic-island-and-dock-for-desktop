using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Island
{
    /// Apps with an icon in Windows' notification area (tray) that are running now. Windows 11 keeps a record of each
    /// tray icon, with the app's path and a snapshot of the icon, under Control Panel\NotifyIconSettings.
    /// The tray itself lives in the hidden Windows taskbar, so we can't open an icon's own menu, but we can open the app.
    internal static class TrayApps
    {
        public class App { public string Exe, Path, Tip; public ImageSource Icon; }

        static readonly HashSet<string> skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer.exe", "Island.exe", "Apoint.exe", "MoNotificationUx.exe", "FirmwareUpgradeProgress.exe" };

        public static List<App> Running()
        {
            var list = new List<App>();
            try
            {
                var running = Process.GetProcesses().Select(p => { try { return p.ProcessName; } catch { return null; } finally { p.Dispose(); } })
                                     .Where(n => n != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
                using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
                if (root == null) return list;
                foreach (var name in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(name);
                    var path = k?.GetValue("ExecutablePath") as string;
                    if (string.IsNullOrEmpty(path)) continue;
                    path = ResolveKnownFolder(path);
                    var exe = System.IO.Path.GetFileName(path);
                    if (skip.Contains(exe) || !running.Contains(System.IO.Path.GetFileNameWithoutExtension(exe))) continue;
                    if (list.Any(a => a.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase))) continue;
                    ImageSource icon = null;
                    if (k.GetValue("IconSnapshot") is byte[] png && png.Length > 0)
                        try { var b = new BitmapImage(); b.BeginInit(); b.StreamSource = new MemoryStream(png); b.CacheOption = BitmapCacheOption.OnLoad; b.EndInit(); b.Freeze(); icon = b; } catch { }
                    if (icon == null && File.Exists(path)) icon = Icons.Get(path, 32);
                    string tip = k.GetValue("InitialTooltip") as string;
                    if (string.IsNullOrWhiteSpace(tip)) { try { tip = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch { } }
                    if (string.IsNullOrWhiteSpace(tip)) tip = System.IO.Path.GetFileNameWithoutExtension(exe);
                    list.Add(new App { Exe = exe, Path = path, Tip = tip.Split('\n')[0].Trim(), Icon = icon });
                }
            }
            catch { }
            return list;
        }

        /// Paths can start with a known-folder GUID, e.g. {6D809377-6AF0-444B-8957-A3773F02200E}\VideoLAN\vlc.exe.
        static string ResolveKnownFolder(string p)
        {
            if (!p.StartsWith("{") || p.IndexOf('}') < 0) return p;
            var guid = p.Substring(1, p.IndexOf('}') - 1).ToUpperInvariant();
            string basePath = guid switch
            {
                "6D809377-6AF0-444B-8957-A3773F02200E" => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E" => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "F38BF404-1D43-42F2-9305-67DE0B28FC23" => Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "1AC14E77-02E7-4E5D-B744-2EB1AE5198B7" => Environment.GetFolderPath(Environment.SpecialFolder.System),
                "F1B32785-6FBA-4FCF-9D55-7B8E7F157091" => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "3EB685DB-65F9-4CF6-A03A-E3EF65729F3D" => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                _ => null
            };
            return basePath == null ? p : basePath + p.Substring(p.IndexOf('}') + 1);
        }

        /// Opening the app again brings its window back for almost every tray app (they're single-instance).
        public static void Open(App a)
        {
            try { Process.Start(new ProcessStartInfo(a.Path) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(a.Path) }); } catch { }
        }

        public static void Reveal(App a)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + a.Path + "\"") { UseShellExecute = true }); } catch { }
        }
    }
}
