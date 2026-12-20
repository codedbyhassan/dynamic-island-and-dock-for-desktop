using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Island
{
    /// Colours for one style in light or dark.
    internal class FilesPalette
    {
        public string Window, Side, Card, CardAlt, Text, Sub, Line, Accent, OnAccent = "#FFFFFF", Hover, Sel, Field, Menu;
        public bool Dark; public double Radius = 10;

        public static FilesPalette For(string style, bool dark)
        {
            switch (style)
            {
                case "midnight":
                    return dark
                        ? new FilesPalette { Dark = true, Window = "#101016", Side = "#0C0C11", Card = "#1A1A23", CardAlt = "#15151C", Text = "#EDEDF3", Sub = "#A9A9B8", Line = "#262631", Accent = "#7B5CFF", Hover = "#22222C", Sel = "#2E2754", Field = "#1A1A23", Menu = "#1C1C25", Radius = 12 }
                        : new FilesPalette { Window = "#F4F4F8", Side = "#EAEAF1", Card = "#FFFFFF", CardAlt = "#FAFAFD", Text = "#15151C", Sub = "#5F5F6E", Line = "#E0E0EA", Accent = "#6A4CF0", Hover = "#E6E6EF", Sel = "#E5DEFF", Field = "#FFFFFF", Menu = "#FFFFFF", Radius = 12 };
                case "minimal":
                    return dark
                        ? new FilesPalette { Dark = true, Window = "#1E1E20", Side = "#2A2A2D", Card = "#262628", CardAlt = "#232325", Text = "#F2F2F4", Sub = "#A0A0A8", Line = "#343437", Accent = "#4A8BFF", Hover = "#313134", Sel = "#1F3A66", Field = "#2A2A2D", Menu = "#2A2A2D", Radius = 8 }
                        : new FilesPalette { Window = "#FFFFFF", Side = "#F2F3F6", Card = "#FFFFFF", CardAlt = "#F7F7F9", Text = "#1C1C1E", Sub = "#6E6E76", Line = "#ECECEF", Accent = "#2F6FEB", Hover = "#EEEFF3", Sel = "#DCE8FD", Field = "#F2F3F6", Menu = "#FFFFFF", Radius = 8 };
                default:
                    return dark
                        ? new FilesPalette { Dark = true, Window = "#17171D", Side = "#121217", Card = "#1F1F27", CardAlt = "#1B1B22", Text = "#EDEDF3", Sub = "#9C9CAA", Line = "#2A2A34", Accent = "#8C74FF", Hover = "#262630", Sel = "#2F2950", Field = "#1F1F27", Menu = "#22222A", Radius = 10 }
                        : new FilesPalette { Window = "#FFFFFF", Side = "#F6F7FB", Card = "#FFFFFF", CardAlt = "#F7F8FC", Text = "#1B1B22", Sub = "#6B6B78", Line = "#E7E8F0", Accent = "#5A3BD6", Hover = "#F0F1F6", Sel = "#E9E4FF", Field = "#FFFFFF", Menu = "#FFFFFF", Radius = 10 };
            }
        }
    }

    /// One file or folder in a listing.
    internal class FileItem : INotifyPropertyChanged
    {
        public string Path { get; set; }
        public string Name { get; set; }
        public bool IsDir { get; set; }
        public long Size { get; set; }
        public DateTime Modified { get; set; }
        public DateTime Created { get; set; }
        public bool Hidden { get; set; }
        public string Folder { get; set; }   // search results: where it is
        ImageSource icon;
        public ImageSource Icon { get => icon; set { icon = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon))); } }
        bool cut;
        public bool Cut { get => cut; set { if (cut == value) return; cut = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Opacity))); } }   // cut to the clipboard: shown faded
        public double Opacity => Hidden || Cut ? 0.5 : 1;
        public string Ext => IsDir ? "" : System.IO.Path.GetExtension(Path);
        public string TypeName => IsDir ? "File folder" : FileTypes.Name(Ext);
        public string SizeText => IsDir ? "" : Downloads.Size(Size);
        public string ModifiedText => Modified.ToString("MMM d, yyyy  h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
        public string Sub => Folder != null ? Folder : IsDir ? Modified.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture) : SizeText;
        public string Display { get; set; }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    internal static class FileTypes
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO { public IntPtr hIcon; public int iIcon; public uint attr; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string type; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO fi, uint size, uint flags);
        static readonly Dictionary<string, string> cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static string Name(string ext)
        {
            lock (cache)
            {
                if (cache.TryGetValue(ext, out var n)) return n;
                var fi = new SHFILEINFO();
                SHGetFileInfo(string.IsNullOrEmpty(ext) ? "file" : "file" + ext, 0x80, ref fi, (uint)Marshal.SizeOf<SHFILEINFO>(), 0x400 | 0x10);
                n = string.IsNullOrEmpty(fi.type) ? (ext.TrimStart('.').ToUpperInvariant() + " File") : fi.type;
                cache[ext] = n; return n;
            }
        }
    }

    internal class FilesTab
    {
        public string Loc = "home";
        public readonly Stack<string> Back = new Stack<string>(), Fwd = new Stack<string>();
        public string Search = "";
    }

    /// The Files window: a sleeker File Explorer in three styles (Dashboard, Midnight, Minimal), light or dark.
    /// Everything the real one does is here: tabs, back / forward / up, address bar, search, views, sorting,
    /// copy / cut / paste, drag and drop, rename, delete to the Recycle Bin, new items, Windows' own right-click menu and properties.
    internal partial class FilesWindow : Window
    {
        public static Settings Settings;
        static readonly List<FilesWindow> all = new List<FilesWindow>();
        public static IReadOnlyList<FilesWindow> All => all;

        readonly List<FilesTab> tabs = new List<FilesTab>();
        FilesTab tab;
        FilesPalette P;
        string pendingSelect;

        // live parts of the current layout
        readonly ObservableCollection<FileItem> items = new ObservableCollection<FileItem>();
        ListBox list; ContentControl content; TextBlock statusLeft, statusRight; TextBox searchBox; Panel crumbs; Panel tabStrip;
        Button backBtn, fwdBtn, upBtn; Border detailsPane; ContentControl titleHost;
        FileSystemWatcher watcher; CancellationTokenSource loadCts;
        readonly DispatcherTimer reloadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        readonly DispatcherTimer searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };

        public static void Open(string path = null, string select = null)
        {
            if (Settings == null) Settings = Settings.Load();
            var w = new FilesWindow(Normalize(path) ?? "home") { pendingSelect = select };
            w.Show(); w.Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(w).Handle);
        }

        /// Turns what Windows hands us (paths, shell: names, This PC's id) into a location; null if it isn't a folder.
        static string Normalize(string p)
        {
            if (string.IsNullOrWhiteSpace(p)) return null;
            p = Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'));
            if (p.Equals("home", StringComparison.OrdinalIgnoreCase) || p.Equals("pc", StringComparison.OrdinalIgnoreCase)) return p.ToLowerInvariant();
            if (p.Contains("20D04FE0-3AEA-1069-A2D8-08002B30309D", StringComparison.OrdinalIgnoreCase)) return "pc";
            if (p.Contains("679f85cb-0220-4080-b29b-5540cc05aab6", StringComparison.OrdinalIgnoreCase) || p.Contains("f874310e-b6b7-47dc-bc84-b9e6b38f5903", StringComparison.OrdinalIgnoreCase)) return "home";
            if (p.Contains("645FF040-5081-101B-9F08-00AA002F954E", StringComparison.OrdinalIgnoreCase) || p.Equals("shell:RecycleBinFolder", StringComparison.OrdinalIgnoreCase) || p == "bin") return "bin";
            if (p.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                switch (p.Substring(6).ToLowerInvariant())
                {
                    case "downloads": return KnownFolders.Downloads;
                    case "desktop": return KnownFolders.Desktop;
                    case "personal": case "documents": return KnownFolders.Documents;
                    case "my pictures": case "pictures": return KnownFolders.Pictures;
                    case "my music": case "music": return KnownFolders.Music;
                    case "my video": case "videos": return KnownFolders.Videos;
                    case "profile": return KnownFolders.User;
                    case "mycomputerfolder": return "pc";
                }
                return null;
            }
            if (p.Length == 2 && p[1] == ':') p += "\\";
            return Directory.Exists(p) ? p : null;
        }

        bool Dark => Settings.FilesTheme == "dark" || Settings.FilesTheme != "light" && Theme.IsDark();
        string StyleName => Settings.FilesStyle ?? "dashboard";

        FilesWindow(string loc)
        {
            all.Add(this);
            Title = "Files"; Width = 1180; Height = 740; MinWidth = 640; MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (all.Count > 1) { WindowStartupLocation = WindowStartupLocation.Manual; var prev = all[all.Count - 2]; Left = prev.Left + 28; Top = prev.Top + 28; }
            FontFamily = UI.Font; UseLayoutRounding = true; SnapsToDevicePixels = true;
            Icon = IconArt.Get("explorer", 64);
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false, CornerRadius = new CornerRadius(0) });
            var t = new FilesTab { Loc = loc }; tabs.Add(t); tab = t;
            reloadTimer.Tick += (s, e) => { reloadTimer.Stop(); Load(true); };
            searchTimer.Tick += (s, e) => { searchTimer.Stop(); tab.Search = searchBox?.Text ?? ""; Load(false); };
            SourceInitialized += (s, e) => ApplyFrame();
            StateChanged += (s, e) => { if (Content is FrameworkElement fe) fe.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0); };
            PreviewKeyDown += OnKey;
            PreviewMouseDown += (s, e) => { if (e.ChangedButton == MouseButton.XButton1) { GoBack(); e.Handled = true; } else if (e.ChangedButton == MouseButton.XButton2) { GoForward(); e.Handled = true; } };
            Closed += (s, e) => { all.Remove(this); watcher?.Dispose(); loadCts?.Cancel(); Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnPrefs; };
            ShellOps.Error = (t, m) => { var w = all.LastOrDefault(x => x.IsActive) ?? all.LastOrDefault(); if (w != null) _ = w.Info(t, m, G.Info, Danger); };
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnPrefs;
            Build();
            Navigate(loc, false);
            RunTest();
        }

        void OnPrefs(object s, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (Settings.FilesTheme != "system") return;
            Dispatcher.BeginInvoke(new Action(() => { if (P != null && P.Dark != Dark) { Build(); Load(true); } }));
        }

        /// Windows 11 rounded corners and a dark or light frame.
        void ApplyFrame()
        {
            var h = new WindowInteropHelper(this).Handle;
            int round = 2; Native.DwmSetWindowAttribute(h, 33, ref round, 4);
            int dark = P != null && P.Dark ? 1 : 0; Native.DwmSetWindowAttribute(h, 20, ref dark, 4);
        }

        public static void RebuildAll() { foreach (var w in all.ToList()) { w.Build(); w.Load(true); } }

        // =====================================================================================
        // Layout: the three styles
        // =====================================================================================
        void Build()
        {
            P = FilesPalette.For(StyleName, Dark);
            Resources = Res(P);
            Background = Br(P.Window);
            Foreground = Br(P.Text);
            FrameworkElement root = StyleName switch { "midnight" => BuildMidnight(), "minimal" => BuildMinimal(), _ => BuildDashboard() };
            var layered = WithLayers(root);
            layered.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            Content = layered;
            if (IsLoaded) ApplyFrame();
        }

        // ---- A · Dashboard: sidebar with search and sections, toolbar on top of the content ----
        FrameworkElement BuildDashboard()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(244) });
            g.ColumnDefinitions.Add(new ColumnDefinition());

            var side = new DockPanel { Background = Br(P.Side) };
            var head = new DockPanel { Margin = new Thickness(18, 16, 14, 12), Background = Brushes.Transparent };
            Drag(head);
            var logo = new Image { Source = IconArt.Get("explorer", 64), Width = 34, Height = 34, Margin = new Thickness(0, 0, 10, 0) };
            DockPanel.SetDock(logo, Dock.Left); head.Children.Add(logo);
            var free = DriveFree("C:\\");
            head.Children.Add(Col(Txt("Files", 15, P.Text, true), Txt(free, 11, P.Sub)));
            DockPanel.SetDock(head, Dock.Top); side.Children.Add(head);
            var search = SearchField("Search this folder", true); search.Margin = new Thickness(14, 0, 14, 10);
            DockPanel.SetDock(search, Dock.Top); side.Children.Add(search);
            side.Children.Add(Scroll(SidebarList(true)));
            g.Children.Add(side);
            var sep = new Border { Width = 1, Background = Br(P.Line), HorizontalAlignment = HorizontalAlignment.Right }; g.Children.Add(sep);

            var main = new DockPanel(); Grid.SetColumn(main, 1);
            var top = new DockPanel { Margin = new Thickness(0), Background = Brushes.Transparent, Height = 40 };
            Drag(top);
            var caps = CaptionButtons(); DockPanel.SetDock(caps, Dock.Right); top.Children.Add(caps);
            tabStrip = TabStrip(); top.Children.Add(tabStrip);
            DockPanel.SetDock(top, Dock.Top); main.Children.Add(top);

            var bar = new DockPanel { Margin = new Thickness(16, 2, 16, 10) };
            var nav = Row(4, backBtn = IconBtn(G.Back, "Back (Alt+Left)", GoBack), fwdBtn = IconBtn(G.Fwd, "Forward (Alt+Right)", GoForward), upBtn = IconBtn(G.Up, "Up (Alt+Up)", GoUp), IconBtn(G.Refresh, "Refresh (F5)", () => Load(true)));
            DockPanel.SetDock(nav, Dock.Left); bar.Children.Add(nav);
            var actions = Row(6, AccentBtn("+ New", NewMenu), PillBtn("Sort", SortMenu), PillBtn("View", ViewMenu), IconBtn(G.Palette, "Appearance", AppearanceMenu), IconBtn(G.More, "More", MoreMenu));
            DockPanel.SetDock(actions, Dock.Right); bar.Children.Add(actions);
            crumbs = Breadcrumb(); crumbs.Margin = new Thickness(12, 0, 12, 0);
            bar.Children.Add(crumbs);
            DockPanel.SetDock(bar, Dock.Top); main.Children.Add(bar);
            var line = new Border { Height = 1, Background = Br(P.Line) }; DockPanel.SetDock(line, Dock.Top); main.Children.Add(line);

            var status = StatusBar(); DockPanel.SetDock(status, Dock.Bottom); main.Children.Add(status);
            main.Children.Add(ContentArea(new Thickness(22, 16, 16, 0)));
            g.Children.Add(main);
            return g;
        }

        // ---- B · Midnight: tabs and search across the top, a slim icon rail on the left ----
        FrameworkElement BuildMidnight()
        {
            var root = new DockPanel();
            var top = new DockPanel { Height = 40, Background = Brushes.Transparent };
            Drag(top);
            var caps = CaptionButtons(); DockPanel.SetDock(caps, Dock.Right); top.Children.Add(caps);
            var logo = new Image { Source = IconArt.Get("explorer", 64), Width = 22, Height = 22, Margin = new Thickness(16, 0, 10, 0) };
            DockPanel.SetDock(logo, Dock.Left); top.Children.Add(logo);
            tabStrip = TabStrip(); top.Children.Add(tabStrip);
            DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);

            var bar = new DockPanel { Margin = new Thickness(14, 4, 14, 12) };
            var nav = Row(4, backBtn = IconBtn(G.Back, "Back (Alt+Left)", GoBack), fwdBtn = IconBtn(G.Fwd, "Forward (Alt+Right)", GoForward), upBtn = IconBtn(G.Up, "Up (Alt+Up)", GoUp));
            DockPanel.SetDock(nav, Dock.Left); bar.Children.Add(nav);
            var actions = Row(6, AccentBtn("+ New", NewMenu), IconBtn(G.Sort, "Sort", SortMenu), IconBtn(G.Grid, "View", ViewMenu), IconBtn(G.Palette, "Appearance", AppearanceMenu), IconBtn(G.More, "More", MoreMenu));
            DockPanel.SetDock(actions, Dock.Right); bar.Children.Add(actions);
            var search = SearchField("Search", false); search.Width = 240; search.Margin = new Thickness(10, 0, 10, 0);
            DockPanel.SetDock(search, Dock.Right); bar.Children.Add(search);
            var addr = new Border { Background = Br(P.Field), CornerRadius = new CornerRadius(P.Radius), Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(10, 0, 0, 0), Height = 36 };
            crumbs = Breadcrumb(); addr.Child = crumbs;
            bar.Children.Add(addr);
            DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);

            var body = new DockPanel();
            var rail = new StackPanel { Width = 64, Margin = new Thickness(0, 4, 0, 0) };
            foreach (var s in Places()) rail.Children.Add(RailBtn(s));
            var rs = Scroll(rail); DockPanel.SetDock(rs, Dock.Left); body.Children.Add(rs);
            var card = new Border { Background = Br(P.CardAlt), CornerRadius = new CornerRadius(16, 0, 0, 0), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1, 1, 0, 0) };
            var inner = new DockPanel();
            var status = StatusBar(); DockPanel.SetDock(status, Dock.Bottom); inner.Children.Add(status);
            titleHost = new ContentControl { Margin = new Thickness(24, 18, 24, 0) }; DockPanel.SetDock(titleHost, Dock.Top); inner.Children.Add(titleHost);
            inner.Children.Add(ContentArea(new Thickness(24, 12, 18, 0)));
            card.Child = inner;
            body.Children.Add(card);
            root.Children.Add(body);
            return root;
        }

        // ---- C · Minimal: a soft floating sidebar with line icons, a clean grid, the path at the bottom ----
        FrameworkElement BuildMinimal()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var side = new Border { Background = Br(P.Side), CornerRadius = new CornerRadius(12), Margin = new Thickness(8) };
            var sd = new DockPanel();
            var lights = TrafficLights(); lights.Margin = new Thickness(16, 14, 0, 14);
            var lh = new DockPanel { Background = Brushes.Transparent }; lh.Children.Add(lights); Drag(lh);
            DockPanel.SetDock(lh, Dock.Top); sd.Children.Add(lh);
            sd.Children.Add(Scroll(SidebarList(false)));
            side.Child = sd;
            g.Children.Add(side);

            var main = new DockPanel(); Grid.SetColumn(main, 1);
            var top = new DockPanel { Margin = new Thickness(8, 10, 14, 6), Background = Brushes.Transparent, MinHeight = 40 };
            Drag(top);
            var nav = new Border { Background = Br(P.Field), CornerRadius = new CornerRadius(9), Child = Row(0, backBtn = IconBtn(G.Back, "Back (Alt+Left)", GoBack), fwdBtn = IconBtn(G.Fwd, "Forward (Alt+Right)", GoForward)) };
            DockPanel.SetDock(nav, Dock.Left); top.Children.Add(nav);
            var search = SearchField("Search", false); search.Width = 190;
            var right = Row(6, ViewSegments(), IconBtn(G.Sort, "Sort", SortMenu), IconBtn(G.Plus, "New", NewMenu), IconBtn(G.Palette, "Appearance", AppearanceMenu), IconBtn(G.More, "More", MoreMenu), search);
            DockPanel.SetDock(right, Dock.Right); top.Children.Add(right);
            titleHost = new ContentControl { Margin = new Thickness(14, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            top.Children.Add(titleHost);
            DockPanel.SetDock(top, Dock.Top); main.Children.Add(top);
            tabStrip = TabStrip(); tabStrip.Margin = new Thickness(8, 0, 14, 4);
            DockPanel.SetDock(tabStrip, Dock.Top); main.Children.Add(tabStrip);

            var bottom = new DockPanel { Margin = new Thickness(16, 0, 16, 0), Height = 34 };
            var bl = new Border { Height = 1, Background = Br(P.Line), VerticalAlignment = VerticalAlignment.Top };
            var bwrap = new Grid(); bwrap.Children.Add(bl); bwrap.Children.Add(bottom);
            statusRight = Txt("", 11.5, P.Sub); DockPanel.SetDock(statusRight, Dock.Right); bottom.Children.Add(statusRight);
            crumbs = Breadcrumb(true); bottom.Children.Add(crumbs);
            statusLeft = new TextBlock(); // the count shares the right side text here
            DockPanel.SetDock(bwrap, Dock.Bottom); main.Children.Add(bwrap);
            main.Children.Add(ContentArea(new Thickness(14, 6, 14, 0)));
            g.Children.Add(main);
            upBtn = null;
            return g;
        }

        // =====================================================================================
        // Shared pieces
        // =====================================================================================
        FrameworkElement ContentArea(Thickness pad)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content = new ContentControl { Margin = pad, Focusable = false };
            g.Children.Add(content);
            detailsPane = new Border { Width = 280, BorderBrush = Br(P.Line), BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(18), Visibility = Settings.FilesDetailsPane ? Visibility.Visible : Visibility.Collapsed };
            Grid.SetColumn(detailsPane, 1); g.Children.Add(detailsPane);
            return g;
        }

        class Place { public string Label, Loc, Art, Glyph; public bool Pinned; }

        List<Place> Places()
        {
            var l = new List<Place>
            {
                new Place { Label = "Home", Loc = "home", Glyph = G.Home },
                new Place { Label = "Desktop", Loc = KnownFolders.Desktop, Art = "desktop", Glyph = G.Desktop },
                new Place { Label = "Downloads", Loc = KnownFolders.Downloads, Art = "downloads", Glyph = G.Download },
                new Place { Label = "Documents", Loc = KnownFolders.Documents, Art = "documents", Glyph = G.Doc },
                new Place { Label = "Pictures", Loc = KnownFolders.Pictures, Art = "pictures", Glyph = G.Picture },
                new Place { Label = "Music", Loc = KnownFolders.Music, Art = "music", Glyph = G.Music },
                new Place { Label = "Videos", Loc = KnownFolders.Videos, Art = "videos", Glyph = G.Film },
            };
            foreach (var p in Settings.FilesPins.Where(Directory.Exists)) l.Add(new Place { Label = System.IO.Path.GetFileName(p.TrimEnd('\\')), Loc = p, Art = "folder", Glyph = G.Folder, Pinned = true });
            l.Add(new Place { Label = "This PC", Loc = "pc", Art = "thispc", Glyph = G.Pc });
            return l;
        }

        IEnumerable<Place> Drives()
        {
            foreach (var d in SafeDrives()) yield return new Place { Label = DriveLabel(d), Loc = d.Name, Art = "drive", Glyph = G.Drive };
            yield return new Place { Label = "Network", Loc = "shell:NetworkPlacesFolder", Art = "network", Glyph = G.Net };
            yield return new Place { Label = "Recycle Bin", Loc = "shell:RecycleBinFolder", Art = "recycle-empty", Glyph = G.Bin };
        }

        static List<DriveInfo> SafeDrives() { try { return DriveInfo.GetDrives().Where(d => d.IsReady).ToList(); } catch { return new List<DriveInfo>(); } }
        static string DriveLabel(DriveInfo d) { string n = ""; try { n = d.VolumeLabel; } catch { } if (string.IsNullOrEmpty(n)) n = d.DriveType == DriveType.Removable ? "USB Drive" : "Local Disk"; return $"{n} ({d.Name.TrimEnd('\\')})"; }
        static string DriveFree(string root) { try { var d = new DriveInfo(root); return Downloads.Size(d.AvailableFreeSpace) + " free"; } catch { return ""; } }

        FrameworkElement SidebarList(bool dashboard)
        {
            var sp = new StackPanel { Margin = new Thickness(10, 0, 10, 12) };
            var places = Places();
            if (dashboard)
            {
                sp.Children.Add(SideItem(places[0], true));
                sp.Children.Add(Section("PINNED"));
                foreach (var p in places.Skip(1).Where(p => p.Loc != "pc")) sp.Children.Add(SideItem(p, true));
                sp.Children.Add(Section("THIS PC"));
                sp.Children.Add(SideItem(places.Last(), true));
                foreach (var d in Drives()) sp.Children.Add(SideItem(d, true));
            }
            else
            {
                sp.Children.Add(Section("Favourites"));
                foreach (var p in places.Where(p => p.Loc != "pc")) sp.Children.Add(SideItem(p, false));
                sp.Children.Add(Section("Locations"));
                sp.Children.Add(SideItem(places.Last(), false));
                foreach (var d in Drives()) sp.Children.Add(SideItem(d, false));
            }
            return sp;
        }

        FrameworkElement Section(string t)
        {
            bool caps = t.ToUpperInvariant() == t;
            var tb = Txt(t, caps ? 10.5 : 11.5, P.Sub, true);
            tb.Margin = new Thickness(10, 16, 0, 6);
            return tb;
        }

        bool IsCurrent(string loc) => tab != null && string.Equals(tab.Loc?.TrimEnd('\\'), loc?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        FrameworkElement SideItem(Place p, bool colourDots)
        {
            bool on = IsCurrent(p.Loc);
            FrameworkElement icon;
            if (colourDots && p.Art != null) icon = new Image { Source = IconArt.Get(p.Art, 64), Width = 20, Height = 20 };
            else icon = Ico(p.Glyph, on ? P.Accent : (colourDots ? P.Sub : P.Accent), 17, 1.7);
            var row = new DockPanel();
            DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon);
            var label = Txt(p.Label, 13, P.Text, on); label.Margin = new Thickness(11, 0, 0, 0);
            row.Children.Add(label);
            var b = new Button { Style = (Style)Resources["SideBtn"], Content = row, Tag = p.Loc, ToolTip = Tip(p.Loc.StartsWith("shell:") || p.Loc == "home" || p.Loc == "pc" ? p.Label : p.Loc) };
            if (on) b.Background = Br(colourDots ? P.Card : P.Hover);
            if (on && colourDots) b.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = P.Dark ? 0.3 : 0.08 };
            b.Click += (s, e) => Go(p.Loc);
            b.MouseUp += (s, e) => { if (e.ChangedButton == MouseButton.Middle) NewTab(p.Loc); };
            AttachDrop(b, () => Directory.Exists(p.Loc) ? p.Loc : null);
            var cm = new ContextMenu();
            cm.Items.Add(MI("Open in new tab", () => NewTab(p.Loc)));
            cm.Items.Add(MI("Open in new window", () => Open(p.Loc)));
            if (p.Pinned) cm.Items.Add(MI("Unpin from sidebar", () => { Settings.FilesPins.RemoveAll(x => string.Equals(x, p.Loc, StringComparison.OrdinalIgnoreCase)); Settings.Save(); RebuildAll(); }));
            if (Directory.Exists(p.Loc)) cm.Items.Add(MI("Properties", () => ShowProperties(new List<string> { p.Loc })));
            b.ContextMenu = cm;
            return b;
        }

        FrameworkElement RailBtn(Place p)
        {
            bool on = IsCurrent(p.Loc);
            var b = new Button { Style = (Style)Resources["IconBtn"], Width = 44, Height = 44, Margin = new Thickness(10, 3, 10, 3), ToolTip = Tip(p.Label) };
            b.Content = p.Art != null ? (FrameworkElement)new Image { Source = IconArt.Get(p.Art, 64), Width = 22, Height = 22 } : Ico(p.Glyph, on ? P.Accent : P.Sub, 20, 1.8);
            if (on) b.Background = Br(P.Sel);
            b.Click += (s, e) => Go(p.Loc);
            b.MouseUp += (s, e) => { if (e.ChangedButton == MouseButton.Middle) NewTab(p.Loc); };
            AttachDrop(b, () => Directory.Exists(p.Loc) ? p.Loc : null);
            return b;
        }

        FrameworkElement SearchField(string hint, bool shortcut)
        {
            var box = new TextBox { Style = (Style)Resources["Field"], Text = tab?.Search ?? "" };
            searchBox = box;
            var ph = Txt(hint, 13, P.Sub); ph.IsHitTestVisible = false; ph.Margin = new Thickness(32, 0, 0, 0);
            var ico = Ico(G.Search, P.Sub, 14, 2); ico.HorizontalAlignment = HorizontalAlignment.Left; ico.Margin = new Thickness(11, 0, 0, 0); ico.IsHitTestVisible = false;
            var g = new Grid { Height = 36 };
            g.Children.Add(box); g.Children.Add(ico); g.Children.Add(ph);
            if (shortcut) { var k = new Border { BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 0, 5, 1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Child = Txt("Ctrl E", 10.5, P.Sub), IsHitTestVisible = false }; g.Children.Add(k); }
            box.Padding = new Thickness(30, 0, shortcut ? 56 : 10, 0);
            void Sync() => ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Sync();
            box.TextChanged += (s, e) => { Sync(); searchTimer.Stop(); searchTimer.Start(); };
            box.KeyDown += (s, e) => { if (e.Key == Key.Escape) { box.Text = ""; list?.Focus(); e.Handled = true; } else if (e.Key == Key.Enter) { searchTimer.Stop(); tab.Search = box.Text; Load(false); e.Handled = true; } };
            return g;
        }

        Panel TabStrip()
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 0, 0) };
            RenderTabs(sp);
            return sp;
        }

        void RenderTabs(Panel sp)
        {
            if (sp == null) return;
            sp.Children.Clear();
            bool minimal = StyleName == "minimal";
            if (minimal && tabs.Count < 2) { sp.Visibility = Visibility.Collapsed; return; }
            sp.Visibility = Visibility.Visible;
            foreach (var t in tabs)
            {
                bool on = t == tab;
                var name = Txt(TabTitle(t), 12.5, on ? P.Text : P.Sub, on); name.MaxWidth = 150;
                var x = new Button { Style = (Style)Resources["IconBtn"], Width = 20, Height = 20, Content = Ico(G.Close, P.Sub, 9, 2.4), Margin = new Thickness(8, 0, 0, 0), ToolTip = Tip("Close tab (Ctrl+W)"), Visibility = tabs.Count > 1 ? Visibility.Visible : Visibility.Collapsed };
                var ft = t;
                x.Click += (s, e) => CloseTab(ft);
                var art = new Image { Source = IconArt.Get(ArtFor(t.Loc), 32), Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) };
                var row = Row(0, art, name, x);
                var b = new Button { Style = (Style)Resources["TabBtn"], Content = row, Margin = new Thickness(0, 0, 4, 0) };
                if (on) { b.Background = Br(StyleName == "midnight" ? P.CardAlt : P.Card); b.BorderBrush = Br(P.Line); }
                b.Click += (s, e) => { tab = ft; Build(); Load(true); };
                b.MouseUp += (s, e) => { if (e.ChangedButton == MouseButton.Middle) CloseTab(ft); };
                TabDrag(b, ft);
                sp.Children.Add(b);
            }
            var add = new Button { Style = (Style)Resources["IconBtn"], Width = 28, Height = 28, Content = Ico(G.Plus, P.Sub, 13, 2), ToolTip = Tip("New tab (Ctrl+T)"), Margin = new Thickness(2, 0, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            add.Click += (s, e) => NewTab("home");
            sp.Children.Add(add);
        }

        static string TabTitle(FilesTab t) => t.Loc == "home" ? "Home" : t.Loc == "bin" ? "Recycle Bin" : t.Loc == "pc" ? "This PC" : NameOf(t.Loc);
        static string NameOf(string loc) { var n = System.IO.Path.GetFileName(loc.TrimEnd('\\')); return string.IsNullOrEmpty(n) ? loc.TrimEnd('\\') : n; }

        void NewTab(string loc) { var t = new FilesTab { Loc = Normalize(loc) ?? "home" }; tabs.Add(t); tab = t; Build(); Load(true); }
        readonly Stack<string> closedTabs = new Stack<string>();
        void ReopenTab() { if (closedTabs.Count > 0) NewTab(closedTabs.Pop()); }

        void CloseTab(FilesTab t)
        {
            if (tabs.Count == 1) { Close(); return; }
            closedTabs.Push(t.Loc);
            int i = tabs.IndexOf(t); tabs.Remove(t);
            if (tab == t) tab = tabs[Math.Max(0, i - 1)];
            Build(); Load(true);
        }

        Panel Breadcrumb(bool compact = false)
        {
            var host = new DockPanel { Background = Brushes.Transparent, LastChildFill = true, Cursor = Cursors.IBeam, VerticalAlignment = VerticalAlignment.Center };
            host.MouseLeftButtonUp += (s, e) => { if (e.OriginalSource == host) EditAddress(host); };
            return host;
        }

        void RenderCrumbs()
        {
            if (!(crumbs is DockPanel host)) return;
            host.Children.Clear();
            bool compact = StyleName == "minimal";
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var parts = new List<(string label, string loc)>();
            if (tab.Loc == "home") parts.Add(("Home", "home"));
            else if (tab.Loc == "pc") parts.Add(("This PC", "pc"));
            else
            {
                var di = new DirectoryInfo(tab.Loc); var chain = new List<DirectoryInfo>();
                for (var d = di; d != null; d = d.Parent) chain.Insert(0, d);
                parts.Add(("This PC", "pc"));
                foreach (var d in chain) parts.Add((d.Parent == null ? DriveLabelFor(d.FullName) : d.Name, d.FullName));
                // the user's folders read better from the home folder down
                var home = KnownFolders.User;
                if (tab.Loc.StartsWith(home, StringComparison.OrdinalIgnoreCase))
                {
                    parts = parts.Where(x => x.loc == "pc" ? false : x.loc.Length > home.TrimEnd(Path.DirectorySeparatorChar).Length).ToList();
                    parts.Insert(0, ("Home", "home"));
                }
            }
            if (!string.IsNullOrEmpty(tab.Search)) parts.Add(($"Search: “{tab.Search}”", null));
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) { var ch = Ico(G.Chevron, P.Sub, compact ? 9 : 11, 2); ch.Margin = new Thickness(2, 0, 2, 0); sp.Children.Add(ch); }
                bool last = i == parts.Count - 1;
                var (label, loc) = parts[i];
                var b = new Button { Style = (Style)Resources["CrumbBtn"], Content = Txt(label, compact ? 11.5 : 13, last ? P.Text : P.Sub, last && !compact) };
                if (loc != null) { b.Click += (s, e) => Go(loc); AttachDrop(b, () => Directory.Exists(loc) ? loc : null); }
                sp.Children.Add(b);
            }
            host.Children.Add(sp);
            DockPanel.SetDock(sp, Dock.Left);
            host.Children.Add(new Border { Background = Brushes.Transparent, IsHitTestVisible = false });
        }

        static string DriveLabelFor(string root) { try { return DriveLabel(new DriveInfo(root)); } catch { return root; } }

        void EditAddress(DockPanel host)
        {
            host.Children.Clear();
            var box = new TextBox { Style = (Style)Resources["Field"], Text = Directory.Exists(tab.Loc) ? tab.Loc : (tab.Loc == "pc" ? "This PC" : "Home"), Height = 32, Padding = new Thickness(8, 0, 8, 0), Background = Br(P.Field) };
            host.Children.Add(box);
            box.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            bool done = false;
            void Finish(bool go)
            {
                if (done) return; done = true;
                if (go)
                {
                    var t = box.Text.Trim();
                    var loc = t.Equals("This PC", StringComparison.OrdinalIgnoreCase) ? "pc" : t.Equals("Home", StringComparison.OrdinalIgnoreCase) ? "home" : Normalize(t);
                    if (loc != null) { Go(loc); return; }
                    if (File.Exists(t)) ShellOps.Open(t);
                    else if (t.Length > 0) ShellOps.Open(t);   // shell: names, programs, web addresses
                }
                RenderCrumbs();
            }
            AttachSuggestions(box, () => Finish(true));
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Finish(true); e.Handled = true; } else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; } };
            box.LostKeyboardFocus += (s, e) => Finish(false);
        }

        FrameworkElement StatusBar()
        {
            var d = new DockPanel { Margin = new Thickness(20, 0, 16, 0), Height = 32 };
            statusRight = Txt("", 11.5, P.Sub); DockPanel.SetDock(statusRight, Dock.Right);
            var pane = new Button { Style = (Style)Resources["CrumbBtn"], Content = Txt("Details pane", 11.5, Settings.FilesDetailsPane ? P.Accent : P.Sub), Margin = new Thickness(12, 0, 0, 0) };
            pane.Click += (s, e) => ToggleDetails();
            DockPanel.SetDock(pane, Dock.Right);
            d.Children.Add(pane); d.Children.Add(statusRight);
            statusLeft = Txt("", 11.5, P.Sub); d.Children.Add(statusLeft);
            var wrap = new Grid(); wrap.Children.Add(new Border { Height = 1, Background = Br(P.Line), VerticalAlignment = VerticalAlignment.Top }); wrap.Children.Add(d);
            return wrap;
        }

        void ToggleDetails() { Settings.FilesDetailsPane = !Settings.FilesDetailsPane; Settings.Save(); Build(); Load(true); }

        FrameworkElement CaptionButtons()
        {
            var min = new Button { Style = (Style)Resources["CapBtn"], Content = Ico("M5 12h14", P.Text, 11, 1.4), ToolTip = Tip("Minimise") };
            min.Click += (s, e) => WindowState = WindowState.Minimized;
            var max = new Button { Style = (Style)Resources["CapBtn"], Content = Ico(WindowState == WindowState.Maximized ? "M8 8h11v11H8zM5 16V5h11" : "M5 5h14v14H5z", P.Text, 11, 1.4), ToolTip = Tip(WindowState == WindowState.Maximized ? "Restore" : "Maximise") };
            max.Click += (s, e) => ToggleMax();
            var close = new Button { Style = (Style)Resources["CloseBtn"], Content = Ico(G.Close, P.Text, 11, 1.4), ToolTip = Tip("Close") };
            close.Click += (s, e) => Close();
            return new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Children = { min, max, close } };
        }

        FrameworkElement TrafficLights()
        {
            Button Dot(string c, string glyph, string tip, Action a)
            {
                var ic = Ico(glyph, "#66000000", 8, 2.6); ic.Opacity = 0;
                var b = new Button { Style = (Style)Resources["DotBtn"], Background = Br(c), Content = ic, ToolTip = Tip(tip), Margin = new Thickness(0, 0, 8, 0) };
                b.MouseEnter += (s, e) => ic.Opacity = 1; b.MouseLeave += (s, e) => ic.Opacity = 0;
                b.Click += (s, e) => a();
                return b;
            }
            return Row(0, Dot("#FF5F57", G.Close, "Close", Close), Dot("#FEBC2E", "M5 12h14", "Minimise", () => WindowState = WindowState.Minimized), Dot("#28C840", "M7 7h10v10H7z", "Maximise", ToggleMax));
        }

        void ToggleMax() { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; Build(); Load(true); }

        void Drag(FrameworkElement e)
        {
            e.MouseLeftButtonDown += (s, a) =>
            {
                if (a.OriginalSource != e && !(a.OriginalSource is Border || a.OriginalSource is DockPanel || a.OriginalSource is StackPanel || a.OriginalSource is Image && ((Image)a.OriginalSource).Parent == e)) return;
                if (a.ClickCount == 2) { ToggleMax(); return; }
                try { DragMove(); } catch { }
            };
        }

        FrameworkElement ViewSegments()
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (v, label) in new[] { ("icons", "Icons"), ("list", "List"), ("details", "Details"), ("gallery", "Gallery") })
            {
                bool on = Settings.FilesView == v;
                var b = new Button { Style = (Style)Resources["SegBtn"], Content = Txt(label, 12, on ? P.Text : P.Sub, on) };
                if (on) { b.Background = Br(P.Dark ? P.Hover : "#FFFFFF"); b.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 0.5, Opacity = 0.12 }; }
                var vv = v; b.Click += (s, e) => SetView(vv);
                sp.Children.Add(b);
            }
            return new Border { Background = Br(P.Field), CornerRadius = new CornerRadius(9), Padding = new Thickness(3), Child = sp };
        }

        // =====================================================================================
        // Navigation
        // =====================================================================================
        void Go(string loc)
        {
            if (loc == null) return;
            if (Normalize(loc) == "bin") { Navigate(loc, true); return; }
            if (loc.StartsWith("shell:") || loc.StartsWith("::")) { ShellOps.OpenInExplorer(loc); return; }   // Recycle Bin, Network …
            Navigate(loc, true);
        }

        void Navigate(string loc, bool push)
        {
            var n = Normalize(loc);
            if (n == null) { if (File.Exists(loc)) ShellOps.Open(loc); return; }
            if (push && !IsCurrent(n)) { tab.Back.Push(tab.Loc); tab.Fwd.Clear(); }
            tab.Loc = n; tab.Search = "";
            if (searchBox != null && searchBox.Text.Length > 0) { searchTimer.Stop(); searchBox.Text = ""; searchTimer.Stop(); }
            Build();
            Load(false);
        }

        void GoBack() { if (tab.Back.Count == 0) return; tab.Fwd.Push(tab.Loc); tab.Loc = tab.Back.Pop(); tab.Search = ""; Build(); Load(false); }
        void GoForward() { if (tab.Fwd.Count == 0) return; tab.Back.Push(tab.Loc); tab.Loc = tab.Fwd.Pop(); tab.Search = ""; Build(); Load(false); }
        void GoUp()
        {
            if (tab.Loc == "home" || tab.Loc == "pc" || tab.Loc == "bin") { if (tab.Loc != "home") Navigate("home", true); return; }
            var parent = Directory.GetParent(tab.Loc.TrimEnd('\\'));
            Navigate(parent?.FullName ?? "pc", true);
        }

        // =====================================================================================
        // Loading what the location shows
        // =====================================================================================
        void Load(bool keepSelection)
        {
            loadCts?.Cancel(); loadCts = new CancellationTokenSource();
            var ct = loadCts.Token;
            Title = TabTitle(tab) + " - Files";
            RenderCrumbs(); RenderTabs(tabStrip);
            if (backBtn != null) backBtn.IsEnabled = tab.Back.Count > 0;
            if (fwdBtn != null) fwdBtn.IsEnabled = tab.Fwd.Count > 0;
            if (upBtn != null) upBtn.IsEnabled = tab.Loc != "home";
            if (titleHost != null) titleHost.Content = PageTitle();
            Watch();

            if (string.IsNullOrEmpty(tab.Search) && tab.Loc == "home") { list = null; content.Content = HomePage(); Status(); return; }
            if (string.IsNullOrEmpty(tab.Search) && tab.Loc == "pc") { list = null; content.Content = PcPage(); Status(); return; }
            if (tab.Loc == "bin") { list = null; content.Content = BinPage(); Status(); return; }

            var keep = keepSelection && list != null ? list.SelectedItems.Cast<FileItem>().Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
            if (list == null || !(content.Content is FrameworkElement fe && fe.Tag as string == "listing")) content.Content = Listing();
            string loc = tab.Loc, search = tab.Search; bool hidden = Settings.FilesHidden;
            if (!string.IsNullOrEmpty(search))
            {
                items.Clear(); Status("Searching…");
                string root = loc == "home" || loc == "pc" ? KnownFolders.User : loc;
                Task.Run(() => SearchFiles(root, search, hidden, ct));
                return;
            }
            Task.Run(() =>
            {
                var res = List(loc, hidden);
                if (ct.IsCancellationRequested) return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    Fill(res);
                    if (keep != null) foreach (var i in items.Where(i => keep.Contains(i.Path))) list.SelectedItems.Add(i);
                    if (pendingSelect != null)
                    {
                        var hit = items.FirstOrDefault(i => string.Equals(i.Path, pendingSelect, StringComparison.OrdinalIgnoreCase));
                        if (hit != null) { list.SelectedItem = hit; list.ScrollIntoView(hit); }
                        pendingSelect = null;
                    }
                    Status();
                }));
            });
        }

        object PageTitle()
        {
            string t = !string.IsNullOrEmpty(tab.Search) ? "Search results" : TabTitle(tab);
            if (StyleName == "minimal") return Txt(t, 16, P.Text, true);
            var hour = DateTime.Now.Hour;
            var greet = hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
            var big = Txt(t, 24, P.Text, true);
            if (tab.Loc == "home" && string.IsNullOrEmpty(tab.Search)) return Col(Txt(greet, 12, P.Sub), big);
            return big;
        }

        static List<FileItem> List(string loc, bool hidden)
        {
            var res = new List<FileItem>();
            try
            {
                foreach (var fi in new DirectoryInfo(loc).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }))
                {
                    var it = Make(fi, hidden);
                    if (it != null) res.Add(it);
                }
            }
            catch { }
            return res;
        }

        static FileItem Make(FileSystemInfo fi, bool hidden)
        {
            bool h = (fi.Attributes & FileAttributes.Hidden) != 0, sys = (fi.Attributes & FileAttributes.System) != 0;
            if ((h || sys) && !hidden) return null;
            if (fi.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) && !hidden) return null;
            bool dir = (fi.Attributes & FileAttributes.Directory) != 0;
            long size = 0; if (!dir && fi is FileInfo f) try { size = f.Length; } catch { }
            return new FileItem { Path = fi.FullName, Name = fi.Name, IsDir = dir, Size = size, Modified = fi.LastWriteTime, Created = fi.CreationTime, Hidden = h || sys };
        }

        void SearchFiles(string root, string q, bool hidden, CancellationToken ct)
        {
            var batch = new List<FileItem>(); int total = 0;
            void Flush(bool final)
            {
                var b = batch.ToList(); batch.Clear();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    foreach (var i in b) { Prepare(i); items.Add(i); }
                    Status(final ? null : "Searching…");
                }));
            }
            try
            {
                var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = hidden ? 0 : FileAttributes.Hidden | FileAttributes.System };
                foreach (var fi in new DirectoryInfo(root).EnumerateFileSystemInfos("*" + q + "*", opts))
                {
                    if (ct.IsCancellationRequested) return;
                    var it = Make(fi, hidden); if (it == null) continue;
                    it.Folder = System.IO.Path.GetDirectoryName(fi.FullName);
                    batch.Add(it);
                    if (++total >= 3000) break;
                    if (batch.Count >= 60) Flush(false);
                }
            }
            catch { }
            if (!ct.IsCancellationRequested) Flush(true);
        }

        void Fill(List<FileItem> res)
        {
            items.Clear();
            foreach (var i in Sort(res)) { Prepare(i); items.Add(i); }
        }

        // Downloads keeps its own sort (newest first by default, like File Explorer); other folders share one.
        bool InDownloads => tab != null && string.Equals(tab.Loc?.TrimEnd('\\'), KnownFolders.Downloads.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(tab.Search);
        string SortKey
        {
            get => InDownloads ? Settings.FilesDownloadsSort ?? "modified" : Settings.FilesSort;
            set { if (InDownloads) Settings.FilesDownloadsSort = value; else Settings.FilesSort = value; }
        }
        bool SortDesc
        {
            get => InDownloads ? Settings.FilesDownloadsSortDesc : Settings.FilesSortDesc;
            set { if (InDownloads) Settings.FilesDownloadsSortDesc = value; else Settings.FilesSortDesc = value; }
        }

        IEnumerable<FileItem> Sort(IEnumerable<FileItem> src)
        {
            bool desc = SortDesc;
            IOrderedEnumerable<FileItem> o = src.OrderBy(i => i.IsDir ? 0 : 1);
            switch (SortKey)
            {
                case "modified": o = desc ? o.ThenBy(i => i.Modified) : o.ThenByDescending(i => i.Modified); break;
                case "size": o = desc ? o.ThenBy(i => i.Size) : o.ThenByDescending(i => i.Size); break;
                case "type": o = desc ? o.ThenByDescending(i => i.Ext, StringComparer.OrdinalIgnoreCase) : o.ThenBy(i => i.Ext, StringComparer.OrdinalIgnoreCase); break;
                default: o = desc ? o.ThenByDescending(i => i.Name, NaturalComparer.Instance) : o.ThenBy(i => i.Name, NaturalComparer.Instance); break;
            }
            return o;
        }

        /// The name to show and the first icon; thumbnails follow from the background thread.
        void Prepare(FileItem i)
        {
            i.Display = i.IsDir || Settings.FilesExtensions ? i.Name : System.IO.Path.GetFileNameWithoutExtension(i.Name);
            i.Cut = cutPaths.Contains(i.Path);
            int px = Settings.FilesView == "gallery" ? 256 : Settings.FilesView == "icons" ? 96 : 32;
            if (i.IsDir) { i.Icon = IconArt.Get(ArtFor(i.Path), px >= 96 ? 128 : 64); return; }
            i.Icon = FileIcons.Get(i.Path, px >= 96 ? 96 : 32);
            // pictures, videos and PDFs show their own picture in every view, small ones too
            if (FileIcons.HasThumb(i.Path)) FileIcons.Thumb(i.Path, px >= 96 ? px : 64, img => i.Icon = img);
        }

        internal static string ArtFor(string loc)
        {
            if (loc == "home") return "user";
            if (loc == "pc") return "thispc";
            if (string.IsNullOrEmpty(loc)) return "folder";
            var l = loc.TrimEnd('\\');
            bool Eq(string p) => string.Equals(l, p?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            if (l.Length <= 2) return "drive";
            if (Eq(KnownFolders.Desktop)) return "desktop";
            if (Eq(KnownFolders.Downloads)) return "downloads";
            if (Eq(KnownFolders.Documents)) return "documents";
            if (Eq(KnownFolders.Pictures)) return "pictures";
            if (Eq(KnownFolders.Music)) return "music";
            if (Eq(KnownFolders.Videos)) return "videos";
            if (Eq(KnownFolders.User)) return "user";
            return "folder";
        }

        void Watch()
        {
            watcher?.Dispose(); watcher = null;
            if (!Directory.Exists(tab.Loc) || !string.IsNullOrEmpty(tab.Search)) return;
            try
            {
                watcher = new FileSystemWatcher(tab.Loc) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite };
                FileSystemEventHandler h = (s, e) => Dispatcher.BeginInvoke(new Action(() => { reloadTimer.Stop(); reloadTimer.Start(); }));
                watcher.Created += h; watcher.Deleted += h; watcher.Changed += h; watcher.Renamed += (s, e) => h(s, e);
                watcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        // =====================================================================================
        // Pages
        // =====================================================================================
        FrameworkElement HomePage()
        {
            var col = new StackPanel { Margin = new Thickness(0, 0, 6, 20) };
            if (titleHost == null) { var t = PageTitle() as FrameworkElement; t.Margin = new Thickness(0, 0, 0, 16); col.Children.Add(t); }
            var fh = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            fh.Children.Add(Txt("Folders", 17, P.Text, true));
            col.Children.Add(fh);
            var grid = new UniformGrid { Columns = 6, Margin = new Thickness(-6, 0, -6, 0) };
            foreach (var p in Places().Skip(1).Take(6)) grid.Children.Add(FolderCard(p));
            col.Children.Add(grid);

            var two = new Grid { Margin = new Thickness(0, 22, 0, 0) };
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var recent = new StackPanel();
            var recentCard = Card(Col(Txt("Recent files", 15, P.Text, true), recent));
            two.Children.Add(recentCard);
            var storage = new StackPanel();
            var storageCard = Card(Col(Txt("Storage", 15, P.Text, true), storage)); Grid.SetColumn(storageCard, 2);
            two.Children.Add(storageCard);
            col.Children.Add(two);

            foreach (var d in SafeDrives().Take(4)) storage.Children.Add(DriveBar(d));

            Task.Run(() =>
            {
                var files = new[] { KnownFolders.Desktop, KnownFolders.Downloads, KnownFolders.Documents, KnownFolders.Pictures, KnownFolders.Videos, KnownFolders.Music }
                    .SelectMany(f => { try { return new DirectoryInfo(f).EnumerateFiles().Where(x => (x.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 && !x.Name.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)).ToList(); } catch { return new List<FileInfo>(); } })
                    .Concat(Downloads.Recent(7))   // includes Downloads' category folders
                    .GroupBy(f => f.FullName, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                    .OrderByDescending(f => f.LastWriteTime).Take(7).ToList();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    recent.Children.Clear();
                    if (files.Count == 0) recent.Children.Add(Txt("No recent files.", 13, P.Sub));
                    foreach (var f in files) recent.Children.Add(RecentRow(f));
                }));
            });
            return Scroll(col);
        }

        FrameworkElement FolderCard(Place p)
        {
            var count = Txt("", 11.5, P.Sub); count.HorizontalAlignment = HorizontalAlignment.Center;
            var name = Txt(p.Label, 13, P.Text, true); name.HorizontalAlignment = HorizontalAlignment.Center;
            var img = new Image { Source = IconArt.Get(p.Art, 128), Width = 84, Height = 84, Margin = new Thickness(0, 0, 0, 8) };
            var b = new Button { Style = (Style)Resources["CardBtn"], Content = Col(img, name, count), Margin = new Thickness(6), Padding = new Thickness(10, 16, 10, 14) };
            b.Click += (s, e) => Go(p.Loc);
            b.MouseUp += (s, e) => { if (e.ChangedButton == MouseButton.Middle) NewTab(p.Loc); };
            AttachDrop(b, () => p.Loc);
            b.ContextMenu = new ContextMenu { Items = { MI("Open in new tab", () => NewTab(p.Loc)), MI("Open in new window", () => Open(p.Loc)), MI("Properties", () => ShowProperties(new List<string> { p.Loc })) } };
            string loc = p.Loc;
            Task.Run(() => { int n = 0; try { n = new DirectoryInfo(loc).EnumerateFileSystemInfos().Count(x => (x.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0); } catch { } Dispatcher.BeginInvoke(new Action(() => count.Text = n + (n == 1 ? " item" : " items"))); });
            return b;
        }

        FrameworkElement RecentRow(FileInfo f)
        {
            var icon = new Image { Source = FileIcons.Get(f.FullName, 32), Width = 26, Height = 26, Margin = new Thickness(0, 0, 12, 0) };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            var where = NameOf(f.DirectoryName);
            var nm = Col(Txt(f.Name, 13, P.Text), Txt(where, 11, P.Sub)); Grid.SetColumn(nm, 1);
            var when = Txt(IslandWindow.Ago(f.LastWriteTime), 12, P.Sub); Grid.SetColumn(when, 2);
            var size = Txt(Downloads.Size(f.Length), 12, P.Sub); size.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(size, 3);
            g.Children.Add(icon); g.Children.Add(nm); g.Children.Add(when); g.Children.Add(size);
            var b = new Button { Style = (Style)Resources["RowBtn"], Content = g, Margin = new Thickness(0, 2, 0, 0) };
            string path = f.FullName, dir = f.DirectoryName;
            b.Click += (s, e) => ShellOps.Open(path);
            b.ContextMenu = new ContextMenu { Items = { MI("Open", () => ShellOps.Open(path)), MI("Open file location", () => { pendingSelect = path; Navigate(dir, true); }), MI("Properties", () => ShowProperties(new List<string> { path })) } };
            return b;
        }

        FrameworkElement DriveBar(DriveInfo d)
        {
            double frac = 0; string text = "";
            try { frac = 1 - (double)d.AvailableFreeSpace / d.TotalSize; text = $"{Downloads.Size(d.TotalSize - d.AvailableFreeSpace)} of {Downloads.Size(d.TotalSize)}"; } catch { }
            var head = new DockPanel();
            var t = Txt(text, 12, P.Sub); DockPanel.SetDock(t, Dock.Right); head.Children.Add(t);
            head.Children.Add(Txt(DriveLabel(d), 13, P.Text, true));
            var track = new Grid { Height = 8, Margin = new Thickness(0, 8, 0, 0) };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = Br(P.Hover) });
            var fill = new Border { CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(P.Accent), (Color)ColorConverter.ConvertFromString(frac > 0.9 ? "#FF453A" : "#B9A9FF"), 0) };
            track.Children.Add(fill);
            track.SizeChanged += (s, e) => fill.Width = Math.Max(6, e.NewSize.Width * frac);
            var b = new Button { Style = (Style)Resources["RowBtn"], Content = Col(head, track), Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 8, 8, 10) };
            string root = d.Name; b.Click += (s, e) => Go(root);
            return b;
        }

        FrameworkElement PcPage()
        {
            var col = new StackPanel { Margin = new Thickness(0, 0, 6, 20) };
            if (titleHost == null) { var t = PageTitle() as FrameworkElement; t.Margin = new Thickness(0, 0, 0, 16); col.Children.Add(t); }
            col.Children.Add(Txt("Drives", 17, P.Text, true));
            var dg = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 10, -6, 0) };
            foreach (var d in SafeDrives())
            {
                var img = new Image { Source = IconArt.Get("drive", 96), Width = 54, Height = 54, Margin = new Thickness(0, 0, 14, 0) };
                var bar = DriveBar(d);
                var row = new DockPanel(); DockPanel.SetDock(img, Dock.Left); row.Children.Add(img); row.Children.Add(bar);
                var b = new Button { Style = (Style)Resources["CardBtn"], Content = row, Margin = new Thickness(6), Padding = new Thickness(14), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                string root = d.Name; b.Click += (s, e) => Go(root);
                AttachDrop(b, () => root);
                b.ContextMenu = new ContextMenu { Items = { MI("Open in new tab", () => NewTab(root)), MI("Properties", () => ShowProperties(new List<string> { root })) } };
                dg.Children.Add(b);
            }
            col.Children.Add(dg);
            var fh = Txt("Folders", 17, P.Text, true); fh.Margin = new Thickness(0, 22, 0, 0); col.Children.Add(fh);
            var grid = new UniformGrid { Columns = 6, Margin = new Thickness(-6, 10, -6, 0) };
            foreach (var p in Places().Skip(1).Take(6)) grid.Children.Add(FolderCard(p));
            col.Children.Add(grid);
            var other = Row(8, PillBtn("Network", () => ShellOps.OpenInExplorer("shell:NetworkPlacesFolder")), PillBtn("Recycle Bin", () => Navigate("bin", true)), PillBtn("Control Panel", () => ShellOps.Open("control.exe")));
            other.Margin = new Thickness(0, 20, 0, 0); col.Children.Add(other);
            return Scroll(col);
        }

        // ---------- the listing ----------
        FrameworkElement Listing()
        {
            string view = Settings.FilesView;
            list = new ListBox
            {
                ItemsSource = items, SelectionMode = SelectionMode.Extended, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                ItemContainerStyle = (Style)Resources["Item"], AllowDrop = true, Focusable = true, Padding = new Thickness(0)
            };
            KeyboardNavigation.SetDirectionalNavigation(list, KeyboardNavigationMode.Continue);
            ScrollViewer.SetCanContentScroll(list, view == "list" || view == "details");
            VirtualizingPanel.SetIsVirtualizing(list, true);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            if (view == "icons" || view == "gallery")
            {
                ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
                list.ItemsPanel = (ItemsPanelTemplate)XamlReader.Parse("<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><WrapPanel/></ItemsPanelTemplate>");
            }
            list.ItemTemplate = Template(view);
            // type a name to jump to it, and Ctrl+wheel to change how big things are, like File Explorer
            list.IsTextSearchEnabled = true; TextSearch.SetTextPath(list, "Name");
            list.PreviewMouseWheel += (s, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Control) return;
                e.Handled = true;
                var order = new[] { "details", "list", "icons", "gallery" };
                int i = Array.IndexOf(order, Settings.FilesView); if (i < 0) i = 2;
                int j = Math.Max(0, Math.Min(order.Length - 1, i + (e.Delta > 0 ? 1 : -1)));
                if (j == i) return;
                Settings.FilesView = order[j]; Settings.Save(); Build(); Load(true);
            };
            list.MouseDoubleClick += (s, e) => { if (ItemAt(e) is FileItem it) OpenItem(it, Keyboard.Modifiers.HasFlag(ModifierKeys.Control)); };
            list.PreviewMouseRightButtonDown += (s, e) =>
            {
                var it = ItemAt(e);
                if (it == null) list.SelectedItems.Clear();
                else if (!list.SelectedItems.Contains(it)) { list.SelectedItems.Clear(); list.SelectedItem = it; }
            };
            list.MouseRightButtonUp += (s, e) => { e.Handled = true; ShowMenu(PointToScreenPx(e.GetPosition(this))); };
            list.PreviewMouseUp += (s, e) => { if (e.ChangedButton == MouseButton.Middle && ItemAt(e) is FileItem it && it.IsDir) NewTab(it.Path); };
            list.SelectionChanged += (s, e) => { Status(); UpdateDetails(); };
            list.PreviewMouseMove += OnListMouseMove;
            list.DragOver += OnDragOver; list.Drop += OnDrop; list.DragEnter += OnDragOver;

            var host = new DockPanel { Tag = "listing" };
            if (view == "details") { var hdr = DetailsHeader(); DockPanel.SetDock(hdr, Dock.Top); host.Children.Add(hdr); }
            host.Children.Add(WrapListing(list));
            list.Loaded += (s, e) => list.Focus();
            return host;
        }

        DataTemplate Template(string view)
        {
            string ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'";
            string x = view switch
            {
                "gallery" => $@"<DataTemplate {ns}><StackPanel Width='196' Margin='6,6,6,8' Opacity='{{Binding Opacity}}'>
                    <Border Height='140' CornerRadius='10' Background='{P.CardAlt}' ClipToBounds='True'><Image Source='{{Binding Icon}}' Stretch='UniformToFill' RenderOptions.BitmapScalingMode='HighQuality'/></Border>
                    <TextBlock Text='{{Binding Display}}' Foreground='{P.Text}' FontSize='12.5' Margin='2,8,2,0' TextTrimming='CharacterEllipsis'/>
                    <TextBlock Text='{{Binding Sub}}' Foreground='{P.Sub}' FontSize='11' Margin='2,1,2,0' TextTrimming='CharacterEllipsis'/></StackPanel></DataTemplate>",
                "list" => $@"<DataTemplate {ns}><DockPanel Height='34' Opacity='{{Binding Opacity}}'>
                    <Image DockPanel.Dock='Left' Source='{{Binding Icon}}' Width='22' Height='22' Margin='10,0,12,0' RenderOptions.BitmapScalingMode='HighQuality'/>
                    <TextBlock DockPanel.Dock='Right' Text='{{Binding SizeText}}' Foreground='{P.Sub}' FontSize='12' VerticalAlignment='Center' TextAlignment='Right' Width='84' Margin='12,0,14,0'/>
                    <TextBlock DockPanel.Dock='Right' Text='{{Binding ModifiedText}}' Foreground='{P.Sub}' FontSize='12' VerticalAlignment='Center' Width='150' Margin='12,0,0,0' TextTrimming='CharacterEllipsis'/>
                    <TextBlock Text='{{Binding Display}}' Foreground='{P.Text}' FontSize='13' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/></DockPanel></DataTemplate>",
                "details" => $@"<DataTemplate {ns}><Grid Height='32' Opacity='{{Binding Opacity}}'>
                    <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='{ColW(0)}'/><ColumnDefinition Width='{ColW(1)}'/><ColumnDefinition Width='{ColW(2)}'/></Grid.ColumnDefinitions>
                    <DockPanel><Image Source='{{Binding Icon}}' Width='20' Height='20' Margin='10,0,10,0' RenderOptions.BitmapScalingMode='HighQuality'/><StackPanel VerticalAlignment='Center'><TextBlock Text='{{Binding Display}}' Foreground='{P.Text}' FontSize='13' TextTrimming='CharacterEllipsis'/><TextBlock Text='{{Binding Folder}}' Foreground='{P.Sub}' FontSize='10.5' TextTrimming='CharacterEllipsis'><TextBlock.Style><Style TargetType='TextBlock'><Style.Triggers><Trigger Property='Text' Value=''><Setter Property='Visibility' Value='Collapsed'/></Trigger><Trigger Property='Text' Value='{{x:Null}}'><Setter Property='Visibility' Value='Collapsed'/></Trigger></Style.Triggers></Style></TextBlock.Style></TextBlock></StackPanel></DockPanel>
                    <TextBlock Grid.Column='1' Text='{{Binding ModifiedText}}' Foreground='{P.Sub}' FontSize='12' VerticalAlignment='Center'/>
                    <TextBlock Grid.Column='2' Text='{{Binding TypeName}}' Foreground='{P.Sub}' FontSize='12' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/>
                    <TextBlock Grid.Column='3' Text='{{Binding SizeText}}' Foreground='{P.Sub}' FontSize='12' VerticalAlignment='Center' HorizontalAlignment='Right' Margin='0,0,12,0'/></Grid></DataTemplate>",
                _ => $@"<DataTemplate {ns}><StackPanel Width='112' Margin='4,8,4,8' Opacity='{{Binding Opacity}}'>
                    <Grid Width='80' Height='68' HorizontalAlignment='Center'><Image Source='{{Binding Icon}}' Stretch='Uniform' VerticalAlignment='Bottom' RenderOptions.BitmapScalingMode='HighQuality'/></Grid>
                    <TextBlock Text='{{Binding Display}}' Foreground='{P.Text}' FontSize='12.5' TextAlignment='Center' TextWrapping='Wrap' MaxHeight='34' TextTrimming='CharacterEllipsis' Margin='2,7,2,0'/>
                    <TextBlock Text='{{Binding Sub}}' Foreground='{P.Sub}' FontSize='11' TextAlignment='Center' TextTrimming='CharacterEllipsis' Margin='2,1,2,0'/></StackPanel></DataTemplate>",
            };
            if (view == "details") x = x.Replace("<DataTemplate " + ns, "<DataTemplate " + ns + " xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'");
            return (DataTemplate)XamlReader.Parse(x);
        }

        int ColW(int i)
        {
            var parts = (Settings.FilesColumns ?? "").Split(',');
            int[] def = { 180, 160, 90 };
            return i < parts.Length && int.TryParse(parts[i], out var w) && w >= 60 ? Math.Min(420, w) : def[i];
        }

        FrameworkElement DetailsHeader()
        {
            var g = new Grid { Height = 30, Margin = new Thickness(0, 0, 18, 4) };
            foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(ColW(0)), new GridLength(ColW(1)), new GridLength(ColW(2)) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            var cols = new[] { ("Name", "name"), ("Date modified", "modified"), ("Type", "type"), ("Size", "size") };
            for (int i = 0; i < cols.Length; i++)
            {
                var (label, key) = cols[i];
                bool on = SortKey == key;
                var t = Txt(label + (on ? (SortDesc ? "  ↓" : "  ↑") : ""), 12, on ? P.Text : P.Sub, on);
                var b = new Button { Style = (Style)Resources["CrumbBtn"], Content = t, HorizontalAlignment = i == 3 ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(i == 0 ? 6 : 0, 0, i == 3 ? 6 : 0, 0) };
                b.Click += (s, e) => { if (SortKey == key) SortDesc = !SortDesc; else { SortKey = key; SortDesc = false; } Settings.Save(); Build(); Load(true); };
                Grid.SetColumn(b, i); g.Children.Add(b);
            }
            // drag a column's left edge to resize it, like File Explorer (the Name column takes what's left)
            for (int i = 1; i < 4; i++)
            {
                int col = i;
                var grip = new System.Windows.Controls.Primitives.Thumb { Width = 9, Cursor = Cursors.SizeWE, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-5, 4, 0, 4), Opacity = 0.0001 };
                grip.MouseEnter += (s, e) => grip.Opacity = 0.35; grip.MouseLeave += (s, e) => grip.Opacity = 0.0001;
                grip.Background = Br(P.Accent);
                grip.DragDelta += (s, e) => { var cd = g.ColumnDefinitions[col]; cd.Width = new GridLength(Math.Max(60, Math.Min(420, cd.Width.Value - e.HorizontalChange))); };
                grip.DragCompleted += (s, e) =>
                {
                    Settings.FilesColumns = string.Join(",", Enumerable.Range(1, 3).Select(c => (int)g.ColumnDefinitions[c].Width.Value)); Settings.Save();
                    if (list != null && Settings.FilesView == "details") list.ItemTemplate = Template("details");
                };
                Grid.SetColumn(grip, col); g.Children.Add(grip);
            }
            var wrap = new Grid(); wrap.Children.Add(g); wrap.Children.Add(new Border { Height = 1, Background = Br(P.Line), VerticalAlignment = VerticalAlignment.Bottom });
            return wrap;
        }

        FileItem ItemAt(MouseEventArgs e)
        {
            var d = e.OriginalSource as DependencyObject;
            while (d != null && !(d is ListBoxItem)) d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return (d as ListBoxItem)?.DataContext as FileItem;
        }

        List<FileItem> Selected => list == null ? new List<FileItem>() : list.SelectedItems.Cast<FileItem>().ToList();
        IntPtr Hwnd => new WindowInteropHelper(this).Handle;

        void OpenItem(FileItem it, bool newTab)
        {
            if (it.IsDir) { if (newTab) NewTab(it.Path); else Navigate(it.Path, true); }
            else if (it.Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && Directory.Exists(LinkTarget(it.Path))) Navigate(LinkTarget(it.Path), true);
            else ShellOps.Open(it.Path);
        }

        static string LinkTarget(string lnk)
        {
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell"); dynamic sh = Activator.CreateInstance(t);
                var sc = sh.CreateShortcut(lnk); return (string)sc.TargetPath;
            }
            catch { return null; }
        }

        Point PointToScreenPx(Point p) => PointToScreen(p);



        // ---------- drag and drop ----------
        Point dragStart; FileItem dragItem;

        void AttachDrop(UIElement el, Func<string> target)
        {
            el.AllowDrop = true;
            el.DragOver += (s, e) => { var t = target(); e.Effects = t == null ? DragDropEffects.None : Effect(e, t); e.Handled = true; };
            el.DragEnter += (s, e) => { var t = target(); e.Effects = t == null ? DragDropEffects.None : Effect(e, t); e.Handled = true; };
            el.Drop += (s, e) => { var t = target(); if (t != null) DoDrop(e, t); e.Handled = true; };
        }

        string DropTarget(DragEventArgs e)
        {
            var d = e.OriginalSource as DependencyObject;
            while (d != null && !(d is ListBoxItem)) d = d is Visual ? VisualTreeHelper.GetParent(d) : null;
            if ((d as ListBoxItem)?.DataContext is FileItem it && it.IsDir) return it.Path;
            return Directory.Exists(tab.Loc) ? tab.Loc : null;
        }

        static DragDropEffects Effect(DragEventArgs e, string target)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return DragDropEffects.None;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return DragDropEffects.None;
            if (files.Any(f => string.Equals(f.TrimEnd('\\'), target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) return DragDropEffects.None;
            if ((e.KeyStates & DragDropKeyStates.ControlKey) == 0 && files.All(f => SameDir(f, target))) return DragDropEffects.None;   // already here
            if ((e.KeyStates & DragDropKeyStates.ControlKey) != 0) return DragDropEffects.Copy;
            if ((e.KeyStates & DragDropKeyStates.ShiftKey) != 0) return DragDropEffects.Move;
            if ((e.KeyStates & DragDropKeyStates.AltKey) != 0) return DragDropEffects.Link;
            bool sameDrive = string.Equals(System.IO.Path.GetPathRoot(files[0]), System.IO.Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase);
            return sameDrive ? DragDropEffects.Move : DragDropEffects.Copy;
        }


        static void MakeShortcut(string file, string folder)
        {
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell"); dynamic sh = Activator.CreateInstance(t);
                var sc = sh.CreateShortcut(System.IO.Path.Combine(folder, System.IO.Path.GetFileNameWithoutExtension(file.TrimEnd('\\')) + " - Shortcut.lnk"));
                sc.TargetPath = file; sc.Save();
            }
            catch { }
        }

        // ---------- commands ----------
        string Here => Directory.Exists(tab.Loc) ? tab.Loc : null;

        void NewFolder()
        {
            if (Here == null) { Navigate(KnownFolders.Documents, true); return; }
            var p = ShellOps.NewFolder(Here);
            pendingRename = p;
            reloadTimer.Stop(); LoadThenRename();
        }
        string pendingRename;
        void LoadThenRename()
        {
            var target = pendingRename; pendingRename = null;
            var res = List(tab.Loc, Settings.FilesHidden);
            Fill(res);
            var it = items.FirstOrDefault(i => string.Equals(i.Path, target, StringComparison.OrdinalIgnoreCase));
            if (it != null) { list.SelectedItem = it; Dispatcher.BeginInvoke(new Action(() => StartRename(it)), DispatcherPriority.Loaded); }
        }
        void NewFile(string name, string ext)
        {
            if (Here == null) return;
            pendingRename = ShellOps.NewFile(Here, name, ext);
            reloadTimer.Stop(); LoadThenRename();
        }


        void SetView(string v) { Settings.FilesView = v; Settings.Save(); Build(); Load(true); }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (DialogOpen) return;   // the dialog handles its own keys
            var mod = Keyboard.Modifiers;
            bool inText = Keyboard.FocusedElement is TextBox;
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            bool H(Action a) { a(); e.Handled = true; return true; }
            if (mod == ModifierKeys.Alt && k == Key.Left) { H(GoBack); return; }
            if (mod == ModifierKeys.Alt && k == Key.Right) { H(GoForward); return; }
            if (mod == ModifierKeys.Alt && k == Key.Up) { H(GoUp); return; }
            if (mod == ModifierKeys.Alt && k == Key.Enter) { H(() => { var s = Selected; ShowProperties(s.Count > 0 ? s.Select(i => i.Path).ToList() : new List<string> { Here ?? KnownFolders.User }); }); return; }
            if (k == Key.F5) { H(() => Load(true)); return; }
            if (mod == ModifierKeys.Control && (k == Key.E || k == Key.F)) { H(() => { searchBox?.Focus(); searchBox?.SelectAll(); }); return; }
            if (mod == ModifierKeys.Control && k == Key.L || k == Key.F4 && mod == ModifierKeys.None) { H(() => { if (crumbs is DockPanel dp) EditAddress(dp); }); return; }
            if (mod == (ModifierKeys.Control | ModifierKeys.Shift) && k == Key.T) { H(ReopenTab); return; }
            if (mod == ModifierKeys.Control && k == Key.T) { H(() => NewTab(tab.Loc)); return; }
            if (mod == ModifierKeys.Control && k == Key.W) { H(() => CloseTab(tab)); return; }
            if (mod == ModifierKeys.Control && k == Key.N) { H(() => Open(tab.Loc)); return; }
            if (mod == ModifierKeys.Control && k == Key.Tab && tabs.Count > 1) { H(() => { tab = tabs[(tabs.IndexOf(tab) + 1) % tabs.Count]; Build(); Load(true); }); return; }
            if (mod == (ModifierKeys.Control | ModifierKeys.Shift) && k == Key.N) { H(NewFolder); return; }
            if (inText) return;
            if (k == Key.Back && mod == ModifierKeys.None) { H(GoBack); return; }
            if (list == null) return;
            if (k == Key.Enter && mod == ModifierKeys.None) { var s = Selected; if (s.Count == 1) H(() => OpenItem(s[0], false)); else if (s.Count > 1) H(() => { foreach (var i in s.Where(i => !i.IsDir).Take(15)) ShellOps.Open(i.Path); }); return; }
            if (k == Key.F2) { var s = Selected; if (s.Count >= 1) H(() => StartRename(s[0])); return; }
            if (k == Key.Escape && mod == ModifierKeys.None && list.SelectedItems.Count > 0) { H(() => list.SelectedItems.Clear()); return; }
            if (mod == (ModifierKeys.Control | ModifierKeys.Shift) && k == Key.C) { H(CopyPaths); return; }
            if (mod == ModifierKeys.Control && k == Key.D) { H(() => DeleteSel(false)); return; }
            if (mod == ModifierKeys.Control && k == Key.I) { H(InvertSelection); return; }
            if (k == Key.Delete) { H(() => DeleteSel(mod.HasFlag(ModifierKeys.Shift))); return; }
            if (mod == ModifierKeys.Control && k == Key.C) { H(() => CopySel(false)); return; }
            if (mod == ModifierKeys.Control && k == Key.X) { H(() => CopySel(true)); return; }
            if (mod == ModifierKeys.Control && k == Key.V) { H(Paste); return; }
            if (mod == ModifierKeys.Control && k == Key.A) { H(() => list.SelectAll()); return; }
            if (mod == ModifierKeys.Control && k == Key.Z) { H(UndoLast); return; }
            if (k == Key.Apps || mod == ModifierKeys.Shift && k == Key.F10)
            {
                H(() =>
                {
                    var c = list.SelectedItem != null ? list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as FrameworkElement : null;
                    if (mod == ModifierKeys.Shift) NativeMenu(c != null ? c.PointToScreen(new Point(20, c.ActualHeight / 2)) : list.PointToScreen(new Point(40, 40)));
                    else ShowMenu(default, (UIElement)c ?? list);
                });
            }
        }

        /// Undo the last file operation, the way Explorer does (Windows keeps the undo list).
        void SendUndo()
        {
            if (Here == null) return;
            ShellOps.OwnVerb = v => false;
            // the folder's background menu has Undo when there is something to undo; Explorer's shortcut does the same
            try
            {
                var t = Type.GetTypeFromProgID("Shell.Application"); dynamic sh = Activator.CreateInstance(t);
                var f = sh.NameSpace(Here); var self = f?.Self;
                foreach (var verb in self.Verbs()) { string n = ((string)verb.Name).Replace("&", ""); if (n.StartsWith("Undo", StringComparison.OrdinalIgnoreCase)) { verb.DoIt(); return; } }
            }
            catch { }
        }

        // ---------- menus ----------
        void NewMenu()
        {
            var m = new ContextMenu();
            m.Items.Add(MI("Folder", NewFolder, "Ctrl+Shift+N"));
            m.Items.Add(new Separator());
            m.Items.Add(MI("Text document", () => NewFile("New Text Document", ".txt")));
            m.Items.Add(MI("Word document", () => NewFile("New Document", ".docx")));
            m.Items.Add(MI("More…", () => NativeMenu(MousePx())));
            OpenMenu(m);
        }

        Point MousePx() { Native.GetCursorPos(out var p); return new Point(p.x, p.y); }

        void SortMenu()
        {
            var m = new ContextMenu();
            foreach (var (k, l) in new[] { ("name", "Name"), ("modified", "Date modified"), ("type", "Type"), ("size", "Size") })
            {
                var i = MI(l, () => { SortKey = k; Settings.Save(); Build(); Load(true); }); i.IsCheckable = true; i.IsChecked = SortKey == k; m.Items.Add(i);
            }
            m.Items.Add(new Separator());
            var asc = MI("Ascending", () => { SortDesc = false; Settings.Save(); Build(); Load(true); }); asc.IsCheckable = true; asc.IsChecked = !SortDesc; m.Items.Add(asc);
            var desc = MI("Descending", () => { SortDesc = true; Settings.Save(); Build(); Load(true); }); desc.IsCheckable = true; desc.IsChecked = SortDesc; m.Items.Add(desc);
            OpenMenu(m);
        }

        void ViewMenu()
        {
            var m = new ContextMenu();
            foreach (var (v, l) in new[] { ("icons", "Icons"), ("gallery", "Gallery"), ("list", "List"), ("details", "Details") })
            { var i = MI(l, () => SetView(v)); i.IsCheckable = true; i.IsChecked = Settings.FilesView == v; m.Items.Add(i); }
            m.Items.Add(new Separator());
            AddShowToggles(m);
            OpenMenu(m);
        }

        void AddShowToggles(ItemsControl m)
        {
            var dp = MI("Details pane", ToggleDetails); dp.IsCheckable = true; dp.IsChecked = Settings.FilesDetailsPane; m.Items.Add(dp);
            var ext = MI("File name extensions", () => { Settings.FilesExtensions = !Settings.FilesExtensions; Settings.Save(); Build(); Load(true); }); ext.IsCheckable = true; ext.IsChecked = Settings.FilesExtensions; m.Items.Add(ext);
            var hid = MI("Hidden items", () => { Settings.FilesHidden = !Settings.FilesHidden; Settings.Save(); Build(); Load(true); }); hid.IsCheckable = true; hid.IsChecked = Settings.FilesHidden; m.Items.Add(hid);
        }

        void AppearanceMenu()
        {
            var m = new ContextMenu();
            m.Items.Add(new MenuItem { Header = "Style", IsEnabled = false });
            foreach (var (s, l) in new[] { ("dashboard", "Dashboard"), ("midnight", "Midnight"), ("minimal", "Minimal") })
            { var i = MI(l, () => { Settings.FilesStyle = s; Settings.Save(); RebuildAll(); }); i.IsCheckable = true; i.IsChecked = StyleName == s; m.Items.Add(i); }
            m.Items.Add(new Separator());
            m.Items.Add(new MenuItem { Header = "Theme", IsEnabled = false });
            foreach (var (t, l) in new[] { ("system", "Match Windows"), ("light", "Light"), ("dark", "Dark") })
            { var i = MI(l, () => { Settings.FilesTheme = t; Settings.Save(); RebuildAll(); }); i.IsCheckable = true; i.IsChecked = Settings.FilesTheme == t; m.Items.Add(i); }
            OpenMenu(m);
        }

        void MoreMenu()
        {
            var m = new ContextMenu();
            m.Items.Add(MI("New window", () => Open(tab.Loc), "Ctrl+N"));
            m.Items.Add(MI("New tab", () => NewTab(tab.Loc), "Ctrl+T"));
            m.Items.Add(new Separator());
            if (Here != null)
            {
                bool pinned = Settings.FilesPins.Any(x => string.Equals(x, Here, StringComparison.OrdinalIgnoreCase));
                var here = Here;
                m.Items.Add(MI(pinned ? "Unpin from sidebar" : "Pin to sidebar", () =>
                {
                    if (pinned) Settings.FilesPins.RemoveAll(x => string.Equals(x, here, StringComparison.OrdinalIgnoreCase)); else Settings.FilesPins.Add(here);
                    Settings.Save(); RebuildAll();
                }));
            }
            m.Items.Add(MI("Select all", () => list?.SelectAll(), "Ctrl+A"));
            m.Items.Add(MI("Paste", Paste, "Ctrl+V"));
            m.Items.Add(MI("Undo", SendUndo, "Ctrl+Z"));
            m.Items.Add(new Separator());
            AddShowToggles(m);
            m.Items.Add(new Separator());
            if (Here != null)
            {
                var here = Here;
                m.Items.Add(MI("Open in Terminal", () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("wt.exe", $"-d \"{here}\"") { UseShellExecute = true }); } catch { ShellOps.Open("cmd.exe"); } }));
                m.Items.Add(MI("Open in File Explorer", () => ShellOps.OpenInExplorer(here)));
                m.Items.Add(MI("Properties", () => ShowProperties(new List<string> { here }), "Alt+Enter"));
            }
            var ap = new MenuItem { Header = "Appearance" };
            foreach (var (s, l) in new[] { ("dashboard", "Dashboard"), ("midnight", "Midnight"), ("minimal", "Minimal") })
            { var i = MI(l, () => { Settings.FilesStyle = s; Settings.Save(); RebuildAll(); }); i.IsCheckable = true; i.IsChecked = StyleName == s; ap.Items.Add(i); }
            ap.Items.Add(new Separator());
            foreach (var (t, l) in new[] { ("system", "Match Windows"), ("light", "Light"), ("dark", "Dark") })
            { var i = MI(l, () => { Settings.FilesTheme = t; Settings.Save(); RebuildAll(); }); i.IsCheckable = true; i.IsChecked = Settings.FilesTheme == t; ap.Items.Add(i); }
            m.Items.Insert(0, ap); m.Items.Insert(1, new Separator());
            OpenMenu(m);
        }

        void OpenMenu(ContextMenu m)
        {
            m.Placement = PlacementMode.MousePoint;
            m.PlacementTarget = this;
            m.IsOpen = true;
        }

        MenuItem MI(string header, Action a, string gesture = null)
        {
            var i = new MenuItem { Header = header, InputGestureText = gesture ?? "" };
            i.Click += (s, e) => a();
            return i;
        }

        // ---------- status and the details pane ----------
        void Status(string busy = null)
        {
            string left;
            if (list == null) left = tab.Loc == "home" ? "Home" : tab.Loc == "bin" ? "Recycle Bin" : "This PC";
            else
            {
                var s = Selected;
                left = items.Count + (items.Count == 1 ? " item" : " items");
                if (s.Count > 0) { left += $"   ·   {s.Count} selected"; long size = s.Where(i => !i.IsDir).Sum(i => i.Size); if (size > 0) left += $"  {Downloads.Size(size)}"; }
                if (busy != null) left += "   ·   " + busy;
            }
            string right = Here != null ? DriveFree(System.IO.Path.GetPathRoot(Here)) + " on " + System.IO.Path.GetPathRoot(Here).TrimEnd('\\') : "";
            if (StyleName == "minimal") { if (statusRight != null) statusRight.Text = left + (right.Length > 0 ? ",  " + right : ""); }
            else { if (statusLeft != null) statusLeft.Text = left; if (statusRight != null) statusRight.Text = right; }
        }

        void UpdateDetails()
        {
            if (detailsPane == null || detailsPane.Visibility != Visibility.Visible) return;
            var s = Selected;
            var col = new StackPanel();
            if (s.Count == 0) { col.Children.Add(Txt("Select a file to see its details.", 13, P.Sub)); detailsPane.Child = col; return; }
            var it = s[0];
            var img = new Image { Source = it.Icon, Height = 170, Stretch = Stretch.Uniform, Margin = new Thickness(0, 4, 0, 16), RenderTransformOrigin = new Point(0.5, 0.5) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var preview = s.Count == 1 ? Preview(it) : null;
            if (preview != null) col.Children.Add(preview);
            else
            {
                if (!it.IsDir) FileIcons.Thumb(it.Path, 256, t => img.Source = t);
                col.Children.Add(img);
            }
            var name = Txt(s.Count > 1 ? s.Count + " items selected" : it.Name, 15, P.Text, true); name.TextWrapping = TextWrapping.Wrap; col.Children.Add(name);
            if (s.Count == 1)
            {
                col.Children.Add(Txt(it.TypeName, 12, P.Sub));
                void Prop(string k, string v) { if (string.IsNullOrEmpty(v)) return; var r = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; var kt = Txt(k, 12, P.Sub); kt.Width = 80; DockPanel.SetDock(kt, Dock.Left); r.Children.Add(kt); var vt = Txt(v, 12, P.Text); vt.TextWrapping = TextWrapping.Wrap; r.Children.Add(vt); col.Children.Add(r); }
                var spacer = new Border { Height = 8 }; col.Children.Add(spacer);
                Prop("Size", it.IsDir ? "" : Downloads.Size(it.Size));
                Prop("Modified", it.ModifiedText);
                Prop("Created", it.Created.ToString("MMM d, yyyy  h:mm tt", System.Globalization.CultureInfo.InvariantCulture));
                Prop("Location", System.IO.Path.GetDirectoryName(it.Path));
                var btns = Row(8, AccentBtn("Open", () => OpenItem(it, false)), PillBtn("Properties", () => ShowProperties(s.Select(x => x.Path).ToList())));
                btns.Margin = new Thickness(0, 18, 0, 0); col.Children.Add(btns);
            }
            else Prop2(col, "Total size", Downloads.Size(s.Where(i => !i.IsDir).Sum(i => i.Size)));
            detailsPane.Child = Scroll(col);
        }
        void Prop2(Panel col, string k, string v) { var t = Txt(k + ": " + v, 12, P.Sub); t.Margin = new Thickness(0, 8, 0, 0); col.Children.Add(t); }

        // =====================================================================================
        // Little helpers
        // =====================================================================================
        static SolidColorBrush Br(string hex) => UI.Br(hex);
        TextBlock Txt(string s, double size, string color, bool bold = false) => new TextBlock { Text = s, FontSize = size, Foreground = Br(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = UI.Font };
        static Viewbox Ico(string data, string color, double size, double stroke) => UI.Icon(data, color, size, stroke);
        static StackPanel Col(params UIElement[] els) { var s = new StackPanel(); foreach (var e in els) s.Children.Add(e); return s; }
        static StackPanel Row(double gap, params UIElement[] els)
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < els.Length; i++) { if (i > 0 && els[i] is FrameworkElement fe) fe.Margin = new Thickness(gap, fe.Margin.Top, fe.Margin.Right, fe.Margin.Bottom); s.Children.Add(els[i]); }
            return s;
        }
        ToolTip Tip(string s) => new ToolTip { Content = s };
        ScrollViewer Scroll(UIElement c) => new ScrollViewer { Content = c, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, PanningMode = PanningMode.VerticalOnly };
        Border Card(UIElement c) => new Border { Background = Br(P.Card), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(P.Radius + 6), Padding = new Thickness(18, 16, 18, 14), Child = c };

        Button IconBtn(string glyph, string tip, Action a)
        {
            var b = new Button { Style = (Style)Resources["IconBtn"], Content = Ico(glyph, P.Text, 16, 1.9), ToolTip = Tip(tip) };
            b.Click += (s, e) => a();
            return b;
        }
        Button PillBtn(string text, Action a)
        {
            var b = new Button { Style = (Style)Resources["PillBtn"], Content = Txt(text, 12.5, P.Text) };
            b.Click += (s, e) => a();
            return b;
        }
        Button AccentBtn(string text, Action a)
        {
            var b = new Button { Style = (Style)Resources["AccentBtn"], Content = Txt(text, 12.5, P.OnAccent, true) };
            b.Click += (s, e) => a();
            return b;
        }

        /// The look of buttons, fields, list items, menus, tooltips and scroll bars for this palette.
        static ResourceDictionary Res(FilesPalette p)
        {
            string r = p.Radius.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string shadow = p.Dark ? "0.45" : "0.16";
            string x = @"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
<Style x:Key='IconBtn' TargetType='Button'><Setter Property='Background' Value='Transparent'/><Setter Property='Width' Value='34'/><Setter Property='Height' Value='34'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='$R'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='$Hover'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.7'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.35'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='SideBtn' TargetType='Button'><Setter Property='Background' Value='Transparent'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/><Setter Property='Margin' Value='0,1,0,1'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='$R' Padding='10,8,10,8'><ContentPresenter/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='$Hover'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='TabBtn' TargetType='Button'><Setter Property='Background' Value='Transparent'/><Setter Property='BorderBrush' Value='Transparent'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/><Setter Property='Height' Value='32'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='$R' Padding='12,0,8,0'><ContentPresenter VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.85'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='CrumbBtn' TargetType='Button'><Setter Property='Background' Value='Transparent'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='6' Padding='6,4,6,4'><ContentPresenter VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='$Hover'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='SegBtn' TargetType='Button'><Setter Property='Background' Value='Transparent'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='7' Padding='11,5,11,5'><ContentPresenter VerticalAlignment='Center'/></Border></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='PillBtn' TargetType='Button'><Setter Property='Background' Value='$Card'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/><Setter Property='Height' Value='34'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='$Line' BorderThickness='1' CornerRadius='$R' Padding='12,0,12,0'><ContentPresenter VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='$Hover'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='AccentBtn' TargetType='Button'><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/><Setter Property='Height' Value='34'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='$Accent' CornerRadius='$R' Padding='14,0,14,0'><ContentPresenter VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.88'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.75'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='DangerBtn' TargetType='Button'><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/><Setter Property='Height' Value='34'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='#E5484D' CornerRadius='$R' Padding='14,0,14,0'><ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.88'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.75'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType='CheckBox'><Setter Property='Cursor' Value='Hand'/><Setter Property='Foreground' Value='$Text'/><Setter Property='Focusable' Value='False'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'><StackPanel Orientation='Horizontal' Background='Transparent'><Border x:Name='box' Width='18' Height='18' CornerRadius='5' BorderBrush='$Sub' BorderThickness='1.5' Background='Transparent' VerticalAlignment='Center'><Path x:Name='tick' Data='M5 12l5 5 9-10' Stroke='White' StrokeThickness='2.4' Stretch='Uniform' Margin='3' Visibility='Collapsed'/></Border><ContentPresenter Margin='8,0,0,0' VerticalAlignment='Center'/></StackPanel>
<ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='box' Property='Background' Value='$Accent'/><Setter TargetName='box' Property='BorderBrush' Value='$Accent'/><Setter TargetName='tick' Property='Visibility' Value='Visible'/></Trigger><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='$Accent'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='CardBtn' TargetType='Button'><Setter Property='Background' Value='$CardAlt'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/><Setter Property='HorizontalContentAlignment' Value='Center'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='$Line' BorderThickness='1' CornerRadius='16' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='$Hover'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.8'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='RowBtn' TargetType='Button'><Setter Property='Background' Value='Transparent'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='Padding' Value='8,7,8,7'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='10' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='$Hover'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='CapBtn' TargetType='Button'><Setter Property='Background' Value='Transparent'/><Setter Property='Width' Value='46'/><Setter Property='Height' Value='34'/><Setter Property='Focusable' Value='False'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='$Hover'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='CloseBtn' TargetType='Button' BasedOn='{StaticResource CapBtn}'>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#E81123'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='DotBtn' TargetType='Button'><Setter Property='Width' Value='13'/><Setter Property='Height' Value='13'/><Setter Property='Focusable' Value='False'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border Background='{TemplateBinding Background}' CornerRadius='6.5'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Field' TargetType='TextBox'><Setter Property='Background' Value='$Field'/><Setter Property='Foreground' Value='$Text'/><Setter Property='CaretBrush' Value='$Text'/><Setter Property='SelectionBrush' Value='$Accent'/><Setter Property='FontSize' Value='13'/><Setter Property='VerticalContentAlignment' Value='Center'/><Setter Property='BorderBrush' Value='$Line'/><Setter Property='BorderThickness' Value='1'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'><Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='$R'><ScrollViewer x:Name='PART_ContentHost' Margin='{TemplateBinding Padding}' VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='$Accent'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='Item' TargetType='ListBoxItem'><Setter Property='Padding' Value='0'/><Setter Property='Margin' Value='0,1,0,1'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='FocusVisualStyle' Value='{x:Null}'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'><Border x:Name='b' Background='Transparent' BorderBrush='Transparent' BorderThickness='1' CornerRadius='$R'><ContentPresenter/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='$Hover'/></Trigger><Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='$Sel'/><Setter TargetName='b' Property='BorderBrush' Value='$SelLine'/></Trigger><Trigger Property='Tag' Value='drop'><Setter TargetName='b' Property='Background' Value='$Sel'/><Setter TargetName='b' Property='BorderBrush' Value='$Accent'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType='ToolTip'><Setter Property='Background' Value='$Menu'/><Setter Property='Foreground' Value='$Text'/><Setter Property='BorderBrush' Value='$Line'/><Setter Property='FontSize' Value='12'/><Setter Property='Padding' Value='9,5,9,5'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToolTip'><Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='7' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType='ContextMenu'><Setter Property='Foreground' Value='$Text'/><Setter Property='FontSize' Value='13'/><Setter Property='HasDropShadow' Value='False'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'><Border Background='$Menu' BorderBrush='$Line' BorderThickness='1' CornerRadius='12' Padding='5' Margin='0,0,14,14' MinWidth='230' Opacity='0'><Border.RenderTransform><TranslateTransform Y='-5'/></Border.RenderTransform><Border.Effect><DropShadowEffect BlurRadius='24' ShadowDepth='5' Direction='270' Opacity='$Shadow'/></Border.Effect>
<Border.Triggers><EventTrigger RoutedEvent='FrameworkElement.Loaded'><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetProperty='Opacity' To='1' Duration='0:0:0.12'/><DoubleAnimation Storyboard.TargetProperty='(UIElement.RenderTransform).(TranslateTransform.Y)' To='0' Duration='0:0:0.16'><DoubleAnimation.EasingFunction><CubicEase EasingMode='EaseOut'/></DoubleAnimation.EasingFunction></DoubleAnimation></Storyboard></BeginStoryboard></EventTrigger></Border.Triggers><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle'/></Border></ControlTemplate></Setter.Value></Setter></Style>
<Style x:Key='{x:Static MenuItem.SeparatorStyleKey}' TargetType='Separator'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Separator'><Border Height='1' Background='$Line' Margin='8,4,8,4'/></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType='MenuItem'><Setter Property='Foreground' Value='$Text'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'><Grid>
<Border x:Name='b' Background='Transparent' CornerRadius='7' Padding='8,7,10,7'><Grid><Grid.ColumnDefinitions><ColumnDefinition Width='28'/><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
<ContentPresenter x:Name='ico' ContentSource='Icon' Width='16' Height='16' HorizontalAlignment='Left' VerticalAlignment='Center'/><Path x:Name='chk' Data='M5 12l5 5 9-10' Stroke='$Accent' StrokeThickness='2' Width='14' Height='14' Stretch='Uniform' Visibility='Collapsed' VerticalAlignment='Center'/>
<ContentPresenter Grid.Column='1' ContentSource='Header' RecognizesAccessKey='True' VerticalAlignment='Center'/>
<TextBlock Grid.Column='2' Text='{TemplateBinding InputGestureText}' Foreground='$Sub' FontSize='11.5' Margin='24,0,0,0' VerticalAlignment='Center'/>
<Path x:Name='arr' Grid.Column='3' Data='M9 6l6 6-6 6' Stroke='$Sub' StrokeThickness='2' Width='10' Height='10' Stretch='Uniform' Margin='12,0,0,0' Visibility='Collapsed' VerticalAlignment='Center'/></Grid></Border>
<Popup x:Name='PART_Popup' Placement='Right' HorizontalOffset='-2' VerticalOffset='-5' IsOpen='{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>
<Border Background='$Menu' BorderBrush='$Line' BorderThickness='1' CornerRadius='10' Padding='4' Margin='0,0,12,12' MinWidth='180'><Border.Effect><DropShadowEffect BlurRadius='18' ShadowDepth='4' Opacity='$Shadow'/></Border.Effect><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle'/></Border></Popup></Grid>
<ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='$Hover'/></Trigger><Trigger Property='IsChecked' Value='True'><Setter TargetName='chk' Property='Visibility' Value='Visible'/><Setter TargetName='ico' Property='Visibility' Value='Collapsed'/></Trigger>
<Trigger Property='Role' Value='SubmenuHeader'><Setter TargetName='arr' Property='Visibility' Value='Visible'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter Property='Foreground' Value='$Sub'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType='ScrollBar'><Setter Property='Width' Value='10'/><Setter Property='MinWidth' Value='10'/><Setter Property='Background' Value='Transparent'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border x:Name='t' Background='$Thumb' CornerRadius='3' Margin='2,2,2,2' Width='6' HorizontalAlignment='Center'/>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='t' Property='Width' Value='8'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></ControlTemplate></Setter.Value></Setter>
<Style.Triggers><Trigger Property='Orientation' Value='Horizontal'><Setter Property='Height' Value='10'/><Setter Property='Width' Value='Auto'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Track x:Name='PART_Track'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='$Thumb' CornerRadius='3' Margin='2' Height='6'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></ControlTemplate></Setter.Value></Setter></Trigger></Style.Triggers></Style>
</ResourceDictionary>";
            x = x.Replace("$R", r).Replace("$Hover", p.Hover).Replace("$CardAlt", p.CardAlt).Replace("$Card", p.Card).Replace("$Line", p.Line).Replace("$Accent", p.Accent)
                 .Replace("$Field", p.Field).Replace("$Text", p.Text).Replace("$SelLine", p.Dark ? "#40FFFFFF" : "#1A000000").Replace("$Sel", p.Sel).Replace("$Menu", p.Menu)
                 .Replace("$Sub", p.Sub).Replace("$Shadow", shadow).Replace("$Thumb", p.Dark ? "#55FFFFFF" : "#40000000");
            return (ResourceDictionary)XamlReader.Parse(x);
        }

        /// Line icons for the Files window.
        static class G
        {
            public const string Back = "M15 6l-6 6 6 6", Fwd = "M9 6l6 6-6 6", Up = "M12 19V5M6 11l6-6 6 6", Refresh = "M20 11a8 8 0 1 0-2.3 5.7M20 5v6h-6";
            public const string Search = "M11 4a7 7 0 1 0 0 14 7 7 0 0 0 0-14zM20 20l-4-4", More = "M5 12h.01M12 12h.01M19 12h.01", Plus = "M12 5v14M5 12h14";
            public const string Close = "M6 6l12 12M18 6L6 18", Chevron = "M9 6l6 6-6 6", Sort = "M7 4v16M4 17l3 3 3-3M17 20V4M14 7l3-3 3 3", Grid = "M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4zM13 13h7v7h-7z";
            public const string Palette = "M12 3a9 9 0 1 0 0 18c1 0 1.5-.7 1.5-1.5 0-1-1-1.3-1-2.3 0-.8.7-1.2 1.5-1.2H16a5 5 0 0 0 5-5c0-4.4-4-8-9-8zM7.5 11h.01M10 7.5h.01M14.5 7.5h.01M17 11h.01";
            public const string Home = "M3 11l9-7 9 7v9H3zM10 20v-5h4v5", Desktop = "M3 5h18v12H3zM3 14h18M9 21h6", Download = "M12 7v8m-4-4 4 4 4-4M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0";
            public const string Doc = "M7 3h7l5 5v13H7zM14 3v5h5", Picture = "M3 5h18v14H3zM3 16l5-5 5 5 3-3 5 5M15 9h.01", Music = "M9 18V5l11-2v13M9 18a3 3 0 1 1-6 0 3 3 0 0 1 6 0M20 16a3 3 0 1 1-6 0 3 3 0 0 1 6 0";
            public const string Film = "M4 4h16v16H4zM8 4v16M16 4v16M4 9h4M4 15h4M16 9h4M16 15h4", Folder = "M3 6h6l2 2h10v11H3z", Pc = "M3 4h18v12H3zM8 20h8M12 16v4";
            public const string Info = "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM12 11v5M12 8h.01", Check = "M5 12l5 5 9-10", Copy = "M9 9h11v11H9zM5 15H4V4h11v1", Cut = "M6 9a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM6 21a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM20 4L8.1 15.9M14.5 14.5L20 20M8.1 8.1L12 12";
            public const string Rename = "M4 20h4L19 9l-4-4L4 16zM13.5 6.5l4 4", Link = "M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1", Open = "M14 4h6v6M20 4l-9 9M18 14v6H4V6h6";
            public const string Tab = "M3 6h7l2 3h9v10H3z", Window = "M3 5h18v14H3zM3 9h18", Apps = "M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM17 14v6M14 17h6", Duplicate = "M8 8h12v12H8zM4 16V4h12M14 11v6M11 14h6";
            public const string MoveTo = "M3 6h6l2 2h10v11H3zM10 13h7M14 10l3 3-3 3", Zip = "M6 3h9l4 4v14H6zM11 3v2M11 7v2M11 11v2M10 15h2v3h-2z", Unzip = "M3 6h6l2 2h10v11H3zM12 11v6M9 14l3 3 3-3", Pin = "M15 3l6 6-4 1-4 4 1 5-2 2-4-4-5 5M9 15l-4-4 2-2 5 1 4-4 1-4";
            public const string Paste = "M9 4h6v3H9zM7 5H5v16h14V5h-2", Undo = "M9 14L4 9l5-5M4 9h11a5 5 0 0 1 0 10h-3", Select = "M4 4h4M4 4v4M20 4h-4M20 4v4M4 20h4M4 20v-4M20 20h-4M20 20v-4M9 12l2 2 4-4", Terminal = "M4 5h16v14H4zM8 10l3 2-3 2M13 15h3";
            public const string Drive = "M3 13h18v6H3zM5 13l3-8h8l3 8M7 16h.01", Net = "M12 20a8 8 0 0 0 0-16M12 20a8 8 0 0 1 0-16M4 12h16M12 4c3 3 3 13 0 16", Bin = "M4 7h16M10 11v6M14 11v6M6 7l1 13h10l1-13M9 7V4h6v3";
        }
    }

    /// Sorts "file 2" before "file 10", like Explorer.
    internal class NaturalComparer : IComparer<string>
    {
        public static readonly NaturalComparer Instance = new NaturalComparer();
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
        public int Compare(string a, string b) => StrCmpLogicalW(a ?? "", b ?? "");
    }
}
