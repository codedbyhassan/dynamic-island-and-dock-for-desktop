using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Island
{
    /// Our own "Save as" for downloads, in the island's style. It works like Windows' box: rename the file,
    /// go to any folder (places, drives, folders you used before, a typed path, breadcrumbs, Up and Back),
    /// make a new folder, and choose Replace or Keep both if the name is taken.
    /// The file is already downloaded, so Save moves and renames it; Cancel leaves it in Downloads.
    internal sealed class SaveDialog : Window
    {
        public static void Open(string path, Action<string> saved = null)
        {
            if (!File.Exists(path)) return;
            var w = new SaveDialog(path, saved); w.Show(); w.Activate();
        }

        const string Bg = "#F21C1C1E", Side = "#141416", Line = "#2C2C2E", Hover = "#262628", Sel = "#0E3A4A", Accent = UI.Cyan;
        readonly string source;
        readonly Action<string> saved;
        readonly Settings settings = Settings.Current;
        string dir;
        readonly Stack<string> backStack = new Stack<string>();
        readonly TextBox nameBox;
        readonly StackPanel crumbs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly Grid crumbHost = new Grid();
        readonly StackPanel listPanel = new StackPanel();
        readonly StackPanel sidePanel = new StackPanel();
        readonly Border notice;
        readonly TextBlock nameHint;
        readonly Border saveBtn;
        bool busy;

        SaveDialog(string path, Action<string> saved)
        {
            source = path; this.saved = saved;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            Topmost = true; ShowInTaskbar = true; Width = 820; Height = 560; Title = "Save " + System.IO.Path.GetFileName(path); FontFamily = UI.Font;
            Icon = IconArt.Get("downloads", 64);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            // ---- header: title, file being saved, close ----
            var title = UI.Text("Save download", 17, UI.White, true);
            var sub = UI.Text(System.IO.Path.GetFileName(path) + " · " + Downloads.Size(new FileInfo(path).Length), 12, UI.Grey);
            var close = UI.RoundButton(Glyph.Close, "#2C2C2E", UI.Grey, 30, Close, "Cancel (Esc)", false, 12);
            var head = new DockPanel { Margin = new Thickness(20, 16, 16, 12), Background = Brushes.Transparent };
            DockPanel.SetDock(close, Dock.Right); head.Children.Add(close); head.Children.Add(UI.Col(1, title, sub));
            head.MouseLeftButtonDown += (s, e) => { if (e.OriginalSource == head || e.OriginalSource is TextBlock) try { DragMove(); } catch { } };

            // ---- toolbar: back, up, breadcrumbs (click the empty part to type a path), new folder ----
            var back = Tool("M15 6l-6 6 6 6", "Back", () => { if (backStack.Count > 0) { dir = backStack.Pop(); Fill(); } });
            var up = Tool("M6 15l6-6 6 6", "Up a folder", () => { var p = Parent(dir); if (p != null) Go(p); });
            var newFolder = Pill("New folder", false, NewFolder); newFolder.Margin = new Thickness(8, 0, 0, 0);
            crumbHost.Children.Add(crumbs);
            var crumbBox = new Border { CornerRadius = new CornerRadius(12), Background = UI.Br("#121214"), BorderBrush = UI.Br(Line), BorderThickness = new Thickness(1), Height = 34, Padding = new Thickness(10, 0, 10, 0), Child = crumbHost, Cursor = Cursors.IBeam, Margin = new Thickness(8, 0, 0, 0), ClipToBounds = true };
            crumbBox.MouseLeftButtonUp += (s, e) => { if (e.OriginalSource == crumbBox || e.OriginalSource == crumbHost || e.OriginalSource == crumbs) EditPath(); };
            var tools = new DockPanel { Margin = new Thickness(16, 0, 16, 10) };
            DockPanel.SetDock(back, Dock.Left); DockPanel.SetDock(up, Dock.Left); DockPanel.SetDock(newFolder, Dock.Right);
            up.Margin = new Thickness(6, 0, 0, 0);
            tools.Children.Add(back); tools.Children.Add(up); tools.Children.Add(newFolder); tools.Children.Add(crumbBox);

            // ---- sidebar and folder list ----
            var side = new ScrollViewer { Content = sidePanel, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Width = 200, Padding = new Thickness(8, 4, 8, 8) };
            var sideBorder = new Border { Background = UI.Br(Side), Child = side, BorderBrush = UI.Br(Line), BorderThickness = new Thickness(0, 1, 1, 1) };
            var listScroll = new ScrollViewer { Content = listPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8, 6, 8, 6) };
            var listBorder = new Border { BorderBrush = UI.Br(Line), BorderThickness = new Thickness(0, 1, 0, 1), Child = listScroll };
            var middle = new DockPanel();
            DockPanel.SetDock(sideBorder, Dock.Left); middle.Children.Add(sideBorder); middle.Children.Add(listBorder);

            // ---- bottom: file name, Replace / Keep both notice, Cancel / Save ----
            nameBox = new TextBox
            {
                Text = System.IO.Path.GetFileName(path), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = UI.Br(UI.White),
                CaretBrush = UI.Br(Accent), SelectionBrush = UI.Br(Accent), FontSize = 14, FontFamily = UI.Font, VerticalContentAlignment = VerticalAlignment.Center
            };
            var nameField = new Border { CornerRadius = new CornerRadius(12), Background = UI.Br("#121214"), BorderBrush = UI.Br(Accent), BorderThickness = new Thickness(1.5), Height = 38, Padding = new Thickness(12, 0, 12, 0), Child = nameBox };
            nameHint = UI.Text("", 11.5, UI.Red); nameHint.Margin = new Thickness(4, 5, 0, 0); nameHint.Visibility = Visibility.Collapsed;
            nameBox.TextChanged += (s, e) =>
            {
                var p = Problem(nameBox.Text.Trim());
                nameField.BorderBrush = UI.Br(p == null ? Accent : UI.Red);
                nameHint.Text = p ?? ""; nameHint.Visibility = p == null ? Visibility.Collapsed : Visibility.Visible;
                notice.Visibility = Visibility.Collapsed;
            };
            var nameLabel = UI.Text("File name", 12, UI.Grey); nameLabel.Margin = new Thickness(2, 0, 0, 6);
            saveBtn = Pill("Save", true, () => Save(false));
            var cancel = Pill("Cancel", false, Close); cancel.Margin = new Thickness(0, 0, 8, 0);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 0, 0) };
            btns.Children.Add(cancel); btns.Children.Add(saveBtn);
            var bottomRow = new DockPanel();
            DockPanel.SetDock(btns, Dock.Right); bottomRow.Children.Add(btns);
            bottomRow.Children.Add(UI.Col(0, nameLabel, nameField, nameHint));
            notice = new Border { CornerRadius = new CornerRadius(12), Background = UI.Br("#2A1E0A"), Padding = new Thickness(14, 9, 10, 9), Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
            var bottom = new StackPanel { Margin = new Thickness(20, 12, 20, 16) };
            bottom.Children.Add(notice); bottom.Children.Add(bottomRow);

            var root = new DockPanel();
            DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(tools, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(head); root.Children.Add(tools); root.Children.Add(bottom); root.Children.Add(middle);
            var card = new Border
            {
                Background = UI.Br(Bg), BorderBrush = UI.Br("#3A3A3C"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(22), Child = root, Margin = new Thickness(24), ClipToBounds = true,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 34, ShadowDepth = 8, Opacity = 0.55, Color = Colors.Black }
            };
            Content = card;

            // start where you saved last time, like Windows does
            dir = settings.DownloadMoveTargets.FirstOrDefault(Directory.Exists) ?? System.IO.Path.GetDirectoryName(path);
            FillSide(); Fill();

            PreviewKeyDown += (s, e) =>
            {
                if (busy) { e.Handled = true; return; }
                if (e.Key == Key.Escape) { if (notice.Visibility == Visibility.Visible) notice.Visibility = Visibility.Collapsed; else Close(); e.Handled = true; }
                else if (e.Key == Key.Enter && Keyboard.FocusedElement == nameBox) { Save(false); e.Handled = true; }
                else if (e.Key == Key.Back && Keyboard.FocusedElement is not TextBox) { var p = Parent(dir); if (p != null) Go(p); e.Handled = true; }
            };
            Loaded += (s, e) =>
            {
                nameBox.Focus(); Keyboard.Focus(nameBox);
                var n = nameBox.Text; int dot = n.LastIndexOf('.'); nameBox.Select(0, dot > 0 ? dot : n.Length);
                card.Opacity = 0; card.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
            };
        }

        // ---------- pieces ----------
        static Border Tool(string glyph, string tip, Action click) => UI.RoundButton(glyph, "#2C2C2E", UI.White, 34, click, tip, false, 14);

        static Border Pill(string text, bool accent, Action click)
        {
            var b = new Border { CornerRadius = new CornerRadius(12), Background = UI.Br(accent ? Accent : "#2C2C2E"), Padding = new Thickness(18, 0, 18, 0), Height = 38, Cursor = Cursors.Hand, Child = UI.Text(text, 13, accent ? "#000000" : UI.White, true) };
            ((TextBlock)b.Child).VerticalAlignment = VerticalAlignment.Center;
            b.MouseEnter += (s, e) => b.Opacity = 0.85; b.MouseLeave += (s, e) => b.Opacity = 1;
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            return b;
        }

        static string Parent(string d) { try { return Directory.GetParent(d.TrimEnd('\\') + (d.TrimEnd('\\').Length == 2 ? "\\" : ""))?.FullName; } catch { return null; } }
        static string Leaf(string d) { var t = d.TrimEnd('\\'); var n = System.IO.Path.GetFileName(t); return string.IsNullOrEmpty(n) ? t : n; }

        void Go(string d)
        {
            if (!Directory.Exists(d)) return;
            if (!string.Equals(d, dir, StringComparison.OrdinalIgnoreCase)) backStack.Push(dir);
            dir = d; Fill();
        }

        Border SideRow(string d, string label, string sub = null)
        {
            var icon = new Image { Width = 20, Height = 20, Source = IconArt.Get(FilesWindow.ArtFor(d), 64), Margin = new Thickness(0, 0, 10, 0) };
            var t = UI.Text(label, 13, UI.White); t.TextTrimming = TextTrimming.CharacterEllipsis;
            var row = new DockPanel(); DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon);
            if (sub != null) { var st = UI.Text(sub, 10.5, UI.Grey); st.TextTrimming = TextTrimming.CharacterEllipsis; row.Children.Add(UI.Col(0, t, st)); } else row.Children.Add(t);
            bool on = string.Equals(d.TrimEnd('\\'), dir?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 1, 0, 1), Cursor = Cursors.Hand, Child = row, Background = on ? UI.Br(Sel) : Brushes.Transparent, ToolTip = UI.Tip(d) };
            b.MouseEnter += (s, e) => { if (!on) b.Background = UI.Br(Hover); };
            b.MouseLeave += (s, e) => { if (!on) b.Background = Brushes.Transparent; };
            b.MouseLeftButtonUp += (s, e) => Go(d);
            return b;
        }

        static TextBlock Label(string t) { var l = UI.Text(t, 11.5, UI.Grey); l.Margin = new Thickness(10, 12, 0, 4); return l; }

        void FillSide()
        {
            sidePanel.Children.Clear();
            var recent = settings.DownloadMoveTargets.Where(Directory.Exists).Take(4).ToList();
            if (recent.Count > 0)
            {
                sidePanel.Children.Add(Label("Recent"));
                foreach (var d in recent) sidePanel.Children.Add(SideRow(d, Leaf(d), Parent(d)));
            }
            sidePanel.Children.Add(Label("Places"));
            foreach (var (d, n) in new[] { (KnownFolders.Desktop, "Desktop"), (KnownFolders.Downloads, "Downloads"), (KnownFolders.Documents, "Documents"), (KnownFolders.Pictures, "Pictures"), (KnownFolders.Videos, "Videos"), (KnownFolders.Music, "Music") })
                if (Directory.Exists(d)) sidePanel.Children.Add(SideRow(d, n));
            sidePanel.Children.Add(Label("This PC"));
            foreach (var dr in DriveInfo.GetDrives().Where(x => x.IsReady && x.DriveType != DriveType.CDRom))
                sidePanel.Children.Add(SideRow(dr.RootDirectory.FullName, (string.IsNullOrEmpty(dr.VolumeLabel) ? "Local Disk" : dr.VolumeLabel) + $" ({dr.Name.TrimEnd('\\')})", Downloads.Size(dr.AvailableFreeSpace) + " free"));
        }

        void Fill()
        {
            FillSide();
            // breadcrumbs
            crumbs.Children.Clear();
            crumbHost.Children.Clear(); crumbHost.Children.Add(crumbs);
            var parts = new List<string>();
            for (var d = dir; d != null; d = Parent(d)) parts.Insert(0, d);
            if (parts.Count > 4) parts = parts.Skip(parts.Count - 4).ToList();
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                var t = UI.Text(Leaf(p), 13, i == parts.Count - 1 ? UI.White : UI.Grey, i == parts.Count - 1);
                var b = new Border { Padding = new Thickness(4, 2, 4, 2), CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand, Child = t, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
                b.MouseEnter += (s, e) => b.Background = UI.Br(Hover); b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
                b.MouseLeftButtonUp += (s, e) => { e.Handled = true; Go(p); };
                crumbs.Children.Add(b);
                if (i < parts.Count - 1) { var chev = UI.Icon("M9 6l6 6-6 6", "#6E6E73", 10, 2.2); chev.Margin = new Thickness(2, 0, 2, 0); crumbs.Children.Add(chev); }
            }
            // folders first, then files (dimmed: clicking one copies its name, like Windows)
            listPanel.Children.Clear();
            List<DirectoryInfo> dirs = new List<DirectoryInfo>(); List<FileInfo> files = new List<FileInfo>();
            try
            {
                var di = new DirectoryInfo(dir);
                var opt = new EnumerationOptions { IgnoreInaccessible = true };
                bool Visible(FileSystemInfo f) => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 || (Settings.Current?.FilesHidden ?? false);
                dirs = di.EnumerateDirectories("*", opt).Where(Visible).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
                files = di.EnumerateFiles("*", opt).Where(Visible).OrderByDescending(f => f.LastWriteTime).Take(200).ToList();
            }
            catch { }
            foreach (var d in dirs) listPanel.Children.Add(ListRow(d.FullName, d.Name, d.LastWriteTime, null, true));
            foreach (var f in files) listPanel.Children.Add(ListRow(f.FullName, f.Name, f.LastWriteTime, Downloads.Size(f.Length), false));
            if (dirs.Count == 0 && files.Count == 0)
            {
                var empty = UI.Text("This folder is empty", 13, UI.Grey); empty.HorizontalAlignment = HorizontalAlignment.Center; empty.Margin = new Thickness(0, 40, 0, 0);
                listPanel.Children.Add(empty);
            }
            notice.Visibility = Visibility.Collapsed;
        }

        Border ListRow(string full, string name, DateTime when, string size, bool isDir)
        {
            var icon = new Image { Width = 22, Height = 22, Source = isDir ? IconArt.Get(FilesWindow.ArtFor(full), 64) : FileIcons.Get(full, 32), Margin = new Thickness(0, 0, 12, 0), Opacity = isDir ? 1 : 0.55 };
            var t = UI.Text(name, 13, isDir ? UI.White : UI.Grey); t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center;
            var date = UI.Text(when.ToString("MMM d, yyyy h:mm tt"), 12, UI.Grey); date.Width = 150; date.VerticalAlignment = VerticalAlignment.Center;
            var sz = UI.Text(size ?? "", 12, UI.Grey); sz.Width = 70; sz.TextAlignment = TextAlignment.Right; sz.VerticalAlignment = VerticalAlignment.Center; sz.Margin = new Thickness(0, 0, 6, 0);
            var row = new DockPanel { Height = 26 };
            DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(sz, Dock.Right); DockPanel.SetDock(date, Dock.Right);
            row.Children.Add(icon); row.Children.Add(sz); row.Children.Add(date); row.Children.Add(t);
            var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 4, 10, 4), Cursor = Cursors.Hand, Child = row, Background = Brushes.Transparent, ToolTip = isDir ? UI.Tip("Double-click to open") : null };
            b.MouseEnter += (s, e) => b.Background = UI.Br(Hover); b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonDown += (s, e) =>
            {
                if (isDir && e.ClickCount == 2) { e.Handled = true; Go(full); }
                else if (!isDir) { nameBox.Text = name; nameBox.Focus(); var dot = name.LastIndexOf('.'); nameBox.Select(0, dot > 0 ? dot : name.Length); }
            };
            return b;
        }

        // ---------- typing a path ----------
        void EditPath()
        {
            var box = new TextBox { Text = dir, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = UI.Br(UI.White), CaretBrush = UI.Br(Accent), SelectionBrush = UI.Br(Accent), FontSize = 13, FontFamily = UI.Font, VerticalContentAlignment = VerticalAlignment.Center };
            crumbHost.Children.Clear(); crumbHost.Children.Add(box);
            box.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            bool done = false;
            void Finish(bool go)
            {
                if (done) return; done = true;
                var t = Environment.ExpandEnvironmentVariables(box.Text.Trim().Trim('"'));
                if (go && Directory.Exists(t)) Go(t); else Fill();
            }
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Finish(true); e.Handled = true; } else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; } };
            box.LostKeyboardFocus += (s, e) => Finish(false);
        }

        // ---------- new folder: a name field right at the top of the list ----------
        void NewFolder()
        {
            string n = "New folder"; for (int i = 2; Directory.Exists(System.IO.Path.Combine(dir, n)) || File.Exists(System.IO.Path.Combine(dir, n)); i++) n = $"New folder ({i})";
            var icon = new Image { Width = 22, Height = 22, Source = IconArt.Get("folder", 64), Margin = new Thickness(0, 0, 12, 0) };
            var box = new TextBox { Text = n, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = UI.Br(UI.White), CaretBrush = UI.Br(Accent), SelectionBrush = UI.Br(Accent), FontSize = 13, FontFamily = UI.Font, VerticalContentAlignment = VerticalAlignment.Center };
            var row = new DockPanel { Height = 26 }; DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon); row.Children.Add(box);
            var ring = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 4, 10, 4), BorderBrush = UI.Br(Accent), BorderThickness = new Thickness(1.5), Background = UI.Br("#121214"), Child = row };
            listPanel.Children.Insert(0, ring);
            box.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            bool done = false;
            void Finish(bool make)
            {
                if (done) return; done = true;
                var name = box.Text.Trim();
                if (make && Problem(name) == null)
                {
                    var p = System.IO.Path.Combine(dir, name);
                    try { if (!Directory.Exists(p)) Directory.CreateDirectory(p); Go(p); return; }
                    catch { ShowNotice("Couldn't make that folder here.", null); }
                }
                Fill();
            }
            box.TextChanged += (s, e) => ring.BorderBrush = UI.Br(Problem(box.Text.Trim()) == null ? Accent : UI.Red);
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Finish(true); e.Handled = true; } else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; } };
            box.LostKeyboardFocus += (s, e) => Finish(true);
        }

        // ---------- saving ----------
        static string Problem(string n)
        {
            if (n.Length == 0) return "Type a name";
            if (n.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) return "A name can't contain \\ / : * ? \" < > |";
            if (n.EndsWith(".") || n.EndsWith(" ")) return "A name can't end with a dot or a space";
            var stem = System.IO.Path.GetFileNameWithoutExtension(n).ToUpperInvariant();
            if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "LPT1", "LPT2", "LPT3" }.Contains(stem)) return "Windows keeps that name for itself";
            return null;
        }

        void ShowNotice(string text, (string label, bool accent, Action act)[] actions)
        {
            var t = UI.Text(text, 13, UI.Orange, true); t.TextWrapping = TextWrapping.Wrap; t.VerticalAlignment = VerticalAlignment.Center;
            var row = new DockPanel();
            if (actions != null)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var (label, accent, act) in actions) { var b = Pill(label, accent, act); b.Height = 32; b.Margin = new Thickness(8, 0, 0, 0); sp.Children.Add(b); }
                DockPanel.SetDock(sp, Dock.Right); row.Children.Add(sp);
            }
            row.Children.Add(t);
            notice.Child = row; notice.Visibility = Visibility.Visible;
        }

        async void Save(bool replace, string forcedName = null)
        {
            if (busy) return;
            var name = forcedName ?? nameBox.Text.Trim();
            var problem = Problem(name);
            if (problem != null) { nameBox.Focus(); return; }
            // a changed extension may stop the file opening: ask, like Files' rename does
            var oldExt = System.IO.Path.GetExtension(source);
            if (forcedName == null && !replace && !string.Equals(System.IO.Path.GetExtension(name), oldExt, StringComparison.OrdinalIgnoreCase) && oldExt.Length > 0)
            {
                ShowNotice($"Change the file type from {oldExt} to {(System.IO.Path.GetExtension(name) is var ne && ne.Length > 0 ? ne : "none")}? It might not open afterwards.",
                    new[] { ("Keep " + oldExt, false, (Action)(() => Save(false, System.IO.Path.GetFileNameWithoutExtension(name) + oldExt))), ("Change it", true, (Action)(() => Save(false, name))) });
                return;
            }
            var to = System.IO.Path.Combine(dir, name);
            if (string.Equals(to, source, StringComparison.OrdinalIgnoreCase)) { Remember(); Close(); saved?.Invoke(to); return; }
            if (!replace && (File.Exists(to) || Directory.Exists(to)))
            {
                if (Directory.Exists(to)) { ShowNotice($"There's a folder called {name} here. Choose another name.", null); return; }
                string stem = System.IO.Path.GetFileNameWithoutExtension(name), ext = System.IO.Path.GetExtension(name), alt = name;
                for (int i = 2; File.Exists(System.IO.Path.Combine(dir, alt)); i++) alt = $"{stem} ({i}){ext}";
                var altName = alt;
                ShowNotice($"{name} already exists here.",
                    new[] { ("Keep both", false, (Action)(() => Save(false, altName))), ("Replace", true, (Action)(() => Save(true, name))) });
                return;
            }
            busy = true; ((TextBlock)saveBtn.Child).Text = "Saving…"; saveBtn.Opacity = 0.6;
            string error = null;
            await Task.Run(() =>
            {
                try { Downloads.Ignore(to); File.Move(source, to, replace); }
                catch (IOException) { error = "The file is in use or there isn't enough space. Close the app using it and try again."; }
                catch (UnauthorizedAccessException) { error = "Windows won't let us save here. Pick another folder."; }
                catch (Exception ex) { error = ex.Message; }
            });
            busy = false; ((TextBlock)saveBtn.Child).Text = "Save"; saveBtn.Opacity = 1;
            if (error != null) { ShowNotice(error, null); return; }
            Remember(); Close(); saved?.Invoke(to);
        }

        void Remember()
        {
            settings.DownloadMoveTargets.RemoveAll(t => string.Equals(t, dir, StringComparison.OrdinalIgnoreCase));
            if (!string.Equals(dir?.TrimEnd('\\'), KnownFolders.Downloads.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) settings.DownloadMoveTargets.Insert(0, dir);
            if (settings.DownloadMoveTargets.Count > 6) settings.DownloadMoveTargets.RemoveRange(6, settings.DownloadMoveTargets.Count - 6);
            settings.Save();
        }
    }
}
