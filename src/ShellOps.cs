using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Island
{
    /// Windows' own file operations: open, copy / move / delete with the usual progress and conflict dialogs,
    /// the real right-click menu (Open with, Send to, 7-Zip, …), properties and the clipboard.
    internal static class ShellOps
    {
        /// Shows an error in the caller's own style (the Files window sets this) instead of a Windows message box.
        public static Action<string, string> Error;

        public static void Open(string path, string verb = null)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = verb ?? "" }); }
            catch (Exception ex) { if (!(ex is System.ComponentModel.Win32Exception w && w.NativeErrorCode == 1223)) { if (Error != null) Error("Can't open this", ex.Message); else MessageBox.Show(ex.Message, "Can't open"); } }
        }

        /// Open a folder in the real File Explorer.
        public static void OpenInExplorer(string path)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true }); } catch { }
        }

        public static void ShowInExplorer(string file)
        {
            try { Process.Start("explorer.exe", "/select,\"" + file + "\""); } catch { }
        }

        // ---------- copy / move / delete / rename (SHFileOperation: Windows' own dialogs and Undo) ----------
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags;
            public bool fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
        const uint FO_MOVE = 1, FO_COPY = 2, FO_DELETE = 3, FO_RENAME = 4;
        const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_NOERRORUI = 0x400, FOF_RENAMEONCOLLISION = 0x8, FOF_ALLOWUNDO = 0x40, FOF_NOCONFIRMMKDIR = 0x200, FOF_WANTNUKEWARNING = 0x4000;

        static string Multi(IEnumerable<string> paths) => string.Join("\0", paths) + "\0\0";

        static bool Run(IntPtr hwnd, uint func, IEnumerable<string> from, string to, ushort flags)
        {
            var op = new SHFILEOPSTRUCT { hwnd = hwnd, wFunc = func, pFrom = Multi(from), pTo = to == null ? null : to + "\0\0", fFlags = flags };
            return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
        }

        /// quiet: no Windows dialogs at all (the caller already asked about clashes); keepBoth: rename on a clash.
        public static bool Copy(IntPtr hwnd, IEnumerable<string> from, string toFolder, bool quiet = false, bool keepBoth = false)
        {
            var list = from.ToList();
            // pasting into the same folder makes "name - Copy", like Explorer
            bool same = list.All(f => string.Equals(Path.GetDirectoryName(f.TrimEnd('\\')), toFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
            return Run(hwnd, FO_COPY, list, toFolder, (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR | (same || keepBoth ? FOF_RENAMEONCOLLISION : 0) | (quiet ? Quiet : 0)));
        }
        public static bool Move(IntPtr hwnd, IEnumerable<string> from, string toFolder, bool quiet = false)
        {
            var list = from.Where(f => !string.Equals(Path.GetDirectoryName(f.TrimEnd('\\')), toFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)).ToList();
            return list.Count == 0 || Run(hwnd, FO_MOVE, list, toFolder, (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR | (quiet ? Quiet : 0)));
        }
        /// To the Recycle Bin, or gone for good with permanent = true (Windows asks first either way when it should).
        public static bool Delete(IntPtr hwnd, IEnumerable<string> paths, bool permanent, bool quiet = false)
            => Run(hwnd, FO_DELETE, paths, null, (ushort)((permanent ? 0 : FOF_ALLOWUNDO | FOF_WANTNUKEWARNING) | (quiet ? FOF_SILENT | FOF_NOCONFIRMATION : 0)));
        const ushort Quiet = FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOERRORUI;
        public static bool Rename(IntPtr hwnd, string path, string newName)
        {
            var to = Path.Combine(Path.GetDirectoryName(path.TrimEnd('\\')) ?? "", newName);
            return Run(hwnd, FO_RENAME, new[] { path }, to, FOF_ALLOWUNDO);
        }

        public static string NewFolder(string parent)
        {
            string name = "New folder"; int i = 2;
            while (Directory.Exists(Path.Combine(parent, name)) || File.Exists(Path.Combine(parent, name))) name = $"New folder ({i++})";
            var p = Path.Combine(parent, name);
            Directory.CreateDirectory(p);
            return p;
        }
        public static string NewFile(string parent, string baseName, string ext)
        {
            string name = baseName + ext; int i = 2;
            while (File.Exists(Path.Combine(parent, name))) name = $"{baseName} ({i++}){ext}";
            var p = Path.Combine(parent, name);
            File.WriteAllBytes(p, Array.Empty<byte>());
            return p;
        }

        // ---------- clipboard ----------
        public static void SetClipboard(IEnumerable<string> paths, bool cut)
        {
            var list = new System.Collections.Specialized.StringCollection(); list.AddRange(paths.ToArray());
            var data = new DataObject();
            data.SetFileDropList(list);
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
            try { Clipboard.SetDataObject(data, true); } catch { }
        }
        public static bool CanPaste() { try { return Clipboard.ContainsFileDropList(); } catch { return false; } }
        public static void Paste(IntPtr hwnd, string folder)
        {
            try
            {
                var data = Clipboard.GetDataObject();
                if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return;
                var files = (string[])data.GetData(DataFormats.FileDrop);
                bool cut = false;
                if (data.GetData("Preferred DropEffect") is MemoryStream ms) { var b = new byte[4]; ms.Read(b, 0, 4); cut = (BitConverter.ToInt32(b, 0) & 2) != 0; }
                if (cut) { if (Move(hwnd, files, folder)) Clipboard.Clear(); }
                else Copy(hwnd, files, folder);
            }
            catch { }
        }

        // ---------- properties ----------
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool SHObjectProperties(IntPtr hwnd, uint type, string obj, string page);
        public static void Properties(IntPtr hwnd, string path) { try { SHObjectProperties(hwnd, 2, path, null); } catch { } }

        // ---------- the real right-click menu ----------
        [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellFolder
        {
            [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string name, ref uint eaten, out IntPtr pidl, ref uint attrs);
            [PreserveSig] int EnumObjects(IntPtr hwnd, int flags, out IntPtr e);
            [PreserveSig] int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int CompareIDs(IntPtr l, IntPtr p1, IntPtr p2);
            [PreserveSig] int CreateViewObject(IntPtr hwnd, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetAttributesOf(uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref uint rgf);
            [PreserveSig] int GetUIObjectOf(IntPtr hwnd, uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref Guid riid, IntPtr reserved, out IntPtr ppv);
            [PreserveSig] int GetDisplayNameOf(IntPtr pidl, uint flags, IntPtr name);
            [PreserveSig] int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out IntPtr pidlOut);
        }
        [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu
        {
            [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint index, uint first, uint last, uint flags);
            [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
            [PreserveSig] int GetCommandString(UIntPtr cmd, uint type, IntPtr reserved, StringBuilder name, uint cch);
        }
        [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu2
        {
            [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint index, uint first, uint last, uint flags);
            [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
            [PreserveSig] int GetCommandString(UIntPtr cmd, uint type, IntPtr reserved, StringBuilder name, uint cch);
            [PreserveSig] int HandleMenuMsg(uint msg, IntPtr w, IntPtr l);
        }
        [ComImport, Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu3
        {
            [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint index, uint first, uint last, uint flags);
            [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
            [PreserveSig] int GetCommandString(UIntPtr cmd, uint type, IntPtr reserved, StringBuilder name, uint cch);
            [PreserveSig] int HandleMenuMsg(uint msg, IntPtr w, IntPtr l);
            [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr w, IntPtr l, out IntPtr result);
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct CMINVOKECOMMANDINFOEX
        {
            public int cbSize; public uint fMask; public IntPtr hwnd; public IntPtr lpVerb;
            [MarshalAs(UnmanagedType.LPStr)] public string lpParameters; [MarshalAs(UnmanagedType.LPStr)] public string lpDirectory;
            public int nShow; public uint dwHotKey; public IntPtr hIcon; [MarshalAs(UnmanagedType.LPStr)] public string lpTitle;
            public IntPtr lpVerbW; [MarshalAs(UnmanagedType.LPWStr)] public string lpParametersW; [MarshalAs(UnmanagedType.LPWStr)] public string lpDirectoryW;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpTitleW; public Native.POINT ptInvoke;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr bc, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);
        [DllImport("shell32.dll")] static extern int SHGetDesktopFolder(out IShellFolder f);
        [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr h);
        [DllImport("user32.dll")] static extern uint TrackPopupMenuEx(IntPtr h, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
        [DllImport("ole32.dll")] static extern void CoTaskMemFree(IntPtr p);

        static readonly Guid IID_IShellFolder = typeof(IShellFolder).GUID, IID_IContextMenu = typeof(IContextMenu).GUID;
        static IContextMenu2 cm2; static IContextMenu3 cm3;

        /// Our own verbs, handled by the Files window instead of the shell (which needs an Explorer view for them).
        public static Func<string, bool> OwnVerb;

        static IShellFolder FolderOf(string folder, IShellFolder desktop)
        {
            if (SHParseDisplayName(folder, IntPtr.Zero, out var pidl, 0, out _) != 0) return null;
            try
            {
                var iid = IID_IShellFolder;
                if (desktop.BindToObject(pidl, IntPtr.Zero, ref iid, out var p) != 0 || p == IntPtr.Zero) return desktop; // the desktop itself
                var f = (IShellFolder)Marshal.GetObjectForIUnknown(p); Marshal.Release(p); return f;
            }
            finally { CoTaskMemFree(pidl); }
        }

        /// Shows Windows' right-click menu for the given items (all in one folder), or for the folder's empty space when items is empty.
        public static void ContextMenu(Window owner, string folder, IList<string> items, Point screen)
        {
            var hwnd = new WindowInteropHelper(owner).Handle;
            if (SHGetDesktopFolder(out var desktop) != 0) return;
            var sf = FolderOf(folder, desktop);
            if (sf == null) return;
            var pidls = new List<IntPtr>();
            IntPtr pcm = IntPtr.Zero, menu = IntPtr.Zero;
            HwndSource src = null; HwndSourceHook hook = null;
            try
            {
                var iid = IID_IContextMenu;
                if (items.Count > 0)
                {
                    foreach (var it in items)
                    {
                        uint eaten = 0, attrs = 0;
                        string name = Path.GetFileName(it.TrimEnd('\\'));
                        if (string.IsNullOrEmpty(name)) name = it;
                        if (sf.ParseDisplayName(hwnd, IntPtr.Zero, name, ref eaten, out var p, ref attrs) == 0) pidls.Add(p);
                    }
                    if (pidls.Count == 0 || sf.GetUIObjectOf(hwnd, (uint)pidls.Count, pidls.ToArray(), ref iid, IntPtr.Zero, out pcm) != 0) return;
                }
                else if (sf.CreateViewObject(hwnd, ref iid, out pcm) != 0) return;

                var cm = (IContextMenu)Marshal.GetObjectForIUnknown(pcm);
                cm2 = cm as IContextMenu2; cm3 = cm as IContextMenu3;
                menu = CreatePopupMenu();
                const uint CMF_NORMAL = 0, CMF_EXPLORE = 0x4, CMF_CANRENAME = 0x10, CMF_EXTENDEDVERBS = 0x100;
                uint flags = CMF_NORMAL | CMF_EXPLORE | CMF_CANRENAME | (System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift) ? CMF_EXTENDEDVERBS : 0);
                cm.QueryContextMenu(menu, 0, 1, 0x7FFF, flags);

                src = HwndSource.FromHwnd(hwnd);
                hook = (IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
                {
                    if (msg == 0x117 || msg == 0x2B || msg == 0x2C || msg == 0x120)
                    {
                        try
                        {
                            if (cm3 != null && cm3.HandleMenuMsg2((uint)msg, w, l, out var r) == 0) { handled = true; return r; }
                            if (cm2 != null && cm2.HandleMenuMsg((uint)msg, w, l) == 0) { handled = true; return IntPtr.Zero; }
                        }
                        catch { }
                    }
                    return IntPtr.Zero;
                };
                src?.AddHook(hook);
                uint cmd = TrackPopupMenuEx(menu, 0x100 | 0x2, (int)screen.X, (int)screen.Y, hwnd, IntPtr.Zero);
                if (cmd == 0) return;

                var verb = new StringBuilder(256);
                try { cm.GetCommandString((UIntPtr)(cmd - 1), 4, IntPtr.Zero, verb, 256); } catch { }
                if (OwnVerb != null && verb.Length > 0 && OwnVerb(verb.ToString().ToLowerInvariant())) return;

                var info = new CMINVOKECOMMANDINFOEX
                {
                    cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(), fMask = 0x4000 | 0x20000000, hwnd = hwnd,
                    lpVerb = (IntPtr)(cmd - 1), lpVerbW = (IntPtr)(cmd - 1), nShow = 1, lpDirectoryW = folder,
                    ptInvoke = new Native.POINT { x = (int)screen.X, y = (int)screen.Y }
                };
                cm.InvokeCommand(ref info);
            }
            catch { }
            finally
            {
                if (hook != null) src?.RemoveHook(hook);
                cm2 = null; cm3 = null;
                if (menu != IntPtr.Zero) DestroyMenu(menu);
                foreach (var p in pidls) CoTaskMemFree(p);
                if (pcm != IntPtr.Zero) Marshal.Release(pcm);
            }
        }
    }

    /// File icons and picture / video thumbnails, made on a background thread so folders open instantly.
    internal static class FileIcons
    {
        static readonly Dictionary<string, ImageSource> byExt = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static readonly ConcurrentDictionary<string, ImageSource> thumbs = new ConcurrentDictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> own = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".url", ".appref-ms", ".msc", ".cpl", ".scr" };
        static readonly HashSet<string> thumbable = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff", ".mp4", ".mkv", ".mov", ".avi", ".wmv", ".webm", ".m4v", ".pdf", ".psd", ".svg", ".mp3", ".flac", ".m4a" };
        static readonly BlockingCollection<(string path, int px, Action<ImageSource> done)> queue = new BlockingCollection<(string, int, Action<ImageSource>)>();
        static Thread worker;

        /// The file's icon right away (shared per file type).
        public static ImageSource Get(string path, int px)
        {
            string ext = Path.GetExtension(path);
            string key = (own.Contains(ext) || ext.Length == 0 ? path : ext) + "|" + px;
            lock (byExt)
            {
                if (byExt.TryGetValue(key, out var img)) return img;
                img = Icons.Load(path, px, 0x4);
                byExt[key] = img;
                return img;
            }
        }

        public static bool HasThumb(string path) => thumbable.Contains(Path.GetExtension(path));

        /// A real preview for pictures, videos, PDFs and music art; the callback runs on the UI thread.
        public static void Thumb(string path, int px, Action<ImageSource> done)
        {
            string key = path + "|" + px;
            if (thumbs.TryGetValue(key, out var t)) { if (t != null) done(t); return; }
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            Start();
            queue.Add((path, px, img => ui.BeginInvoke(new Action(() => { if (img != null) done(img); }))));
        }

        static void Start()
        {
            if (worker != null) return;
            worker = new Thread(() =>
            {
                foreach (var job in queue.GetConsumingEnumerable())
                {
                    string key = job.path + "|" + job.px;
                    if (!thumbs.TryGetValue(key, out var img))
                    {
                        img = Icons.Load(job.path, job.px, 0x8);
                        thumbs[key] = img;
                    }
                    try { job.done(img); } catch { }
                }
            }) { IsBackground = true, Name = "thumbnails" };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }
    }
}
