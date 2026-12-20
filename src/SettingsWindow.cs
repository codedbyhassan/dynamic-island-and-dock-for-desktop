using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Island
{
    /// The app's own settings, in the same look as the Control Centre (replaces editing settings.json by hand).
    internal class SettingsWindow : Window
    {
        public static Action TaskbarToggle, Quit, RestoreBanners, DockPutBack, IslandPutBack;
        public static Action<bool> ToastsToggled;
        static SettingsWindow open;

        readonly Settings st;
        readonly StackPanel nav = new StackPanel(), content = new StackPanel();
        readonly ScrollViewer scroll;
        readonly Dictionary<string, Border> navItems = new Dictionary<string, Border>();
        string current;

        const string Bg = "#F2161618", Side = "#0DFFFFFF", Row = "#0FFFFFFF", Line = "#14FFFFFF";
        const string GGeneral = "M4 7h10M18 7h2M4 17h4M12 17h8M16 5v4M10 15v4",
            GDock = "M3 15h18v5H3zM6 17.5h.01M10 17.5h.01M14 17.5h.01", GFiles = "M3 6a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z",
            GInfo = "M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20zM12 16v-5M12 8h.01", GPlus = "M12 5v14M5 12h14", GUp = "M6 15l6-6 6 6", GDown = "M6 9l6 6 6-6",
            GTrash = "M4 7h16M10 11v6M14 11v6M6 7l1 13h10l1-13M9 7V4h6v3";

        public static void Open(string section = null)
        {
            if (open == null) { open = new SettingsWindow(Settings.Current ?? Settings.Load()); open.Closed += (s, e) => open = null; open.Show(); }
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            open.Go(section ?? open.current ?? "general");
        }

        SettingsWindow(Settings st)
        {
            this.st = st;
            Title = "Island & Dock settings"; Width = 760; Height = 560; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.CanMinimize;
            FontFamily = UI.Font; ShowInTaskbar = true;
            try { Icon = IconArt.Get("app", 64); } catch { }

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            // sidebar
            var side = new DockPanel { Background = UI.Br(Side) };
            var brand = new StackPanel { Margin = new Thickness(18, 20, 18, 18) };
            brand.Children.Add(UI.Text("Island & Dock", 16, UI.White, true));
            brand.Children.Add(UI.Text("Settings", 11, UI.Grey));
            DockPanel.SetDock(brand, Dock.Top); side.Children.Add(brand);
            nav.Margin = new Thickness(10, 0, 10, 10);
            Nav("general", "General", GGeneral); Nav("dock", "Dock", GDock); Nav("files", "Files", GFiles);
            Nav("notifications", "Notifications", Glyph.Bell); Nav("about", "About", GInfo);
            side.Children.Add(nav);
            grid.Children.Add(side);

            // content
            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningMode = PanningMode.VerticalOnly, Content = content, Padding = new Thickness(26, 14, 22, 22) };
            var close = UI.RoundButton(Glyph.Close, "#00000000", UI.Grey, 30, Close, "Close");
            var min = UI.RoundButton("M6 12h12", "#00000000", UI.Grey, 30, () => WindowState = WindowState.Minimized, "Minimise");
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 10, 0) };
            bar.Children.Add(min); bar.Children.Add(close);
            var right = new DockPanel();
            DockPanel.SetDock(bar, Dock.Top); right.Children.Add(bar); right.Children.Add(scroll);
            Grid.SetColumn(right, 1); grid.Children.Add(right);

            var root = new Border
            {
                CornerRadius = new CornerRadius(16), Background = UI.Br(Bg), BorderBrush = UI.Br("#22FFFFFF"), BorderThickness = new Thickness(1),
                Child = grid, ClipToBounds = true, Margin = new Thickness(12),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.45 }
            };
            Content = root;
            // drag the window from empty space only: DragMove swallows the button-up, so starting it over a tab,
            // switch or button would stop that control from ever getting its click
            root.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ButtonState != MouseButtonState.Pressed || OverControl(e.OriginalSource as DependencyObject)) return;
                try { DragMove(); } catch { }
            };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
        }

        static bool OverControl(DependencyObject d)
        {
            for (; d != null; d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            {
                if (d is TextBox || d is System.Windows.Controls.Primitives.ButtonBase || d is System.Windows.Controls.Primitives.ScrollBar) return true;
                if (d is FrameworkElement fe && fe.Cursor == Cursors.Hand) return true;
            }
            return false;
        }

        void Nav(string key, string text, string glyph)
        {
            var ic = UI.Icon(glyph, UI.Grey, 16); ic.Margin = new Thickness(0, 0, 12, 0);
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(ic); sp.Children.Add(UI.Text(text, 13, UI.White));
            var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 1, 0, 1), Background = UI.Br("#00000000"), Cursor = Cursors.Hand, Child = sp };
            System.Windows.Automation.AutomationProperties.SetName(b, text);
            b.MouseEnter += (s, e) => { if (current != key) b.Background = UI.Br("#0FFFFFFF"); };
            b.MouseLeave += (s, e) => { if (current != key) b.Background = UI.Br("#00000000"); };
            b.MouseLeftButtonUp += (s, e) => Go(key);
            navItems[key] = b; nav.Children.Add(b);
        }

        void Go(string key)
        {
            if (!navItems.ContainsKey(key)) key = "general";
            current = key;
            foreach (var kv in navItems) kv.Value.Background = UI.Br(kv.Key == key ? "#1F0A84FF" : "#00000000");
            content.Children.Clear();
            switch (key)
            {
                case "general": General(); break;
                case "dock": DockPage(); break;
                case "files": FilesPage(); break;
                case "notifications": NotificationsPage(); break;
                case "about": About(); break;
            }
            scroll.ScrollToTop();
            if (SystemParameters.ClientAreaAnimation)
            {
                var t = new TranslateTransform(0, 10); content.RenderTransform = t;
                var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
                content.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
            }
        }

        // ================= pages =================
        void General()
        {
            Heading("General", "How Island & Dock fits into Windows.");
            Group(
                Toggle("Start with Windows", "Open the island and dock when you sign in.", st.StartWithWindows, v => { st.StartWithWindows = v; Save(); Settings.ApplyStartup(v); }),
                Toggle("Hide the Windows taskbar", "The dock takes its place. Quitting the app always brings the taskbar back.", Taskbar.Hidden, v => { if (v != Taskbar.Hidden) TaskbarToggle?.Invoke(); }),
                Toggle("Use the island for volume and media keys", "Also Win+A (Control Centre) and Win+N (notifications), instead of Windows' own pop-ups.", st.ReplaceWindowsFlyouts, v => { st.ReplaceWindowsFlyouts = v; Save(); }));
            Label("Notifications");
            Group(
                Toggle("Show notifications in the island", "Banners drop down from the island. Turned off, Windows shows its own again.", st.IslandToasts, v => { st.IslandToasts = v; Save(); ToastsToggled?.Invoke(v); }),
                Toggle("Focus", "Keep notification banners quiet. They still collect in the Notifications tab.", st.DoNotDisturb, v => { st.DoNotDisturb = v; Save(); }));
            Label("Appearance");
            Group(Toggle("Use Island icons in Windows", "Folder-style icons on File Explorer's folders, drives and desktop items. Drives and plain folders ask for admin once.", st.WindowsIcons, async v =>
            {
                try
                {
                    if (v) WindowsIcons.ApplyUser(); else WindowsIcons.RestoreUser();
                    if (v || WindowsIcons.AdminApplied) await Task.Run(() => WindowsIcons.RunElevated(v ? "apply" : "restore"));
                    st.WindowsIcons = v; Save();
                }
                catch { }
            }));
        }

        void DockPage()
        {
            Heading("Dock", "Pinned apps and how the dock behaves.");
            Group(Toggle("Keep the dock on screen", "Off: it slides away and comes back when the mouse reaches the bottom edge.", !st.DockAutoHide, v => { st.DockAutoHide = !v; Save(); }));
            Label("Position");
            content.Children.Add(Note("Drag the dock by its background, or the island by its pill, to put each anywhere on the screen. They move separately and stay where you leave them."));
            var putBack = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
            var b1 = Button("Put the dock back", Glyph.Reset, () => DockPutBack?.Invoke()); b1.Margin = new Thickness(0, 0, 8, 8);
            var b2 = Button("Put the island back", Glyph.Reset, () => IslandPutBack?.Invoke()); b2.Margin = new Thickness(0, 0, 8, 8);
            putBack.Children.Add(b1); putBack.Children.Add(b2); content.Children.Add(putBack);
            Label("Pinned apps");
            var list = new StackPanel();
            void Fill()
            {
                list.Children.Clear();
                for (int i = 0; i < st.Pinned.Count; i++)
                {
                    var p = st.Pinned[i]; int idx = i;
                    ImageSource img = null;
                    try { img = !string.IsNullOrEmpty(p.Icon) ? Icons.Get(p.Icon, 48) : Icons.Get(p.Launch, 48); } catch { }
                    var icon = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = UI.Br(img == null ? UI.Track : "#00000000"), Margin = new Thickness(0, 0, 12, 0), Child = img != null ? new Image { Source = img } : (UIElement)UI.Icon(GDock, UI.Grey, 14) };
                    var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    texts.Children.Add(UI.Text(p.Name ?? "App", 13, UI.White, true));
                    texts.Children.Add(UI.Text(p.Launch ?? "", 10, UI.Grey));
                    var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    if (idx > 0) btns.Children.Add(UI.RoundButton(GUp, "#00000000", UI.Grey, 28, () => { Swap(idx, idx - 1); Fill(); }, "Move left"));
                    if (idx < st.Pinned.Count - 1) btns.Children.Add(UI.RoundButton(GDown, "#00000000", UI.Grey, 28, () => { Swap(idx, idx + 1); Fill(); }, "Move right"));
                    btns.Children.Add(UI.RoundButton(GTrash, "#00000000", UI.Red, 28, () => { st.Pinned.RemoveAt(idx); Save(); Fill(); }, "Unpin"));
                    var dp = new DockPanel();
                    DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(btns, Dock.Right);
                    dp.Children.Add(icon); dp.Children.Add(btns); dp.Children.Add(texts);
                    list.Children.Add(RowBox(dp, i > 0));
                }
                if (st.Pinned.Count == 0) list.Children.Add(RowBox(Note("Nothing pinned. Add an app, or right-click one in the dock and pin it."), false));
            }
            void Swap(int a, int b) { var t = st.Pinned[a]; st.Pinned[a] = st.Pinned[b]; st.Pinned[b] = t; Save(); }
            Fill();
            content.Children.Add(Box(list));
            content.Children.Add(Button("Add an app…", GPlus, () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Pick an app to pin", Filter = "Apps and shortcuts|*.exe;*.lnk;*.url;*.appref-ms|All files|*.*", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) };
                if (dlg.ShowDialog(this) != true) return;
                st.Pinned.Add(new PinnedApp { Name = Path.GetFileNameWithoutExtension(dlg.FileName), Launch = dlg.FileName });
                Save(); Fill();
            }));
        }

        void FilesPage()
        {
            Heading("Files", "The Files window, Island's own File Explorer. Changes apply to windows you open next.");
            Group(
                Toggle("Open folders in Files", "File Explorer, Win+E and folders opened anywhere in Windows use the Files window.", st.FilesReplaceExplorer, v => { st.FilesReplaceExplorer = st.FilesOpenFolders = v; Save(); FilesIntegration.Apply(v); }),
                Toggle("Show file extensions", "Like .pdf and .jpg after the name.", st.FilesExtensions, v => { st.FilesExtensions = v; Save(); }),
                Toggle("Show hidden files", "Files and folders Windows marks as hidden.", st.FilesHidden, v => { st.FilesHidden = v; Save(); }),
                Toggle("Details pane", "Show the selected item's details on the right.", st.FilesDetailsPane, v => { st.FilesDetailsPane = v; Save(); }));
            Group(Toggle("Ask where to save downloads", "When a download finishes, choose its name and folder in the island's Save box. Turn off \"Ask where to save each file\" in your browser so you don't get two.", st.AskWhereToSave, v => { st.AskWhereToSave = v; Save(); }));
            Label("Look");
            Group(
                Choice("Style", new[] { ("dashboard", "Dashboard"), ("midnight", "Midnight"), ("minimal", "Minimal") }, st.FilesStyle, v => { st.FilesStyle = v; Save(); }),
                Choice("Theme", new[] { ("system", "System"), ("light", "Light"), ("dark", "Dark") }, st.FilesTheme, v => { st.FilesTheme = v; Save(); }),
                Choice("View", new[] { ("icons", "Icons"), ("list", "List"), ("details", "Details"), ("gallery", "Gallery") }, st.FilesView, v => { st.FilesView = v; Save(); }));
        }

        void NotificationsPage()
        {
            Heading("Notifications", "Apps you've muted don't drop down from the island. They still show in the Notifications tab.");
            var list = new StackPanel();
            void Fill()
            {
                list.Children.Clear();
                for (int i = 0; i < st.MutedApps.Count; i++)
                {
                    var a = st.MutedApps[i];
                    string name = a.Contains('!') ? a.Substring(a.LastIndexOf('!') + 1) : a;
                    if (name.Contains('\\')) name = Path.GetFileNameWithoutExtension(name);
                    var dp = new DockPanel();
                    var un = SmallButton("Unmute", () => { st.MutedApps.Remove(a); Save(); Fill(); });
                    DockPanel.SetDock(un, Dock.Right); dp.Children.Add(un);
                    var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    t.Children.Add(UI.Text(name, 13, UI.White, true)); t.Children.Add(UI.Text(a, 10, UI.Grey));
                    dp.Children.Add(t);
                    list.Children.Add(RowBox(dp, i > 0));
                }
                if (st.MutedApps.Count == 0) list.Children.Add(RowBox(Note("No muted apps. Right-click a notification in the island to mute its app."), false));
            }
            Fill();
            content.Children.Add(Box(list));
            Label("Windows banners");
            content.Children.Add(Box(RowBox(Note("While the island shows notifications, Windows' own banners stay quiet so you don't get two."), false)));
            content.Children.Add(Button("Give Windows its banners back", Glyph.Reset, () => RestoreBanners?.Invoke()));
        }

        TextBlock updateText;
        void About()
        {
            var ver = typeof(SettingsWindow).Assembly.GetName().Version;
            Heading("About", "Island & Dock for Windows " + (ver != null ? ver.ToString(3) : ""));
            updateText = Note("");
            content.Children.Add(Box(RowBox(updateText, false)));
            _ = CheckUpdate(updateText);
            var links = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            links.Children.Add(Button("Check for updates", Glyph.Reset, () => _ = CheckUpdate(updateText)));
            links.Children.Add(Button("Project page", Glyph.Open, () => Run(Updates.Page)));
            links.Children.Add(Button("Settings folder", GFiles, () => Run(Settings.Folder)));
            links.Children.Add(Button("Error log", GInfo, () => { var f = Path.Combine(Settings.Folder, "log.txt"); if (File.Exists(f)) Run(f); else updateText.Text = "No errors logged."; }));
            content.Children.Add(links);
            Label("Quit");
            content.Children.Add(Box(RowBox(Note("Quitting closes the island and dock and brings the Windows taskbar back."), false)));
            content.Children.Add(Button("Quit Island & Dock", Glyph.Close, () => { Close(); Quit?.Invoke(); }, UI.Red));
        }

        static async Task CheckUpdate(TextBlock t)
        {
            t.Text = "Checking for updates…";
            var r = await Updates.Latest();
            if (r == null) t.Text = "Couldn't reach GitHub to check for updates.";
            else if (r.Value.newer) t.Text = "Version " + r.Value.tag + " is out. Open the project page to download it.";
            else t.Text = "You're up to date (" + r.Value.tag + ").";
        }

        // ================= building blocks =================
        void Save() => st.Save();
        static void Run(string f) { try { Process.Start(new ProcessStartInfo(f) { UseShellExecute = true }); } catch { } }

        void Heading(string title, string sub)
        {
            content.Children.Add(UI.Text(title, 24, UI.White, true));
            var s = Note(sub); s.Margin = new Thickness(0, 4, 0, 16);
            content.Children.Add(s);
        }

        void Label(string s)
        {
            var t = UI.Text(s.ToUpperInvariant(), 10, UI.Grey, true); t.Margin = new Thickness(4, 18, 0, 8);
            content.Children.Add(t);
        }

        static TextBlock Note(string s) { var t = UI.Text(s, 11.5, UI.Grey); t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; return t; }

        static Border Box(UIElement c) => new Border { CornerRadius = new CornerRadius(14), Background = UI.Br(Row), BorderBrush = UI.Br(Line), BorderThickness = new Thickness(1), Child = c };

        static Border RowBox(UIElement c, bool divider) => new Border { Padding = new Thickness(16, 12, 14, 12), BorderBrush = UI.Br(Line), BorderThickness = new Thickness(0, divider ? 1 : 0, 0, 0), Child = c };

        void Group(params UIElement[] rows)
        {
            var sp = new StackPanel();
            for (int i = 0; i < rows.Length; i++) sp.Children.Add(RowBox(rows[i], i > 0));
            content.Children.Add(Box(sp));
        }

        static FrameworkElement Toggle(string title, string sub, bool value, Action<bool> changed)
        {
            var sw = new Toggler(value) { Changed = changed };
            System.Windows.Automation.AutomationProperties.SetName(sw, title);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            texts.Children.Add(UI.Text(title, 13, UI.White, true));
            if (!string.IsNullOrEmpty(sub)) { var n = Note(sub); n.Margin = new Thickness(0, 2, 0, 0); texts.Children.Add(n); }
            var dp = new DockPanel { Background = Brushes.Transparent };
            DockPanel.SetDock(sw, Dock.Right); dp.Children.Add(sw); dp.Children.Add(texts);
            return dp;
        }

        static FrameworkElement Choice(string title, (string key, string label)[] options, string value, Action<string> changed)
        {
            var seg = new StackPanel { Orientation = Orientation.Horizontal };
            var segBox = new Border { CornerRadius = new CornerRadius(10), Background = UI.Br("#26FFFFFF"), Padding = new Thickness(2), Child = seg, VerticalAlignment = VerticalAlignment.Center };
            var items = new List<(string, Border)>();
            void Paint(string v) { foreach (var (k, b) in items) b.Background = UI.Br(k == v ? "#5A5A5E" : "#00000000"); }
            foreach (var (k, l) in options)
            {
                var b = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 5, 12, 5), Cursor = Cursors.Hand, Child = UI.Text(l, 12, UI.White, true) };
                b.MouseLeftButtonUp += (s, e) => { Paint(k); changed(k); };
                items.Add((k, b)); seg.Children.Add(b);
            }
            Paint(value);
            var dp = new DockPanel();
            DockPanel.SetDock(segBox, Dock.Right); dp.Children.Add(segBox);
            dp.Children.Add(UI.Text(title, 13, UI.White, true));
            return dp;
        }

        static Border Button(string text, string glyph, Action click, string color = null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var ic = UI.Icon(glyph, color ?? UI.White, 13); ic.Margin = new Thickness(0, 0, 8, 0);
            sp.Children.Add(ic); sp.Children.Add(UI.Text(text, 12, color ?? UI.White, true));
            var b = new Border { CornerRadius = new CornerRadius(10), Background = UI.Br(UI.Track), Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 10, 8, 0), Cursor = Cursors.Hand, Child = sp, HorizontalAlignment = HorizontalAlignment.Left };
            System.Windows.Automation.AutomationProperties.SetName(b, text);
            b.MouseEnter += (s, e) => b.Background = UI.Br("#3A3A3C"); b.MouseLeave += (s, e) => b.Background = UI.Br(UI.Track);
            b.MouseLeftButtonUp += (s, e) => click();
            return b;
        }

        static Border SmallButton(string text, Action click)
        {
            var b = new Border { CornerRadius = new CornerRadius(9), Background = UI.Br(UI.Track), Padding = new Thickness(12, 5, 12, 5), Cursor = Cursors.Hand, Child = UI.Text(text, 11, UI.White, true), VerticalAlignment = VerticalAlignment.Center };
            b.MouseEnter += (s, e) => b.Background = UI.Br("#3A3A3C"); b.MouseLeave += (s, e) => b.Background = UI.Br(UI.Track);
            b.MouseLeftButtonUp += (s, e) => click();
            return b;
        }

        /// On/off switch with a short slide.
        class Toggler : Border
        {
            readonly Border knob; bool value; readonly TranslateTransform move = new TranslateTransform();
            public Action<bool> Changed;
            public Toggler(bool v)
            {
                Width = 44; Height = 26; CornerRadius = new CornerRadius(13); Cursor = Cursors.Hand; VerticalAlignment = VerticalAlignment.Center; Focusable = true;
                knob = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2), RenderTransform = move };
                Child = knob;
                MouseLeftButtonUp += (s, e) => Flip();
                KeyDown += (s, e) => { if (e.Key == Key.Space || e.Key == Key.Enter) { Flip(); e.Handled = true; } };
                Set(v, false);
            }
            void Flip() { Set(!value, true); Changed?.Invoke(value); }
            void Set(bool v, bool animate)
            {
                value = v;
                Background = UI.Br(v ? UI.Green : "#48484A");
                double to = v ? 18 : 0;
                if (animate && SystemParameters.ClientAreaAnimation) move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(160)) { EasingFunction = new QuadraticEase() });
                else { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = to; }
            }
        }
    }

    /// Asks GitHub for the newest release.
    internal static class Updates
    {
        public const string Page = "https://github.com/codedbyhassan/dynamic-island-and-dock-for-desktop/releases";
        const string Api = "https://api.github.com/repos/codedbyhassan/dynamic-island-and-dock-for-desktop/releases/latest";

        public static async Task<(string tag, bool newer)?> Latest()
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("IslandDock-update-check");
                var json = await http.GetStringAsync(Api);
                using var doc = JsonDocument.Parse(json);
                string tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
                var mine = typeof(Updates).Assembly.GetName().Version ?? new Version(0, 0);
                bool newer = Version.TryParse(tag.TrimStart('v', 'V'), out var v) && v > new Version(mine.Major, mine.Minor, Math.Max(0, mine.Build));
                return (tag, newer);
            }
            catch { return null; }
        }
    }
}
