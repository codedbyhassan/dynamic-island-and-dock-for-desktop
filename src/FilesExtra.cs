using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Island
{
    /// Files window: the Recycle Bin page and the preview in the details pane.
    internal partial class FilesWindow
    {
        // =====================================================================================
        // Recycle Bin
        // =====================================================================================
        class BinEntry { public string Name, From, Path; public DateTime Deleted; public long Size; public bool Dir; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, int flags);

        static List<BinEntry> ReadBin()
        {
            var res = new List<BinEntry>();
            var t = Type.GetTypeFromProgID("Shell.Application"); dynamic sh = Activator.CreateInstance(t);
            dynamic bin = sh.NameSpace(10);
            foreach (dynamic it in bin.Items())
            {
                var e = new BinEntry();
                try { e.Name = (string)it.Name; } catch { }
                try { e.Path = (string)it.Path; } catch { }
                try { e.From = (string)it.ExtendedProperty("System.Recycle.DeletedFrom"); } catch { }
                try { object d = it.ExtendedProperty("System.Recycle.DateDeleted"); if (d is DateTime dt) e.Deleted = dt.ToLocalTime(); } catch { }
                try { e.Size = Convert.ToInt64(it.Size); } catch { }
                try { e.Dir = (bool)it.IsFolder; } catch { }
                if (e.Path != null) res.Add(e);
            }
            return res.OrderByDescending(x => x.Deleted).ToList();
        }

        static int RestoreBin(ICollection<string> paths)
        {
            int n = 0;
            var t = Type.GetTypeFromProgID("Shell.Application"); dynamic sh = Activator.CreateInstance(t);
            dynamic bin = sh.NameSpace(10);
            var hits = new List<dynamic>();
            foreach (dynamic it in bin.Items()) { try { if (paths.Contains((string)it.Path)) hits.Add(it); } catch { } }
            foreach (var it in hits) { try { it.InvokeVerb("undelete"); n++; } catch { } }
            return n;
        }

        /// Removes a recycled item for good: its data ($R…) and the record of where it came from ($I…).
        static void PurgeBin(string rPath)
        {
            try
            {
                if (Directory.Exists(rPath)) Directory.Delete(rPath, true); else File.Delete(rPath);
                var dir = System.IO.Path.GetDirectoryName(rPath); var leaf = System.IO.Path.GetFileName(rPath);
                if (dir != null && leaf.StartsWith("$R", StringComparison.OrdinalIgnoreCase)) File.Delete(System.IO.Path.Combine(dir, "$I" + leaf.Substring(2)));
            }
            catch { }
        }

        FrameworkElement BinPage()
        {
            var col = new StackPanel { Margin = new Thickness(4, 0, 4, 12), Tag = "bin" };
            var summary = Txt("Looking in the Recycle Bin…", 12.5, P.Sub);
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(actions, Dock.Right); head.Children.Add(actions); head.Children.Add(summary);
            var rows = new StackPanel();
            col.Children.Add(head); col.Children.Add(Card(rows));
            _ = FillBin(summary, actions, rows);
            return Scroll(col);
        }

        async Task FillBin(TextBlock summary, StackPanel actions, StackPanel rows)
        {
            List<BinEntry> all;
            try { all = await Sta(ReadBin); } catch { all = new List<BinEntry>(); }
            rows.Children.Clear(); actions.Children.Clear();
            async Task Reload() { if (tab.Loc == "bin") { content.Content = BinPage(); Status(); } await Task.CompletedTask; }
            if (all.Count == 0)
            {
                summary.Text = "";
                var empty = Col(new Image { Source = IconArt.Get("recycle-empty", 128), Width = 84, Height = 84 }, Txt("The Recycle Bin is empty", 15, P.Text, true), Txt("Things you delete wait here until you empty it.", 12, P.Sub));
                foreach (FrameworkElement c in empty.Children) { c.HorizontalAlignment = HorizontalAlignment.Center; c.Margin = new Thickness(0, 4, 0, 4); }
                empty.Margin = new Thickness(0, 30, 0, 30);
                rows.Children.Add(empty);
                return;
            }
            summary.Text = all.Count + (all.Count == 1 ? " item" : " items") + " · " + Downloads.Size(all.Sum(x => x.Size));
            var restoreAll = PillBtn("Restore all", async () =>
            {
                using (Busy("Restoring…")) await Sta(() => RestoreBin(all.Select(x => x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase)));
                Toast("Restored " + Count(all.Count), glyph: G.Undo); await Reload();
            });
            var emptyBtn = new Button { Style = (Style)Resources["DangerBtn"], Content = Txt("Empty Recycle Bin", 12.5, "#FFFFFF", true), Margin = new Thickness(8, 0, 0, 0) };
            emptyBtn.Click += async (s, e) =>
            {
                var ok = await Dialog("Empty the Recycle Bin?", Count(all.Count) + " will be deleted for good. This can't be undone.", null, G.Bin, Danger, ("cancel", "Cancel", "plain"), ("empty", "Empty", "danger"));
                if (ok != "empty") return;
                var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                using (Busy("Emptying…")) await Task.Run(() => SHEmptyRecycleBin(h, null, 7));   // no confirmation, no progress, no sound
                Toast("Recycle Bin emptied", glyph: G.Bin); await Reload();
            };
            actions.Children.Add(restoreAll); actions.Children.Add(emptyBtn);

            foreach (var e in all.Take(500))
            {
                var en = e;
                ImageSource ic = null; try { ic = Icons.Get(en.Path, 48); } catch { }
                var icon = new Image { Source = ic, Width = 30, Height = 30, Margin = new Thickness(0, 0, 12, 0) };
                var name = Txt(en.Name ?? "", 13, P.Text, true);
                var where = Txt((en.From ?? "") + (en.Deleted > DateTime.MinValue ? " · deleted " + en.Deleted.ToString("MMM d, h:mm tt", System.Globalization.CultureInfo.CurrentCulture) : ""), 11, P.Sub);
                var texts = Col(name, where); texts.VerticalAlignment = VerticalAlignment.Center;
                var size = Txt(en.Dir ? "" : Downloads.Size(en.Size), 11.5, P.Sub); size.Margin = new Thickness(12, 0, 12, 0);
                var btns = Row(2,
                    IconBtn(G.Undo, "Put back in " + (en.From ?? "its folder"), async () =>
                    {
                        await Sta(() => RestoreBin(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { en.Path }));
                        Toast("Put back " + en.Name, glyph: G.Undo); await Reload();
                    }),
                    IconBtn(G.Bin, "Delete for good", async () =>
                    {
                        var ok = await Dialog("Delete for good?", "“" + en.Name + "” will be gone. This can't be undone.", null, G.Bin, Danger, ("cancel", "Cancel", "plain"), ("delete", "Delete", "danger"));
                        if (ok != "delete") return;
                        await Task.Run(() => PurgeBin(en.Path));
                        await Reload();
                    }));
                var dp = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
                DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(btns, Dock.Right); DockPanel.SetDock(size, Dock.Right);
                dp.Children.Add(icon); dp.Children.Add(btns); dp.Children.Add(size); dp.Children.Add(texts);
                rows.Children.Add(dp);
            }
            if (all.Count > 500) rows.Children.Add(Txt("Showing the newest 500.", 11, P.Sub));
        }

        // =====================================================================================
        // Preview (details pane): text, PDF first page, audio and video; images already show as a large thumbnail
        // =====================================================================================
        static readonly HashSet<string> TextExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".txt", ".md", ".log", ".csv", ".json", ".xml", ".yml", ".yaml", ".ini", ".cfg", ".conf", ".cs", ".js", ".ts", ".tsx", ".jsx", ".py", ".java", ".c", ".cpp", ".h", ".css", ".html", ".htm", ".ps1", ".bat", ".cmd", ".sh", ".sql", ".go", ".rs", ".php", ".rb", ".kt", ".swift", ".toml", ".env", ".gitignore" };
        static readonly HashSet<string> MediaExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mp3", ".wav", ".wma", ".m4a", ".aac", ".mp4", ".m4v", ".wmv", ".mov", ".avi" };
        static readonly HashSet<string> VideoExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mp4", ".m4v", ".wmv", ".mov", ".avi" };

        /// Something better than the icon for this file, or null.
        FrameworkElement Preview(FileItem it)
        {
            if (it.IsDir) return null;
            string ext = it.Ext;
            if (TextExt.Contains(ext) && it.Size < 20_000_000)
            {
                string text = "";
                try
                {
                    using var r = new StreamReader(it.Path, detectEncodingFromByteOrderMarks: true);
                    var buf = new char[4000]; int n = r.Read(buf, 0, buf.Length); text = new string(buf, 0, n);
                    if (n == buf.Length) text += "\n…";
                }
                catch { return null; }
                var tb = new TextBox
                {
                    Text = text, IsReadOnly = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11,
                    Foreground = Br(P.Text), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(10),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
                };
                return new Border { Height = 230, CornerRadius = new CornerRadius(12), Background = Br(P.Line), Margin = new Thickness(0, 4, 0, 16), Child = tb, ClipToBounds = true };
            }
            if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                var img = new Image { Height = 230, Stretch = Stretch.Uniform, Margin = new Thickness(0, 4, 0, 16), Source = it.Icon };
                _ = PdfPage(it.Path, img);
                return img;
            }
            if (MediaExt.Contains(ext))
            {
                bool video = VideoExt.Contains(ext);
                var me = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, ScrubbingEnabled = true, Stretch = Stretch.Uniform, Volume = 0.8 };
                bool playing = false;
                var playIcon = new ContentControl { Content = Ico(Glyph.Play, "#FFFFFF", 16, 2) };
                var play = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = Br(P.Accent), Cursor = Cursors.Hand, Child = playIcon, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                play.MouseLeftButtonUp += (s, e) =>
                {
                    if (playing) me.Pause(); else me.Play();
                    playing = !playing;
                    playIcon.Content = Ico(playing ? "M6 5h4v14H6zM14 5h4v14h-4z" : Glyph.Play, "#FFFFFF", 16, 2);
                };
                me.MediaEnded += (s, e) => { playing = false; me.Position = TimeSpan.Zero; me.Pause(); playIcon.Content = Ico(Glyph.Play, "#FFFFFF", 16, 2); };
                me.MediaOpened += (s, e) => { if (!playing) { me.Position = TimeSpan.FromMilliseconds(500); me.Pause(); } };
                me.Source = new Uri(it.Path);
                me.Play(); me.Pause();   // load the first frame without playing
                var grid = new Grid { Height = video ? 170 : 90, Margin = new Thickness(0, 4, 0, 16) };
                var back = new Border { CornerRadius = new CornerRadius(12), Background = Br(video ? "#000000" : P.Line), ClipToBounds = true, Child = video ? me : (UIElement)new Image { Source = it.Icon, Width = 48, Height = 48, Opacity = 0.6 } };
                grid.Children.Add(back);
                if (!video) grid.Children.Add(me);   // audio: invisible player
                grid.Children.Add(play);
                return grid;
            }
            return null;
        }

        // =====================================================================================
        // Address bar: folder suggestions while typing a path (↑/↓ to pick, Tab to complete, Enter or click to go)
        // =====================================================================================
        void AttachSuggestions(TextBox box, Action go)
        {
            var list = new StackPanel();
            var pop = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = box, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 6, AllowsTransparency = true, StaysOpen = true,
                Child = new Border { Background = Br(P.Menu), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(6), Effect = Shadow(P.Dark ? 0.5 : 0.15, 18), Child = list, Margin = new Thickness(0, 0, 14, 14) }
            };
            var shown = new List<string>(); int sel = -1;
            void Paint() { for (int i = 0; i < list.Children.Count; i++) ((Border)list.Children[i]).Background = Br(i == sel ? P.Sel : "#00000000"); }
            void Pick(string path) { box.Text = path; box.CaretIndex = box.Text.Length; }
            void Update()
            {
                shown.Clear(); list.Children.Clear(); sel = -1;
                string t = Environment.ExpandEnvironmentVariables(box.Text.Trim().Trim('"'));
                try
                {
                    if (t.Length == 0 || t.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) { pop.IsOpen = false; return; }
                    if (!t.Contains('\\') && !t.Contains(':'))
                    {
                        // a bare word: the usual places and drives whose name starts with it
                        foreach (var p in Places().Concat(Drives()).Where(p => p.Loc.Length > 3 || p.Loc.EndsWith("\\")))
                            if (p.Label.StartsWith(t, StringComparison.OrdinalIgnoreCase) && Directory.Exists(p.Loc)) shown.Add(p.Loc);
                    }
                    else
                    {
                        string dir = t.EndsWith("\\") ? t : System.IO.Path.GetDirectoryName(t), part = t.EndsWith("\\") ? "" : System.IO.Path.GetFileName(t);
                        if (dir == null && t.Length == 2 && t[1] == ':') { dir = t + "\\"; part = ""; }
                        if (dir != null && Directory.Exists(dir))
                            foreach (var d in Directory.EnumerateDirectories(dir, part + "*", new EnumerationOptions { IgnoreInaccessible = true }).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                            {
                                if (!Settings.FilesHidden) { try { if ((File.GetAttributes(d) & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue; } catch { continue; } }
                                shown.Add(d); if (shown.Count >= 8) break;
                            }
                    }
                }
                catch { }
                shown = shown.Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
                if (shown.Count == 0 || (shown.Count == 1 && string.Equals(shown[0].TrimEnd('\\'), t.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) { pop.IsOpen = false; return; }
                foreach (var pth in shown)
                {
                    var path = pth;
                    var icon = new Image { Source = IconArt.Get(ArtFor(path), 32), Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 0) };
                    var name = Txt(NameOf(path), 13, P.Text);
                    var where = Txt("  " + (System.IO.Path.GetDirectoryName(path.TrimEnd('\\')) ?? ""), 11, P.Sub);
                    var row = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 12, 6), Cursor = Cursors.Hand, Child = Row(0, icon, name, where), MinWidth = Math.Max(260, box.ActualWidth - 20), MaxWidth = 640 };
                    row.MouseEnter += (s, e) => { sel = shown.IndexOf(path); Paint(); };
                    row.PreviewMouseLeftButtonDown += (s, e) => { e.Handled = true; Pick(path); pop.IsOpen = false; go(); };
                    list.Children.Add(row);
                }
                pop.IsOpen = true;
            }
            box.TextChanged += (s, e) => { if (box.IsKeyboardFocused) Update(); };
            box.PreviewKeyDown += (s, e) =>
            {
                if (!pop.IsOpen) return;
                if (e.Key == Key.Down) { sel = Math.Min(shown.Count - 1, sel + 1); Paint(); e.Handled = true; }
                else if (e.Key == Key.Up) { sel = Math.Max(0, sel - 1); Paint(); e.Handled = true; }
                else if (e.Key == Key.Tab && shown.Count > 0) { Pick(shown[Math.Max(0, sel)].TrimEnd('\\') + "\\"); e.Handled = true; }
                else if (e.Key == Key.Enter && sel >= 0) { Pick(shown[sel]); pop.IsOpen = false; }
                else if (e.Key == Key.Escape) { pop.IsOpen = false; e.Handled = true; }
            };
            box.Unloaded += (s, e) => pop.IsOpen = false;
            box.LostKeyboardFocus += (s, e) => pop.IsOpen = false;
            Deactivated += (s, e) => pop.IsOpen = false;
        }

        // =====================================================================================
        // Tabs: drag to reorder, drag out of the window to open the tab in a window of its own
        // =====================================================================================
        [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
        const string TabFormat = "IslandFilesTab";

        void TabDrag(Button b, FilesTab t)
        {
            Point start = default; bool down = false;
            b.AllowDrop = true;
            b.PreviewMouseLeftButtonDown += (s, e) => { start = e.GetPosition(this); down = true; };
            b.PreviewMouseLeftButtonUp += (s, e) => down = false;
            b.PreviewMouseMove += (s, e) =>
            {
                if (!down || e.LeftButton != MouseButtonState.Pressed) return;
                var p = e.GetPosition(this);
                if (Math.Abs(p.X - start.X) < 8 && Math.Abs(p.Y - start.Y) < 8) return;
                down = false;
                var result = DragDrop.DoDragDrop(b, new DataObject(TabFormat, t), DragDropEffects.Move);
                if (result != DragDropEffects.None || !tabs.Contains(t)) return;
                // dropped outside this window: tear the tab off into its own window
                GetCursorPos(out var c);
                var src = PresentationSource.FromVisual(this);
                var m = src?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
                var at = m.Transform(new Point(c.X, c.Y));
                if (at.X >= Left && at.X <= Left + ActualWidth && at.Y >= Top && at.Y <= Top + ActualHeight) return;
                if (tabs.Count < 2) return;
                var w = new FilesWindow(t.Loc) { Left = at.X - 120, Top = at.Y - 20, WindowStartupLocation = WindowStartupLocation.Manual };
                w.Show();
                tabs.Remove(t); if (tab == t) tab = tabs[0];
                Build(); Load(true);
            };
            b.DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(TabFormat) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
            b.Drop += (s, e) =>
            {
                if (!(e.Data.GetData(TabFormat) is FilesTab moving) || moving == t || !tabs.Contains(moving)) return;
                e.Handled = true;
                int to = tabs.IndexOf(t);
                tabs.Remove(moving); tabs.Insert(Math.Min(to, tabs.Count), moving);
                tab = moving; Build(); Load(true);
            };
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(int action, int param, string value, int flags);
        static readonly HashSet<string> ImageExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };

        /// Turns a picture a quarter turn clockwise, in place (JPEG/PNG/BMP/TIFF; keeps a copy until it's written).
        async void Rotate(FileItem it)
        {
            string path = it.Path, ext = it.Ext.ToLowerInvariant();
            if (ext == ".gif") { _ = Info("Can't rotate this picture", "Animated GIFs would lose their frames.", G.Info, Danger); return; }
            bool ok = await Task.Run(() =>
            {
                try
                {
                    BitmapSource src;
                    using (var fs = File.OpenRead(path)) { var d = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad); src = d.Frames[0]; }
                    var rot = new TransformedBitmap(src, new RotateTransform(90));
                    BitmapEncoder enc = ext switch { ".png" => new PngBitmapEncoder(), ".bmp" => new BmpBitmapEncoder(), ".tif" or ".tiff" => new TiffBitmapEncoder(), _ => new JpegBitmapEncoder { QualityLevel = 95 } };
                    enc.Frames.Add(BitmapFrame.Create(rot));
                    var tmp = path + ".rotating";
                    using (var o = File.Create(tmp)) enc.Save(o);
                    File.Copy(tmp, path, true); File.Delete(tmp);
                    return true;
                }
                catch { return false; }
            });
            if (!ok) { _ = Info("Couldn't rotate the picture", "It may be open in another app or read-only.", G.Info, Danger); return; }
            FileIcons.Thumb(path, 256, t => it.Icon = t);
            Load(true);
        }

        static async Task PdfPage(string path, Image target)
        {
            try
            {
                var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
                var doc = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
                if (doc.PageCount == 0) return;
                using var page = doc.GetPage(0);
                using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = 520 });
                var bmp = new BitmapImage();
                using (var s = stream.AsStreamForRead())
                {
                    var ms = new MemoryStream(); await s.CopyToAsync(ms); ms.Position = 0;
                    bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = ms; bmp.EndInit(); bmp.Freeze();
                }
                target.Source = bmp;
            }
            catch { }
        }
    }
}
