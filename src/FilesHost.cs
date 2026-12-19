using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Island
{
    /// Makes folders opened anywhere in Windows (double-click on the desktop, links, "Open folder" buttons)
    /// open in the Files window. Only this user's settings change, and turning it off puts back exactly what was there.
    /// Special places (Recycle Bin, Control Panel, Network) still open in File Explorer.
    internal static class FilesIntegration
    {
        const string Verb = "IslandFiles";
        static readonly string[] Classes = { @"Software\Classes\Directory\shell", @"Software\Classes\Drive\shell" };
        const string Backup = @"Software\IslandDock\FilesIntegration";

        public static void Apply(bool on)
        {
            try
            {
                using var bk = Registry.CurrentUser.CreateSubKey(Backup);
                foreach (var cls in Classes)
                {
                    string name = cls.Contains("Drive") ? "Drive" : "Directory";
                    using var shell = Registry.CurrentUser.CreateSubKey(cls);
                    if (on)
                    {
                        // remember the default verb that was there before (usually none)
                        var cur = shell.GetValue("") as string;
                        if (cur != Verb && bk.GetValue(name) == null) bk.SetValue(name, cur ?? "<none>");
                        shell.SetValue("", Verb);
                        using var v = shell.CreateSubKey(Verb);
                        v.SetValue("", "Open in Files");
                        v.SetValue("Icon", "\"" + Environment.ProcessPath + "\"");
                        using var c = v.CreateSubKey("command");
                        c.SetValue("", "\"" + Environment.ProcessPath + "\" --files \"%1\"");
                    }
                    else
                    {
                        shell.DeleteSubKeyTree(Verb, false);
                        var prev = bk.GetValue(name) as string;
                        if ((shell.GetValue("") as string) == Verb)
                        {
                            if (prev == null || prev == "<none>") shell.DeleteValue("", false); else shell.SetValue("", prev);
                        }
                        bk.DeleteValue(name, false);
                    }
                }
            }
            catch { }
            SHChangeNotify(0x08000000, 0x1000, IntPtr.Zero, IntPtr.Zero);
        }
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);

        public static bool IsOn
        {
            get { try { using var k = Registry.CurrentUser.OpenSubKey(Classes[0]); return (k?.GetValue("") as string) == Verb; } catch { return false; } }
        }
    }

    /// One Island process opens every Files window: a second launch (from a folder double-click) hands its folder over a pipe.
    internal static class FilesPipe
    {
        static string Name => "IslandDock.Files." + Environment.UserName;
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        public static void Serve(Dispatcher ui)
        {
            var t = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        using var s = new NamedPipeServerStream(Name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None);
                        s.WaitForConnection();
                        using var r = new StreamReader(s);
                        var path = r.ReadLine();
                        ui.BeginInvoke(new Action(() => FilesWindow.Open(string.IsNullOrWhiteSpace(path) ? null : path)));
                    }
                    catch { Thread.Sleep(500); }
                }
            }) { IsBackground = true, Name = "files-pipe" };
            t.Start();
        }

        public static bool Send(string path)
        {
            try
            {
                using var c = new NamedPipeClientStream(".", Name, PipeDirection.Out);
                c.Connect(400);
                AllowSetForegroundWindow(-1);
                using var w = new StreamWriter(c) { AutoFlush = true };
                w.WriteLine(path ?? "");
                return true;
            }
            catch { return false; }
        }
    }
}
