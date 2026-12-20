using System.Linq;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace Island
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--restore-taskbar") { Taskbar.Restore(); return; }
            if (args.Length > 1 && args[0] == "--icon-preview") { IconArt.SavePreview(args[1]); return; }
            // elevated helper for "Use Island icons in Windows": the PC-wide folder and drive icons
            if (args.Length > 2 && args[0] == "--shell-icons")
            {
                try { if (args[1] == "apply") WindowsIcons.ApplyShell(args[2]); else WindowsIcons.RestoreShell(args[2]); }
                catch { Environment.Exit(1); }
                return;
            }
            // used by uninstall.ps1: put every Windows icon back the way it was
            if (args.Length > 1 && args[0] == "--windows-icons" && args[1] == "restore")
            {
                try { WindowsIcons.RestoreUser(); } catch { }
                if (WindowsIcons.AdminApplied) WindowsIcons.RunElevated("restore");
                try { var st = Settings.Load(); st.WindowsIcons = false; st.Save(); } catch { }
                return;
            }
            // same as ticking "Use Island icons in Windows" (run it while the app is closed)
            if (args.Length > 1 && args[0] == "--windows-icons" && args[1] == "apply")
            {
                WindowsIcons.ApplyUser();
                WindowsIcons.RunElevated("apply");
                var st = Settings.Load(); st.WindowsIcons = true; st.Save();
                return;
            }
            // a folder opened in Windows: hand it to the running app, or open the Files window on its own
            if (args.Length > 0 && args[0] == "--files")
            {
                string path = args.Length > 1 ? args[1] : null;
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ISLAND_FILES_TEST")) && FilesPipe.Send(path)) return;   // tests run their own window
                var fapp = new Application { ShutdownMode = ShutdownMode.OnLastWindowClose };
                fapp.Startup += (s, e) => FilesWindow.Open(path);
                fapp.Run();
                return;
            }
            // used by uninstall.ps1 and the dock menu: folders open in File Explorer again
            if (args.Length > 1 && args[0] == "--files-integration") { FilesIntegration.Apply(args[1] == "on"); return; }
            if (args.Length > 1 && args[0] == "--media-test") { MediaTest(args[1]).GetAwaiter().GetResult(); return; }
            if (args.Length > 0 && args[0] == "--notifdb-test")
            {
                var sb = new System.Text.StringBuilder();
                try
                {
                    var src = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");
                    sb.AppendLine("exists " + File.Exists(src));
                    using var con = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + src + ";Mode=ReadOnly");
                    con.Open();
                    using (var c = con.CreateCommand()) { c.CommandText = "select name, sql from sqlite_master where type='table'"; using var r = c.ExecuteReader(); while (r.Read()) sb.AppendLine(r.GetString(0) + ": " + (r.IsDBNull(1) ? "" : r.GetString(1))); }
                    using (var c = con.CreateCommand()) { c.CommandText = "select n.Id, n.Type, h.PrimaryId, substr(cast(n.Payload as text),1,600) from Notification n join NotificationHandler h on h.RecordId = n.HandlerId order by n.Id desc limit 6"; using var r = c.ExecuteReader(); while (r.Read()) sb.AppendLine($"{r.GetValue(0)} {r.GetValue(1)} {r.GetValue(2)}\n  {r.GetValue(3)}"); }
                    var l = Windows.UI.Notifications.Management.UserNotificationListener.Current;
                    foreach (var n in l.GetNotificationsAsync(Windows.UI.Notifications.NotificationKinds.Toast).AsTask().GetAwaiter().GetResult().AsEnumerable().OrderByDescending(x => x.Id).Take(6))
                        sb.AppendLine("listener " + n.Id + " " + n.AppInfo?.AppUserModelId);
                }
                catch (Exception ex) { sb.AppendLine("error " + ex.Message); }
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "notifdb-test.txt"), sb.ToString());
                return;
            }
            if (args.Length > 0 && args[0] == "--notif-test")
            {
                string r;
                try
                {
                    var l = Windows.UI.Notifications.Management.UserNotificationListener.Current;
                    r = "status=" + l.GetAccessStatus();
                    r += " request=" + l.RequestAccessAsync().AsTask().GetAwaiter().GetResult();
                    var n = l.GetNotificationsAsync(Windows.UI.Notifications.NotificationKinds.Toast).AsTask().GetAwaiter().GetResult();
                    r += " count=" + n.Count;
                }
                catch (Exception ex) { r = "error " + ex.GetType().Name + ": " + ex.Message; }
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "notif-test.txt"), r);
                return;
            }
            using var mutex = new Mutex(true, "IslandDock.SingleInstance", out bool first);
            if (!first) return;
            // hide the Windows taskbar before anything else loads, so it doesn't sit on screen while the app starts
            try { if (Settings.Load().HideWindowsTaskbar) Taskbar.Hide(); } catch { }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var shell = new Shell(app);
            app.Startup += (s, e) => shell.Start();
            app.Run();
        }

        /// Diagnostic: run one media command the way the island's buttons do, and record whether the player's sound stopped or started.
        static async System.Threading.Tasks.Task MediaTest(string cmd)
        {
            var log = Path.Combine(AppContext.BaseDirectory, "media-test.txt");
            var m = new Media(Settings.Load());
            await m.Init(); await m.Poll();
            string Line(string tag) => $"{tag}: session={m.HasSession} app={m.App} title={m.Title} playing={m.Playing} video={m.IsVideo} seek={m.CanSeek} vlcBasic={m.VlcCanUpgrade} peak={(m.Pid != 0 ? AppAudio.Peak(m.Pid) : -1)}";
            string before = Line("before");
            if (cmd == "toggle") m.Toggle(); else if (cmd == "next") m.Next(); else if (cmd == "prev") m.Prev(); else if (cmd == "fwd") m.Skip(10);
            await System.Threading.Tasks.Task.Delay(2500);
            await m.Poll();
            File.WriteAllText(log, before + Environment.NewLine + Line("after "));
        }
    }

    /// Owns the three windows and the one-second heartbeat.
    internal class Shell
    {
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Native.RECT r);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);

        readonly Application app;
        readonly Settings settings = Settings.Current = Settings.Load();
        readonly Stats stats = new Stats();
        readonly Media media;
        IslandWindow island; DockWindow dock; PanelWindow panel;
        Notifications notes; int ticks;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        bool hiddenForFullscreen;

        public Shell(Application app) { this.app = app; media = new Media(settings); }

        public async void Start()
        {
            app.DispatcherUnhandledException += (s, e) => { Log(e.Exception); e.Handled = true; };
            // A crash brings the Windows taskbar back so you are never left without one.
            // Shutting down or signing out keeps it hidden, so it stays gone on the next start.
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Log(e.ExceptionObject as Exception); Cleanup(true); };
            app.SessionEnding += (s, e) => { sessionEnding = true; Cleanup(false); };
            AppDomain.CurrentDomain.ProcessExit += (s, e) => Cleanup(false);
            Settings.ApplyStartup(settings.StartWithWindows);
            FilesWindow.Settings = settings;
            FilesPipe.Serve(app.Dispatcher);
            if (settings.FilesOpenFolders) FilesIntegration.Apply(true);
            WinKey.WinE = () => { if (!settings.FilesReplaceExplorer) return false; app.Dispatcher.BeginInvoke(new Action(() => FilesWindow.Open("home"))); return true; };

            Power.Sample(); stats.Sample();
            island = new IslandWindow(media, stats, settings);
            panel = new PanelWindow(stats, media);
            dock = new DockWindow(settings, () => panel.IsVisible);
            dock.ClockClicked += () => panel.Toggle(dock.PillScreenRect());
            dock.QuitRequested += Quit;
            dock.ScreenChanged += s => island.MoveToScreen(s);
            island.ControlCentreRequested += () => panel.Toggle(dock.PillScreenRect());
            WinKey.Key = (vk, win) =>
            {
                // Win+1…9 open the dock's apps while the Windows taskbar is hidden
                if (win && vk >= 0x31 && vk <= 0x39 && Taskbar.Hidden)
                { app.Dispatcher.BeginInvoke(new Action(() => dock.ActivateNumber(vk - 0x30))); return true; }
                if (!settings.ReplaceWindowsFlyouts) return false;
                Action act = null;
                if (win)
                {
                    if (vk == 0x41) act = () => panel.Toggle(dock.PillScreenRect());      // Win+A: Control Centre
                    else if (vk == 0x4E) act = island.ToggleNotifications;               // Win+N: notifications
                    else if (vk == 0x52) act = RunBox.Toggle;                             // Win+R: our Run box
                    else if (vk == 0x58) act = QuickLinkMenu.Toggle;                      // Win+X: quick links
                }
                else switch (vk)
                {
                    // volume keys: 2% a press like Windows; the island shows the level
                    case 0xAF: act = () => { Audio.Muted = false; Audio.Volume = Math.Round(Audio.Volume * 50 + 1) / 50; }; break;
                    case 0xAE: act = () => { Audio.Volume = Math.Round(Audio.Volume * 50 - 1) / 50; }; break;
                    case 0xAD: act = () => Audio.Muted = !Audio.Muted; break;
                    // media keys, only when there's something playing we can drive (else Windows handles them)
                    case 0xB3: if (media.HasSession) act = media.Toggle; break;
                    case 0xB0: if (media.HasSession) act = media.Next; break;
                    case 0xB1: if (media.HasSession) act = media.Prev; break;
                }
                if (act == null) return false;
                app.Dispatcher.BeginInvoke(new Action(() => { try { act(); } catch { } }));
                return true;
            };
            notes = new Notifications(settings);
            notes.Arrived += t => { if (settings.IslandToasts && !settings.DoNotDisturb) island.ShowToast(t); };
            island.Notes = notes;
            notes.Changed += island.NotesChanged;
            dock.ToastsToggled += on => { if (!on) notes.RestoreWindowsBanners(); };
            dock.TaskbarToggleRequested += () =>
            {
                if (Taskbar.Hidden) Taskbar.Restore(); else Taskbar.Hide();
                settings.HideWindowsTaskbar = Taskbar.Hidden; settings.Save();
            };
            SettingsWindow.Quit = Quit;
            SettingsWindow.DockPutBack = dock.PutBack; SettingsWindow.IslandPutBack = island.PutBack;
            SettingsWindow.ToastsToggled = on => { if (!on) notes.RestoreWindowsBanners(); };
            SettingsWindow.RestoreBanners = () => { settings.IslandToasts = false; settings.Save(); notes.RestoreWindowsBanners(); };
            SettingsWindow.TaskbarToggle = () =>
            {
                if (Taskbar.Hidden) Taskbar.Restore(); else Taskbar.Hide();
                settings.HideWindowsTaskbar = Taskbar.Hidden; settings.Save();
            };
            if (settings.HideWindowsTaskbar) Taskbar.Hide();
            Taskbar.Enforce();
            CheckForUpdate();
            if (!settings.Welcomed) { settings.Welcomed = true; settings.Save(); app.Dispatcher.BeginInvoke(new Action(() => SettingsWindow.Open("general")), DispatcherPriority.ApplicationIdle); }
            dock.Tick(); island.Tick();
            dock.Show(); island.Show();
            if (Environment.GetCommandLineArgs().Length > 1 && Environment.GetCommandLineArgs()[1] == "--show-panel") { panel.StayOpen = true; panel.Toggle(dock.PillScreenRect()); }
            if (Environment.GetCommandLineArgs().Length > 1 && Environment.GetCommandLineArgs()[1] == "--run") app.Dispatcher.BeginInvoke(new Action(RunBox.Toggle), DispatcherPriority.ApplicationIdle);
            if (Environment.GetCommandLineArgs().Length > 1 && Environment.GetCommandLineArgs()[1] == "--quick-links") app.Dispatcher.BeginInvoke(new Action(QuickLinkMenu.Toggle), DispatcherPriority.ApplicationIdle);
            if (Environment.GetCommandLineArgs().Length > 1 && Environment.GetCommandLineArgs()[1] == "--toast-test")
                {
                    var demo = new Toast { App = "Island & Dock", Aumid = null, When = DateTime.Now, Title = "Notifications look like this", Body = "Click to open what it is about. Reply, use its buttons, or hover for more.", Attribution = "preview", AppIcon = Icons.Get("shell:AppsFolder\\Chrome", 64) };
                    demo.Inputs.Add(new ToastInput { Id = "reply", Placeholder = "Type a reply" });
                    demo.Actions.Add(new ToastAction { Content = "Send", InputId = "reply", Type = "dismiss" });
                    demo.Actions.Add(new ToastAction { Content = "Mark as read", Type = "dismiss" });
                    demo.Actions.Add(new ToastAction { Content = "Open", Type = "dismiss" });
                    island.ShowToast(demo);
                }
            if (Environment.GetCommandLineArgs().Length > 2) { if (Environment.GetCommandLineArgs()[2] == "wifi") panel.OpenWifi(); else if (Environment.GetCommandLineArgs()[2] == "bt") panel.OpenBt(); }

            Prof.Start();
            timer.Tick += async (s, e) =>
            {
                Prof.Time("power+stats", () => { Power.Sample(); stats.Sample(); });
                var t0 = Prof.Now; await media.Poll(); Prof.Add("media.Poll", t0);
                Prof.Time("island.Tick", island.Tick); Prof.Time("dock.Tick", dock.Tick); Prof.Time("island.KeepOnTop", island.KeepOnTop);
                if (panel.IsVisible) panel.Refresh(false);
                if (settings.HideWindowsTaskbar) Prof.Time("Taskbar.Enforce", Taskbar.Enforce);
                Prof.Time("CheckFullscreen", CheckFullscreen);
                Prof.Time("Parking.Check", Parking.Check);
                if (++ticks % 2 == 0) { t0 = Prof.Now; await notes.Poll(); Prof.Add("notes.Poll", t0); }
            };
            timer.Start();
            await media.Init();
            await Radios.Load();
            await notes.Init();
            await notes.Poll();
            if (Environment.GetCommandLineArgs().Length > 1 && Environment.GetCommandLineArgs()[1] == "--expand-test") { await media.Poll(); island.Tick(); island.ExpandForTest(Environment.GetCommandLineArgs().Length > 2 ? Environment.GetCommandLineArgs()[2] : null); }
            // screenshots for the README: the windows save themselves as PNGs a few seconds after start
            if (Demo.ShotDir != null)
            {
                var shot = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                shot.Tick += (s, e) =>
                {
                    shot.Stop();
                    Demo.Save(island, "island"); Demo.Save(dock, "dock");
                    foreach (var w in FilesWindow.All.ToList()) Demo.Save(w, "files");
                };
                shot.Start();
            }
            if (panel.IsVisible) panel.Refresh(true);
        }

        void CheckFullscreen()
        {
            var fg = Native.GetForegroundWindow();
            bool full = false;
            if (fg != IntPtr.Zero && GetWindowRect(fg, out var r))
            {
                var cls = new System.Text.StringBuilder(64); Native.GetClassName(fg, cls, 64);
                string c = cls.ToString();
                if (c != "Progman" && c != "WorkerW" && c != "Shell_TrayWnd")
                    full = r.left <= 0 && r.top <= 0 && r.right >= GetSystemMetrics(0) && r.bottom >= GetSystemMetrics(1);
            }
            if (full == hiddenForFullscreen) return;
            hiddenForFullscreen = full;
            // The island stays over full-screen apps (hide it into a bar from its menu); the dock appears on demand.
        }

        void Quit()
        {
            Cleanup(true);
            app.Shutdown();
        }

        int cleaned;
        bool sessionEnding;
        void Cleanup(bool restoreTaskbar)
        {
            if (Interlocked.Exchange(ref cleaned, 1) == 1) return;
            try { Taskbar.Release(); } catch { }
            try { Parking.ReleaseAll(); } catch { }
            try { WinKey.Stop(); } catch { }
            if (restoreTaskbar && !sessionEnding) try { if (Taskbar.Hidden) Taskbar.Restore(); } catch { }
            // quitting gives apps their normal Windows notification banners back
            if (restoreTaskbar && !sessionEnding) try { notes?.RestoreWindowsBanners(); } catch { }
        }

        /// Once a day, a minute after start: a quiet banner in the island when a newer release is on GitHub.
        async void CheckForUpdate()
        {
            try
            {
                await System.Threading.Tasks.Task.Delay(TimeSpan.FromMinutes(1));
                if ((DateTime.Now - settings.LastUpdateCheck).TotalHours < 20) return;
                settings.LastUpdateCheck = DateTime.Now; settings.Save();
                var r = await Updates.Latest();
                if (r == null || !r.Value.newer || settings.SkippedUpdate == r.Value.tag) return;
                settings.SkippedUpdate = r.Value.tag; settings.Save();   // tell once per release
                island.ShowToast(new Toast { App = "Island & Dock", When = DateTime.Now, Title = "Update available: " + r.Value.tag, Body = "Open Settings › About from the dock to get it." });
            }
            catch { }
        }

        static void Log(Exception ex)
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IslandDock");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "log.txt"), DateTime.Now + " " + ex + Environment.NewLine);
            }
            catch { }
        }
    }
}
