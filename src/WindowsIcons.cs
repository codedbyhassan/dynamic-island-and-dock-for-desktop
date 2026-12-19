using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace Island
{
    /// "Use Island icons in Windows": puts IconArt's icons on Windows' own folders and system items, and takes them off
    /// again exactly as they were. Everything changed is recorded first in %LOCALAPPDATA%\IslandDock\icons\backup*.json.
    ///  • For you only, no admin:  desktop / This PC icons (This PC, Recycle Bin, Network, Control Panel, your user folder),
    ///                             through the same registry place the "Desktop icon settings" dialog uses; and your
    ///                             Desktop, Documents, Downloads, Music, Pictures and Videos folders, through their desktop.ini.
    ///  • For the PC, one admin prompt: the plain folder, open folder and drive icons (Explorer's "Shell Icons" list).
    internal static class WindowsIcons
    {
        public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IslandDock", "icons");
        static string BackupFile => Path.Combine(Dir, "backup.json");
        static string AdminBackupFile => Path.Combine(Dir, "backup-admin.json");

        const string DeskIcons = @"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID";
        const string ShellIcons = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons";

        // desktop / This PC items: CLSID, then icon per DefaultIcon value ("" = default)
        static readonly (string clsid, (string value, string icon)[] values)[] Items =
        {
            ("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", new[] { ("", "thispc") }),
            ("{645FF040-5081-101B-9F08-00AA002F954E}", new[] { ("", "recycle-full"), ("Empty", "recycle-empty"), ("Full", "recycle-full") }),
            ("{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", new[] { ("", "network") }),
            ("{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", new[] { ("", "controlpanel") }),
            ("{59031a47-3f72-44a7-89c5-5595fe6b30ee}", new[] { ("", "user") }),
        };

        // your own folders (known-folder ids)
        static readonly (string guid, string icon)[] Folders =
        {
            ("B4BFCC3A-DB2C-424C-B029-7FE99A87C641", "desktop"),
            ("FDD39AD0-238F-46AF-ADB4-6C85480369C7", "documents"),
            ("374DE290-123F-4565-9164-39C4925E467B", "downloads"),
            ("4BD8D571-6D19-48D3-BE97-422220080E43", "music"),
            ("33E28130-4E1E-4676-835A-98395C3BC3BB", "pictures"),
            ("18989B1D-99B5-455B-841C-AB7C74E4DDFC", "videos"),
        };

        // Explorer's Shell Icons indexes: 3 folder, 4 open folder, 8 fixed drive
        static readonly (string index, string icon)[] Shell = { ("3", "folder"), ("4", "folder-open"), ("8", "drive") };

        class Backup
        {
            public Dictionary<string, string> Reg { get; set; } = new Dictionary<string, string>();   // "clsid|value" or "index" -> old value (null = none)
            public Dictionary<string, string> Ini { get; set; } = new Dictionary<string, string>();   // folder -> old desktop.ini bytes, base64 (null = none)
        }

        static string Ico(string name) => Path.Combine(Dir, name + ".ico");

        /// Write every icon as an .ico file (needs the UI thread: it uses WPF drawing).
        public static void WriteIcons()
        {
            Directory.CreateDirectory(Dir);
            foreach (var n in IconArt.Names) IconArt.SaveIco(n, Ico(n));
        }

        // ---------- for you (no admin) ----------
        public static void ApplyUser()
        {
            WriteIcons();
            var b = Load(BackupFile) ?? new Backup();
            foreach (var (clsid, values) in Items)
            {
                using var k = Registry.CurrentUser.CreateSubKey(DeskIcons + "\\" + clsid + "\\DefaultIcon");
                foreach (var (value, icon) in values)
                {
                    string id = clsid + "|" + value;
                    if (!b.Reg.ContainsKey(id)) b.Reg[id] = k.GetValue(value, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                    k.SetValue(value, Ico(icon) + ",0", RegistryValueKind.ExpandString);
                }
            }
            foreach (var (guid, icon) in Folders)
            {
                string dir = KnownFolder(guid);
                if (dir == null || !Directory.Exists(dir)) continue;
                string ini = Path.Combine(dir, "desktop.ini");
                try
                {
                    if (!b.Ini.ContainsKey(dir)) b.Ini[dir] = File.Exists(ini) ? Convert.ToBase64String(File.ReadAllBytes(ini)) : null;
                    WriteIni(ini, SetIcon(File.Exists(ini) ? ReadIni(ini) : "", Ico(icon) + ",0"));
                    var a = File.GetAttributes(dir);
                    if ((a & (FileAttributes.ReadOnly | FileAttributes.System)) == 0) File.SetAttributes(dir, a | FileAttributes.ReadOnly);   // Explorer only reads desktop.ini then
                }
                catch { }
            }
            Save(BackupFile, b);
            Refresh();
        }

        public static void RestoreUser()
        {
            var b = Load(BackupFile);
            if (b == null) return;
            foreach (var kv in b.Reg)
            {
                var parts = kv.Key.Split('|');
                string path = DeskIcons + "\\" + parts[0] + "\\DefaultIcon";
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(path, true))
                    {
                        if (k == null) continue;
                        if (kv.Value == null) k.DeleteValue(parts[1], false); else k.SetValue(parts[1], kv.Value, RegistryValueKind.ExpandString);
                    }
                    DeleteIfEmpty(path); DeleteIfEmpty(DeskIcons + "\\" + parts[0]);
                }
                catch { }
            }
            foreach (var kv in b.Ini)
            {
                string ini = Path.Combine(kv.Key, "desktop.ini");
                try
                {
                    if (File.Exists(ini)) File.SetAttributes(ini, FileAttributes.Normal);
                    if (kv.Value == null) File.Delete(ini);
                    else { File.WriteAllBytes(ini, Convert.FromBase64String(kv.Value)); File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System); }
                }
                catch { }
            }
            File.Delete(BackupFile);
            Refresh();
        }

        // ---------- for the PC (admin; runs in an elevated copy of the app) ----------
        public static void ApplyShell(string dir)
        {
            string backupFile = Path.Combine(dir, "backup-admin.json");
            var b = Load(backupFile) ?? new Backup();
            using (var k = Registry.LocalMachine.CreateSubKey(ShellIcons))
                foreach (var (index, icon) in Shell)
                {
                    if (!b.Reg.ContainsKey(index)) b.Reg[index] = k.GetValue(index, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                    k.SetValue(index, Path.Combine(dir, icon + ".ico") + ",0", RegistryValueKind.String);
                }
            Save(backupFile, b);
            Refresh();
        }

        public static void RestoreShell(string dir)
        {
            string backupFile = Path.Combine(dir, "backup-admin.json");
            var b = Load(backupFile);
            if (b == null) return;
            using (var k = Registry.LocalMachine.OpenSubKey(ShellIcons, true))
                if (k != null)
                    foreach (var kv in b.Reg)
                        if (kv.Value == null) k.DeleteValue(kv.Key, false); else k.SetValue(kv.Key, kv.Value, RegistryValueKind.String);
            File.Delete(backupFile);
            Refresh();
        }

        /// Ask for admin once and run the PC-wide part in an elevated copy. False if the user said no.
        public static bool RunElevated(string action)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath, "--shell-icons " + action + " \"" + Dir + "\"") { UseShellExecute = true, Verb = "runas" });
                p?.WaitForExit(60000);
                return p != null && p.ExitCode == 0;
            }
            catch (Win32Exception) { return false; }   // the admin prompt was cancelled
        }

        public static bool AdminApplied => File.Exists(AdminBackupFile);
        public static bool UserApplied => File.Exists(BackupFile);

        // ---------- helpers ----------
        static void Refresh()
        {
            SHChangeNotify(0x08000000, 0x1000, IntPtr.Zero, IntPtr.Zero);   // SHCNE_ASSOCCHANGED: Explorer reloads icons
            try { Process.Start(new ProcessStartInfo("ie4uinit.exe", "-show") { UseShellExecute = false, CreateNoWindow = true }); } catch { }
        }

        static string ReadIni(string path)
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            return Encoding.Default.GetString(bytes);
        }

        static void WriteIni(string path, string text)
        {
            if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
            File.WriteAllText(path, text, Encoding.Unicode);   // UTF-16 with BOM, like Windows' own
            File.SetAttributes(path, FileAttributes.Hidden | FileAttributes.System);
        }

        /// Set IconResource in [.ShellClassInfo], keeping everything else (e.g. the folder's localized name).
        static string SetIcon(string ini, string icon)
        {
            var lines = ini.Replace("\r\n", "\n").Split('\n').ToList();
            int sec = lines.FindIndex(l => l.Trim().Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase));
            if (sec < 0) { if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1); lines.Insert(0, "[.ShellClassInfo]"); sec = 0; }
            int end = lines.FindIndex(sec + 1, l => l.TrimStart().StartsWith("["));
            if (end < 0) end = lines.Count;
            for (int i = end - 1; i > sec; i--)
            {
                string t = lines[i].TrimStart();
                if (t.StartsWith("IconResource=", StringComparison.OrdinalIgnoreCase) || t.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase) || t.StartsWith("IconIndex=", StringComparison.OrdinalIgnoreCase))
                    lines.RemoveAt(i);
            }
            lines.Insert(sec + 1, "IconResource=" + icon);
            return string.Join("\r\n", lines).TrimEnd() + "\r\n";
        }

        static void DeleteIfEmpty(string path)
        {
            using var k = Registry.CurrentUser.OpenSubKey(path);
            if (k != null && k.ValueCount == 0 && k.SubKeyCount == 0) { k.Close(); Registry.CurrentUser.DeleteSubKey(path, false); }
        }

        static Backup Load(string file)
        {
            try { return File.Exists(file) ? JsonSerializer.Deserialize<Backup>(File.ReadAllText(file)) : null; } catch { return null; }
        }

        static void Save(string file, Backup b)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, JsonSerializer.Serialize(b, new JsonSerializerOptions { WriteIndented = true }));
        }

        static string KnownFolder(string guid)
        {
            try { return SHGetKnownFolderPath(new Guid(guid), 0, IntPtr.Zero, out var p) == 0 ? p : null; } catch { return null; }
        }

        [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, [MarshalAs(UnmanagedType.LPWStr)] out string path);
    }
}
