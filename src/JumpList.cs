using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Island
{
    /// Recent files for a dock app, from Windows' Recent folder: each shortcut there points at a file,
    /// and the file's type says which app opens it (the same app the jump list on the taskbar would show it under).
    internal static class JumpList
    {
        public class Entry { public string Path, Name; public bool Folder; public DateTime When; }

        static readonly Dictionary<string, (DateTime stamp, string target)> targets = new Dictionary<string, (DateTime, string)>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> handlers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static dynamic shell;

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int AssocQueryString(int flags, int str, string assoc, string extra, StringBuilder outBuf, ref uint size);

        /// The exe that opens this file type (e.g. ".docx" → WINWORD.EXE), or null.
        static string Handler(string ext)
        {
            if (handlers.TryGetValue(ext, out var h)) return h;
            try
            {
                uint size = 1024; var sb = new StringBuilder((int)size);
                h = AssocQueryString(0x40, 2, ext, null, sb, ref size) == 0 ? System.IO.Path.GetFileName(sb.ToString()) : null;   // ASSOCF_NOTRUNCATE, ASSOCSTR_EXECUTABLE
            }
            catch { h = null; }
            return handlers[ext] = h;
        }

        static string Target(FileInfo lnk)
        {
            if (targets.TryGetValue(lnk.FullName, out var t) && t.stamp == lnk.LastWriteTimeUtc) return t.target;
            string target = null;
            try
            {
                shell ??= Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                target = shell.CreateShortcut(lnk.FullName).TargetPath;
            }
            catch { }
            targets[lnk.FullName] = (lnk.LastWriteTimeUtc, string.IsNullOrEmpty(target) ? null : target);
            return targets[lnk.FullName].target;
        }

        /// Up to `max` recent items for the app whose exe is `exe` (file name, e.g. "Code.exe").
        /// For File Explorer (or the Files window) it's recent folders.
        public static List<Entry> For(string exe, int max = 6)
        {
            var list = new List<Entry>();
            if (string.IsNullOrEmpty(exe)) return list;
            exe = System.IO.Path.GetFileName(exe);
            bool explorer = exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) || exe.Equals("Island.exe", StringComparison.OrdinalIgnoreCase);
            try
            {
                var dir = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.Recent));
                foreach (var lnk in dir.EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc).Take(80))
                {
                    var target = Target(lnk);
                    if (target == null) continue;
                    bool folder = Directory.Exists(target);
                    if (explorer)
                    {
                        if (!folder) continue;
                    }
                    else
                    {
                        if (folder || !File.Exists(target)) continue;
                        var ext = System.IO.Path.GetExtension(target);
                        if (string.IsNullOrEmpty(ext) || !string.Equals(Handler(ext), exe, StringComparison.OrdinalIgnoreCase)) continue;
                    }
                    if (list.Any(e => string.Equals(e.Path, target, StringComparison.OrdinalIgnoreCase))) continue;
                    string name = System.IO.Path.GetFileName(target.TrimEnd('\\'));
                    list.Add(new Entry { Path = target, Name = string.IsNullOrEmpty(name) ? target : name, Folder = folder, When = lnk.LastWriteTime });
                    if (list.Count >= max) break;
                }
            }
            catch { }
            return list;
        }
    }
}
