using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Island
{
    /// The Files window's own primitives, drawn in its style instead of Windows' stock ones: dialogs, toasts,
    /// a progress card, the right-click menu, the rename card, box selection, the drag preview, properties,
    /// batch rename, and file operations that ask in our own dialogs (conflicts, delete) with an Undo list.
    internal partial class FilesWindow
    {
        Grid overlay, toastLayer;

        /// Puts the dialog and toast layers over the layout (kept across rebuilds).
        FrameworkElement WithLayers(FrameworkElement root)
        {
            var g = new Grid();
            g.Children.Add(root);
            if (toastLayer == null) toastLayer = new Grid();
            if (overlay == null) overlay = new Grid { Visibility = Visibility.Collapsed };
            (toastLayer.Parent as Panel)?.Children.Remove(toastLayer);
            (overlay.Parent as Panel)?.Children.Remove(overlay);
            g.Children.Add(toastLayer); g.Children.Add(overlay);
            return g;
        }

        bool DialogOpen => overlay != null && overlay.Visibility == Visibility.Visible;

        static DropShadowEffect Shadow(double opacity, double blur = 28, Color? c = null) => new DropShadowEffect { BlurRadius = blur, ShadowDepth = 6, Direction = 270, Opacity = opacity, Color = c ?? Colors.Black };
        static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        static SolidColorBrush Tint(string hex, byte alpha) { var c = ColorOf(hex); c.A = alpha; return new SolidColorBrush(c); }
        const string Danger = "#E5484D";

        /// ISLAND_FILES_TEST=menu|rename|delete|props|batch|ghost|toast|conflict: opens that piece of UI once the
        /// folder has loaded, so it can be checked on screen without clicking. Off unless the variable is set.
        void RunTest()
        {
            var what = Environment.GetEnvironmentVariable("ISLAND_FILES_TEST");
            if (string.IsNullOrEmpty(what)) return;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                if (list == null || items.Count == 0) return;
                var files = items.Where(i => !i.IsDir).ToList();
                void Pick(int n) { list.SelectedItems.Clear(); foreach (var i in files.Take(n)) list.SelectedItems.Add(i); }
                switch (what)
                {
                    case "menu": Pick(2); ShowMenu(default, list.ItemContainerGenerator.ContainerFromItem(files[1]) as UIElement ?? list); break;
                    case "bgmenu": list.SelectedItems.Clear(); ShowMenu(default, list); break;
                    case "rename": Pick(1); StartRename(files[0]); break;
                    case "badname": Pick(1); StartRename(files[0]); Dispatcher.BeginInvoke(new Action(() => { if (Keyboard.FocusedElement is TextBox b) b.Text = "report?.pdf"; }), DispatcherPriority.Input); break;
                    case "delete": Pick(3); DeleteSel(true); break;
                    case "props": Pick(1); ShowProperties(new List<string> { files[0].Path }); break;
                    case "batch": Pick(4); BatchRename(Selected); break;
                    case "ghost": Pick(3); ShowGhost(Selected); break;
                    case "toast": Pick(2); CopySel(true); break;
                    case "newfolder": Settings.FilesView = "list"; Build(); Load(true); Dispatcher.BeginInvoke(new Action(NewFolder), DispatcherPriority.ApplicationIdle); break;
                    case "address": if (crumbs is DockPanel adp) { EditAddress(adp); if (adp.Children.Count > 0 && adp.Children[0] is TextBox tb) Dispatcher.BeginInvoke(new Action(() => { tb.Focus(); tb.Text = Here.TrimEnd('\\') + "\\"; tb.CaretIndex = tb.Text.Length; }), DispatcherPriority.Input); } break;
                    case "bigcopy": var big = items.FirstOrDefault(i => i.Name == "Holiday video.mp4"); var inv = items.FirstOrDefault(i => i.IsDir && i.Name == "Invoices"); if (big != null && inv != null) _ = Transfer(new[] { big.Path }, inv.Path, false); break;
                    case "conflict": var sub = items.FirstOrDefault(i => i.IsDir && i.Name == "Projects") ?? items.FirstOrDefault(i => i.IsDir); if (sub != null) _ = Transfer(files.Take(2).Select(i => i.Path), sub.Path, false); break;
                }
            };
            t.Start();
        }

        // =====================================================================================
        // Dialog
        // =====================================================================================
        /// A dialog drawn inside the window. Returns the id of the button pressed, or null for Esc / clicking outside.
        /// Button kinds: "accent", "danger", "plain".
        Task<string> Dialog(string title, string message, UIElement body, string glyph, string tone, params (string id, string label, string kind)[] buttons)
        {
            var tcs = new TaskCompletionSource<string>();
            bool done = false;
            var col = new StackPanel();
            var badge = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(12), Background = Tint(tone ?? P.Accent, 0x26), Child = Ico(glyph ?? G.Info, tone ?? P.Accent, 18, 2), VerticalAlignment = VerticalAlignment.Top };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            DockPanel.SetDock(badge, Dock.Left); head.Children.Add(badge);
            var tcol = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var tt = Txt(title, 15, P.Text, true); tt.TextWrapping = TextWrapping.Wrap; tt.TextTrimming = TextTrimming.None; tcol.Children.Add(tt);
            if (!string.IsNullOrEmpty(message)) { var mt = Txt(message, 12.5, P.Sub); mt.TextWrapping = TextWrapping.Wrap; mt.TextTrimming = TextTrimming.None; mt.Margin = new Thickness(0, 4, 0, 0); mt.LineHeight = 18; tcol.Children.Add(mt); }
            head.Children.Add(tcol);
            col.Children.Add(head);
            if (body != null) { if (body is FrameworkElement fb) fb.Margin = new Thickness(0, 16, 0, 0); col.Children.Add(body); }
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
            string accentId = null, cancelId = null;
            foreach (var (id, label, kind) in buttons)
            {
                var b = DlgBtn(label, kind);
                b.Margin = new Thickness(8, 0, 0, 0);
                var rid = id; b.Click += (s, e) => Close(rid);
                row.Children.Add(b);
                if (kind == "accent" || kind == "danger") accentId ??= id;
                if (id == "cancel") cancelId = id;
            }
            col.Children.Add(row);

            var card = new Border
            {
                Background = Br(P.Menu), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(P.Radius + 8),
                Padding = new Thickness(22, 20, 22, 18), Width = 440, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Effect = Shadow(P.Dark ? 0.55 : 0.22), Child = col, RenderTransformOrigin = new Point(0.5, 0.5), Opacity = 0,
                RenderTransform = new ScaleTransform(0.96, 0.96)
            };
            overlay.Children.Clear();
            overlay.Background = new SolidColorBrush(Color.FromArgb(P.Dark ? (byte)0x80 : (byte)0x40, 0, 0, 0));
            overlay.Children.Add(card);
            overlay.Visibility = Visibility.Visible;
            overlay.Opacity = 0;
            Fade(overlay, 1, 120);
            Fade(card, 1, 140);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            ((ScaleTransform)card.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
            ((ScaleTransform)card.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });

            void Close(string r)
            {
                if (done) return; done = true;
                var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(100));
                a.Completed += (s, e) => { overlay.Visibility = Visibility.Collapsed; overlay.Children.Clear(); };
                overlay.BeginAnimation(OpacityProperty, a);
                tcs.TrySetResult(r);
                Dispatcher.BeginInvoke(new Action(() => list?.Focus()), DispatcherPriority.Input);
            }
            overlay.MouseLeftButtonDown += OnBack;
            void OnBack(object s, MouseButtonEventArgs e) { if (e.OriginalSource == overlay) { overlay.MouseLeftButtonDown -= OnBack; Close(null); } }
            card.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { Close(null); e.Handled = true; }
                else if (e.Key == Key.Enter && accentId != null && !(Keyboard.FocusedElement is TextBox tb && tb.AcceptsReturn)) { Close(accentId); e.Handled = true; }
            };
            card.Loaded += (s, e) =>
            {
                var box = FindChild<TextBox>(card);
                if (box != null) { box.Focus(); box.SelectAll(); }
                else { card.Focusable = true; card.Focus(); }
            };
            return tcs.Task;
        }

        static T FindChild<T>(DependencyObject d) where T : DependencyObject
        {
            if (d == null) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is T t) return t;
                var r = FindChild<T>(c); if (r != null) return r;
            }
            return null;
        }

        static void Fade(UIElement e, double to, int ms) => e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)));

        Button DlgBtn(string label, string kind)
        {
            var style = kind == "accent" ? "AccentBtn" : kind == "danger" ? "DangerBtn" : "PillBtn";
            var b = new Button { Style = (Style)Resources[style], Content = Txt(label, 12.5, kind == "plain" ? P.Text : P.OnAccent, kind != "plain"), MinWidth = 84 };
            return b;
        }

        Task Info(string title, string message, string glyph = null, string tone = null) => Dialog(title, message, null, glyph ?? G.Info, tone, ("ok", "OK", "accent"));

        TextBox DlgField(string text, string hint = null)
        {
            var box = new TextBox { Style = (Style)Resources["Field"], Text = text ?? "", Height = 36, Padding = new Thickness(10, 0, 10, 0) };
            return box;
        }

        FrameworkElement Labeled(string label, UIElement field)
        {
            var c = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var l = Txt(label, 11.5, P.Sub, true); l.Margin = new Thickness(2, 0, 0, 6);
            c.Children.Add(l); c.Children.Add(field);
            return c;
        }

        // =====================================================================================
        // Toasts and the progress card
        // =====================================================================================
        void Toast(string text, string action = null, Action onAction = null, string glyph = null)
        {
            if (toastLayer == null) return;
            foreach (var old in toastLayer.Children.OfType<FrameworkElement>().Where(c => (c.Tag as string) == "toast").ToList()) toastLayer.Children.Remove(old);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ico(glyph ?? G.Check, P.Accent, 15, 2.2));
            var t = Txt(text, 12.5, P.Text); t.Margin = new Thickness(10, 0, 0, 0); t.MaxWidth = 420; row.Children.Add(t);
            var card = new Border
            {
                Tag = "toast", Background = Br(P.Menu), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20),
                Padding = new Thickness(16, 9, action != null ? 8 : 18, 9), Effect = Shadow(P.Dark ? 0.5 : 0.18, 22), Child = row,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 44),
                Opacity = 0, RenderTransform = new TranslateTransform(0, 10)
            };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(action != null ? 6 : 3.2) };
            void Hide() { timer.Stop(); var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160)); a.Completed += (s, e) => toastLayer.Children.Remove(card); card.BeginAnimation(OpacityProperty, a); }
            if (action != null)
            {
                var b = new Button { Style = (Style)Resources["CrumbBtn"], Content = Txt(action, 12.5, P.Accent, true), Margin = new Thickness(14, 0, 0, 0) };
                b.Click += (s, e) => { Hide(); onAction?.Invoke(); };
                row.Children.Add(b);
            }
            toastLayer.Children.Add(card);
            Fade(card, 1, 160);
            ((TranslateTransform)card.RenderTransform).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            timer.Tick += (s, e) => Hide();
            timer.Start();
        }

        /// A card at the bottom right while something runs; it only shows if the work takes more than a moment.
        IDisposable Busy(string text)
        {
            // same look as the transfer card: folder + title, a segmented bar, with a lit stretch sweeping across
            const int Ticks = 40;
            var segs = new UniformGrid { Rows = 1, Columns = Ticks };
            var ticks = new Border[Ticks];
            for (int i = 0; i < Ticks; i++) { ticks[i] = new Border { CornerRadius = new CornerRadius(2), Margin = new Thickness(1.2, 0, 1.2, 0) }; segs.Children.Add(ticks[i]); }
            var bar = new Border { Height = 28, CornerRadius = new CornerRadius(8), Background = Br(P.Dark ? "#2E2E36" : "#E7E7EA"), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), Padding = new Thickness(3, 4, 3, 4), Child = segs, Margin = new Thickness(0, 12, 0, 0) };
            var folder = Ico(G.Folder, P.Sub, 16, 1.7); folder.Margin = new Thickness(0, 0, 9, 0);
            var label = Row(0, folder, Txt(text, 13.5, P.Sub));
            var card = new Border
            {
                Tag = "busy", Width = 340, Background = Br(P.Menu), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
                Padding = new Thickness(18, 14, 18, 16), Effect = Shadow(P.Dark ? 0.5 : 0.12, 26), Child = Col(label, bar),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 20, 44), Opacity = 0
            };
            var on = Br("#F7931E"); int pos = -10;
            var sweep = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            sweep.Tick += (s, e) =>
            {
                pos = pos >= Ticks ? -10 : pos + 1;
                for (int i = 0; i < Ticks; i++) ticks[i].Background = i >= pos && i < pos + 10 ? on : Brushes.Transparent;
            };
            var show = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            show.Tick += (s, e) => { show.Stop(); toastLayer?.Children.Add(card); Fade(card, 1, 160); sweep.Start(); };
            show.Start();
            return new Done(() => { show.Stop(); sweep.Stop(); toastLayer?.Children.Remove(card); });
        }
        sealed class Done : IDisposable { readonly Action a; public Done(Action a) { this.a = a; } public void Dispose() => a(); }

        /// Runs shell work on its own STA thread so big copies don't freeze the window.
        static Task<T> Sta<T>(Func<T> f)
        {
            var tcs = new TaskCompletionSource<T>();
            var t = new Thread(() => { try { tcs.SetResult(f()); } catch (Exception ex) { tcs.SetException(ex); } }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA); t.Start();
            return tcs.Task;
        }

        // =====================================================================================
        // File operations with our own prompts, and Undo
        // =====================================================================================
        readonly Stack<(string label, Func<bool> undo)> undo = new Stack<(string, Func<bool>)>();
        static readonly HashSet<string> cutPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static string Leaf(string p) => System.IO.Path.GetFileName(p.TrimEnd('\\'));
        static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);
        static bool SameDir(string f, string folder) => string.Equals(System.IO.Path.GetDirectoryName(f.TrimEnd('\\')), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        static string Count(int n, string one = "item") => n == 1 ? "1 " + one : n + " " + one + "s";
        static HashSet<string> Entries(string dir) { try { return Directory.EnumerateFileSystemEntries(dir).ToHashSet(StringComparer.OrdinalIgnoreCase); } catch { return new HashSet<string>(); } }

        /// Copy or move files into a folder, asking about name clashes in our own dialog.
        async Task<bool> Transfer(IEnumerable<string> from, string target, bool move)
        {
            target = target.TrimEnd('\\'); if (target.Length == 2) target += "\\";
            var files = from.Where(f => !string.Equals(f.TrimEnd('\\'), target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                            .Where(f => !(Directory.Exists(f) && (target.TrimEnd('\\') + "\\").StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
                            .ToList();
            if (move) files = files.Where(f => !SameDir(f, target)).ToList();
            if (files.Count == 0) return false;
            bool keepBoth = !move && files.All(f => SameDir(f, target));
            if (!keepBoth)
            {
                var clash = files.Where(f => Exists(System.IO.Path.Combine(target, Leaf(f)))).ToList();
                if (clash.Count > 0)
                {
                    var names = new StackPanel();
                    foreach (var c in clash.Take(4)) { var r = Row(10, new Image { Source = FileIcons.Get(c, 32), Width = 18, Height = 18 }, Txt(Leaf(c), 12.5, P.Text)); r.Margin = new Thickness(0, 3, 0, 3); names.Children.Add(r); }
                    if (clash.Count > 4) names.Children.Add(Txt($"and {clash.Count - 4} more", 12, P.Sub));
                    var box = new Border { Background = Br(P.CardAlt), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(P.Radius), Padding = new Thickness(12, 8, 12, 8), Child = names };
                    var ans = await Dialog(clash.Count == 1 ? $"“{Leaf(clash[0])}” is already there" : $"{clash.Count} items are already there",
                        $"{NameOf(target)} already has {(clash.Count == 1 ? "an item" : "items")} with the same name. What should happen?", box, G.Copy, null,
                        ("replace", "Replace", "accent"), ("both", "Keep both", "plain"), ("skip", "Skip", "plain"));
                    if (ans == null) return false;
                    if (ans == "skip") files = files.Except(clash).ToList();
                    if (ans == "both") keepBoth = true;
                    if (files.Count == 0) return false;
                }
            }
            var before = Entries(target);
            var origins = files.Select(f => (src: f, dst: System.IO.Path.Combine(target, Leaf(f)))).ToList();
            bool ok;
            // copies, and moves to another drive, go through our engine for real progress; a move on the same drive is
            // just a rename (instant), and "Keep both" uses Windows' own renaming, so those stay with the shell
            if (!keepBoth && (!move || !files.All(f => SameVolume(f, target))))
            {
                var (res, job) = await CopyWithProgress(files, target, move);
                if (res == CopyResult.Cancelled)
                {
                    Toast($"{(move ? "Move" : "Copy")} cancelled · {job.FilesDone} of {job.Files} files done", glyph: G.Close);
                    return false;
                }
                ok = res == CopyResult.Done;
                if (!ok) files = job.Remaining;   // let Windows finish what we couldn't (it can ask for admin rights)
            }
            else
                using (Busy($"{(move ? "Moving" : "Copying")} {Count(files.Count)} to {NameOf(target)}"))
                    ok = await Sta(() => move ? ShellOps.Move(IntPtr.Zero, files, target, quiet: true) : ShellOps.Copy(IntPtr.Zero, files, target, quiet: true, keepBoth: keepBoth));
            if (!ok && files.Count > 0)
            {
                // maybe it needs admin rights or hit a locked file: let Windows try, with its own prompts
                ok = move ? ShellOps.Move(Hwnd, files, target) : ShellOps.Copy(Hwnd, files, target);
                if (!ok) return false;
            }
            var added = Entries(target).Where(p => !before.Contains(p)).ToList();
            if (move) undo.Push(($"Move {Count(files.Count)}", () => { foreach (var (src, dst) in origins) if (Exists(dst) && !Exists(src)) MovePath(dst, src); return true; }));
            else if (added.Count > 0) undo.Push(($"Copy {Count(added.Count)}", () => ShellOps.Delete(IntPtr.Zero, added, false, quiet: true)));
            if (added.Count == 1) pendingSelect = added[0];
            return true;
        }

        static void MovePath(string from, string to)
        {
            try { if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to); } catch { }
        }

        async void Paste()
        {
            if (Here == null) return;
            string[] files = null; bool cut = false;
            try
            {
                var data = Clipboard.GetDataObject();
                if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return;
                files = (string[])data.GetData(DataFormats.FileDrop);
                if (data.GetData("Preferred DropEffect") is MemoryStream ms) { var b = new byte[4]; ms.Read(b, 0, 4); cut = (BitConverter.ToInt32(b, 0) & 2) != 0; }
            }
            catch { return; }
            if (files == null || files.Length == 0) return;
            if (await Transfer(files, Here, cut) && cut) { try { Clipboard.Clear(); } catch { } cutPaths.Clear(); }
        }

        void CopySel(bool cut)
        {
            var s = Selected; if (s.Count == 0) return;
            ShellOps.SetClipboard(s.Select(i => i.Path), cut);
            cutPaths.Clear(); foreach (var i in items) i.Cut = false;
            if (cut) foreach (var i in s) { cutPaths.Add(i.Path); i.Cut = true; }
            Toast(cut ? $"Cut {Count(s.Count)} · paste to move" : $"Copied {Count(s.Count)}", glyph: cut ? G.Cut : G.Copy);
        }

        async void DeleteSel(bool permanent)
        {
            var s = Selected; if (s.Count == 0) return;
            var paths = s.Select(i => i.Path).ToList();
            string what = s.Count == 1 ? $"“{s[0].Name}”" : Count(s.Count);
            bool network = paths.Any(p => p.StartsWith(@"\\") || SafeDriveType(p) == DriveType.Network || SafeDriveType(p) == DriveType.Removable);
            if (permanent || network)
            {
                var ans = await Dialog($"Delete {what} for good?",
                    network && !permanent ? "Items on network and USB drives can't go to the Recycle Bin, so they'll be deleted permanently." : "They won't go to the Recycle Bin. This can't be undone.",
                    null, G.Bin, Danger, ("delete", "Delete", "danger"), ("cancel", "Cancel", "plain"));
                if (ans != "delete") return;
                permanent = true;
            }
            bool ok;
            using (Busy($"Deleting {Count(paths.Count)}"))
                ok = await Sta(() => ShellOps.Delete(IntPtr.Zero, paths, permanent, quiet: true));
            if (!ok) ok = ShellOps.Delete(Hwnd, paths, permanent);
            if (!ok) return;
            if (!permanent)
            {
                Func<bool> restore = () => RestoreFromBin(paths);
                undo.Push(($"Delete {Count(paths.Count)}", restore));
                Toast($"Moved {what} to the Recycle Bin", "Undo", () => { undo.TryPop(out _); RestoreFromBin(paths); }, G.Bin);
            }
            else Toast($"Deleted {what}", glyph: G.Bin);
        }

        static DriveType SafeDriveType(string p) { try { return new DriveInfo(System.IO.Path.GetPathRoot(p)).DriveType; } catch { return DriveType.Unknown; } }

        /// Put recently deleted items back from the Recycle Bin.
        static bool RestoreFromBin(IList<string> paths)
        {
            try
            {
                var t = Type.GetTypeFromProgID("Shell.Application"); dynamic sh = Activator.CreateInstance(t);
                dynamic bin = sh.NameSpace(10);
                var want = paths.Select(p => (dir: System.IO.Path.GetDirectoryName(p.TrimEnd('\\')), name: Leaf(p))).ToList();
                var hits = new List<dynamic>();
                foreach (dynamic it in bin.Items())
                {
                    string from = null, name = null;
                    try { from = (string)it.ExtendedProperty("System.Recycle.DeletedFrom"); } catch { }
                    try { name = (string)it.Name; } catch { }
                    if (from == null || name == null) continue;
                    if (want.Any(w => string.Equals(w.dir, from.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) &&
                                      (string.Equals(w.name, name, StringComparison.OrdinalIgnoreCase) || string.Equals(System.IO.Path.GetFileNameWithoutExtension(w.name), name, StringComparison.OrdinalIgnoreCase))))
                        hits.Add(it);
                }
                foreach (var it in hits) { try { it.InvokeVerb("undelete"); } catch { } }
                return hits.Count > 0;
            }
            catch { return false; }
        }

        async void UndoLast()
        {
            if (undo.Count == 0) { SendUndo(); return; }
            var (label, act) = undo.Pop();
            bool ok = await Sta(() => { try { return act(); } catch { return false; } });
            Toast(ok ? $"Undid: {label}" : $"Couldn't undo: {label}", glyph: G.Undo);
            Load(true);
        }

        void CopyPaths()
        {
            var s = Selected; var paths = s.Count > 0 ? s.Select(i => i.Path).ToList() : Here != null ? new List<string> { Here } : null;
            if (paths == null) return;
            try { Clipboard.SetText(string.Join("\r\n", paths.Select(p => "\"" + p + "\""))); } catch { }
            Toast(paths.Count == 1 ? "Copied the path" : $"Copied {paths.Count} paths", glyph: G.Link);
        }

        async void Duplicate() { var s = Selected; if (s.Count > 0 && Here != null) await Transfer(s.Select(i => i.Path), Here, false); }

        void Shortcuts()
        {
            var s = Selected; if (s.Count == 0 || Here == null) return;
            foreach (var i in s) MakeShortcut(i.Path, Here);
            Toast(s.Count == 1 ? "Shortcut created" : $"{s.Count} shortcuts created", glyph: G.Link);
        }

        static string Unique(string folder, string name, string ext)
        {
            string p = System.IO.Path.Combine(folder, name + ext); int n = 2;
            while (Exists(p)) p = System.IO.Path.Combine(folder, $"{name} ({n++}){ext}");
            return p;
        }

        async void Compress()
        {
            var s = Selected; if (s.Count == 0 || Here == null) return;
            var baseName = s.Count == 1 ? (s[0].IsDir ? s[0].Name : System.IO.Path.GetFileNameWithoutExtension(s[0].Name)) : NameOf(Here);
            var zip = Unique(Here, baseName, ".zip");
            var paths = s.Select(i => i.Path).ToList();
            bool ok;
            using (Busy($"Compressing {Count(paths.Count)}"))
                ok = await Task.Run(() =>
                {
                    try
                    {
                        using var fs = new FileStream(zip, FileMode.CreateNew);
                        using var za = new ZipArchive(fs, ZipArchiveMode.Create);
                        foreach (var p in paths)
                        {
                            if (Directory.Exists(p))
                            {
                                var root = System.IO.Path.GetDirectoryName(p.TrimEnd('\\'));
                                foreach (var f in Directory.EnumerateFiles(p, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                                    try { za.CreateEntryFromFile(f, System.IO.Path.GetRelativePath(root, f).Replace('\\', '/'), CompressionLevel.Optimal); } catch { }
                            }
                            else za.CreateEntryFromFile(p, Leaf(p), CompressionLevel.Optimal);
                        }
                        return true;
                    }
                    catch { try { File.Delete(zip); } catch { } return false; }
                });
            if (!ok) { await Info("Couldn't make the ZIP file", "Some files may be in use or you may not have access to this folder.", G.Zip, Danger); return; }
            undo.Push(("Compress", () => ShellOps.Delete(IntPtr.Zero, new[] { zip }, false, quiet: true)));
            pendingRename = zip; reloadTimer.Stop(); LoadThenRename();
        }

        async void Extract(FileItem it)
        {
            if (Here == null) return;
            var dest = Unique(Here, System.IO.Path.GetFileNameWithoutExtension(it.Name), "");
            bool ok;
            using (Busy($"Extracting {it.Name}"))
                ok = await Task.Run(() => { try { ZipFile.ExtractToDirectory(it.Path, dest); return true; } catch { return false; } });
            if (!ok) { await Info("Couldn't extract this file", "It may be damaged, password-protected or not a ZIP archive.", G.Zip, Danger); return; }
            undo.Push(("Extract", () => ShellOps.Delete(IntPtr.Zero, new[] { dest }, false, quiet: true)));
            pendingSelect = dest; Load(false);
            Toast($"Extracted to {Leaf(dest)}", "Open", () => Navigate(dest, true), G.Zip);
        }

        void InvertSelection()
        {
            if (list == null) return;
            var sel = list.SelectedItems.Cast<FileItem>().ToHashSet();
            list.SelectedItems.Clear();
            foreach (var i in items) if (!sel.Contains(i)) list.SelectedItems.Add(i);
        }

        void OpenWith(FileItem it) { try { System.Diagnostics.Process.Start("rundll32.exe", "shell32.dll,OpenAs_RunDLL " + it.Path); } catch { } }

        // =====================================================================================
        // Right-click menu (ours), with Windows' full one one click away
        // =====================================================================================
        void ShowMenu(Point screen, UIElement anchor = null)
        {
            if (anchor == null && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { NativeMenu(MousePx()); return; }   // Shift+right-click: Windows' full menu
            var sel = Selected;
            var m = new ContextMenu();
            if (sel.Count > 0)
            {
                bool one = sel.Count == 1; var it = sel[0];
                m.Items.Add(QuickRow(m, (G.Cut, "Cut", () => CopySel(true)), (G.Copy, "Copy", () => CopySel(false)),
                    (G.Rename, one ? "Rename" : "Rename all", () => StartRename(it)), (G.Link, "Copy path", CopyPaths), (G.Bin, "Delete", () => DeleteSel(false))));
                m.Items.Add(MI(one ? "Open" : $"Open {sel.Count} items", () => { if (one) OpenItem(it, false); else foreach (var i in sel.Take(15)) { if (i.IsDir) NewTab(i.Path); else ShellOps.Open(i.Path); } }, "Enter", G.Open));
                if (one && it.IsDir)
                {
                    m.Items.Add(MI("Open in new tab", () => NewTab(it.Path), "Ctrl+click", G.Tab));
                    m.Items.Add(MI("Open in new window", () => Open(it.Path), null, G.Window));
                }
                if (one && !it.IsDir) m.Items.Add(MI("Open with…", () => OpenWith(it), null, G.Apps));
                if (one && ImageExt.Contains(it.Ext))
                {
                    m.Items.Add(MI("Set as desktop background", () => { if (SystemParametersInfo(0x14, 0, it.Path, 3)) Toast("Desktop background set", glyph: G.Picture); }, null, G.Picture));
                    m.Items.Add(MI("Rotate right", () => Rotate(it), null, G.Undo));
                }
                m.Items.Add(new Separator());
                m.Items.Add(MI("Duplicate", Duplicate, null, G.Duplicate));
                m.Items.Add(MoveCopyMenu("Move to", true, sel)); m.Items.Add(MoveCopyMenu("Copy to", false, sel));
                m.Items.Add(MI("Compress to ZIP", Compress, null, G.Zip));
                if (one && it.Ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)) m.Items.Add(MI("Extract here", () => Extract(it), null, G.Unzip));
                m.Items.Add(MI("Create shortcut", Shortcuts, null, G.Link));
                if (one && it.IsDir)
                {
                    bool pinned = Settings.FilesPins.Any(x => string.Equals(x, it.Path, StringComparison.OrdinalIgnoreCase));
                    m.Items.Add(MI(pinned ? "Unpin from sidebar" : "Pin to sidebar", () => { if (pinned) Settings.FilesPins.RemoveAll(x => string.Equals(x, it.Path, StringComparison.OrdinalIgnoreCase)); else Settings.FilesPins.Add(it.Path); Settings.Save(); RebuildAll(); }, null, G.Pin));
                }
                m.Items.Add(new Separator());
                m.Items.Add(MI("Delete permanently", () => DeleteSel(true), "Shift+Del", G.Bin, Danger));
                m.Items.Add(MI("Properties", () => ShowProperties(sel.Select(i => i.Path).ToList()), "Alt+Enter", G.Info));
            }
            else
            {
                var nw = new MenuItem { Header = "New", Icon = MenuIco(G.Plus) };
                nw.Items.Add(MI("Folder", NewFolder, "Ctrl+Shift+N", G.Folder));
                nw.Items.Add(new Separator());
                nw.Items.Add(MI("Text document", () => NewFile("New Text Document", ".txt"), null, G.Doc));
                nw.Items.Add(MI("Markdown file", () => NewFile("New Note", ".md"), null, G.Doc));
                nw.Items.Add(MI("Word document", () => NewFile("New Document", ".docx"), null, G.Doc));
                m.Items.Add(nw);
                var paste = MI("Paste", Paste, "Ctrl+V", G.Paste); paste.IsEnabled = ShellOps.CanPaste() && Here != null; m.Items.Add(paste);
                m.Items.Add(MI(undo.Count > 0 ? "Undo " + undo.Peek().label.ToLowerInvariant() : "Undo", UndoLast, "Ctrl+Z", G.Undo));
                m.Items.Add(new Separator());
                var view = new MenuItem { Header = "View", Icon = MenuIco(G.Grid) };
                foreach (var (v, l) in new[] { ("icons", "Icons"), ("gallery", "Gallery"), ("list", "List"), ("details", "Details") }) { var i = MI(l, () => SetView(v)); i.IsCheckable = true; i.IsChecked = Settings.FilesView == v; view.Items.Add(i); }
                m.Items.Add(view);
                var sort = new MenuItem { Header = "Sort by", Icon = MenuIco(G.Sort) };
                foreach (var (k, l) in new[] { ("name", "Name"), ("modified", "Date modified"), ("type", "Type"), ("size", "Size") }) { var i = MI(l, () => { SortKey = k; Settings.Save(); Build(); Load(true); }); i.IsCheckable = true; i.IsChecked = SortKey == k; sort.Items.Add(i); }
                sort.Items.Add(new Separator());
                var desc = MI("Descending", () => { SortDesc = !SortDesc; Settings.Save(); Build(); Load(true); }); desc.IsCheckable = true; desc.IsChecked = SortDesc; sort.Items.Add(desc);
                m.Items.Add(sort);
                m.Items.Add(MI("Select all", () => list?.SelectAll(), "Ctrl+A", G.Select));
                m.Items.Add(MI("Refresh", () => Load(true), "F5", G.Refresh));
                m.Items.Add(new Separator());
                if (Here != null)
                {
                    var here = Here;
                    m.Items.Add(MI("Open in Terminal", () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("wt.exe", $"-d \"{here}\"") { UseShellExecute = true }); } catch { ShellOps.Open("cmd.exe"); } }, null, G.Terminal));
                    m.Items.Add(MI("Copy folder path", CopyPaths, null, G.Link));
                    m.Items.Add(MI("Properties", () => ShowProperties(new List<string> { here }), "Alt+Enter", G.Info));
                }
            }
            m.Items.Add(new Separator());
            m.Items.Add(MI("Show more options", () => NativeMenu(MousePx()), "Shift+F10", G.More));
            if (anchor != null) { m.Placement = PlacementMode.Relative; m.PlacementTarget = anchor; m.HorizontalOffset = 20; m.VerticalOffset = 10; m.IsOpen = true; }
            else OpenMenu(m);
        }

        Viewbox MenuIco(string glyph, string color = null) => Ico(glyph, color ?? P.Sub, 15, 1.8);

        MenuItem MI(string header, Action a, string gesture, string glyph, string color = null)
        {
            var i = MI(header, a, gesture);
            if (glyph != null) i.Icon = MenuIco(glyph, color);
            if (color != null) i.Foreground = Br(color);
            return i;
        }

        /// A row of icon buttons across the top of the menu, like Windows 11's.
        FrameworkElement QuickRow(ContextMenu m, params (string glyph, string tip, Action a)[] acts)
        {
            var row = new UniformGrid { Rows = 1, Margin = new Thickness(2, 2, 2, 4) };
            foreach (var (g, tip, a) in acts)
            {
                var b = new Button { Style = (Style)Resources["IconBtn"], Width = double.NaN, Height = 36, Content = Ico(g, g == G.Bin ? Danger : P.Text, 16, 1.9), ToolTip = Tip(tip) };
                var act = a; b.Click += (s, e) => { m.IsOpen = false; act(); };
                row.Children.Add(b);
            }
            var wrap = new Border { Child = row, BorderBrush = Br(P.Line), BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(0, 0, 0, 2) };
            return wrap;
        }

        MenuItem MoveCopyMenu(string header, bool move, List<FileItem> sel)
        {
            var mi = new MenuItem { Header = header, Icon = MenuIco(move ? G.MoveTo : G.Copy) };
            var paths = sel.Select(i => i.Path).ToList();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Places().Where(p => Directory.Exists(p.Loc)))
            {
                if (!seen.Add(p.Loc)) continue;
                var loc = p.Loc;
                mi.Items.Add(MI(p.Label, async () => { if (await Transfer(paths, loc, move)) Toast($"{(move ? "Moved" : "Copied")} {Count(paths.Count)} to {NameOf(loc)}", "Open", () => Navigate(loc, true), move ? G.MoveTo : G.Copy); }, null, G.Folder));
            }
            mi.Items.Add(new Separator());
            mi.Items.Add(MI("Choose a folder…", async () =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = header, InitialDirectory = Here ?? KnownFolders.User };
                if (dlg.ShowDialog(this) == true && await Transfer(paths, dlg.FolderName, move))
                    Toast($"{(move ? "Moved" : "Copied")} {Count(paths.Count)} to {NameOf(dlg.FolderName)}", "Open", () => Navigate(dlg.FolderName, true), move ? G.MoveTo : G.Copy);
            }, null, G.More));
            return mi;
        }

        /// Windows' own right-click menu (Send to, 7-Zip, Open with, …).
        void NativeMenu(Point screen)
        {
            var sel = Selected;
            string folder = Directory.Exists(tab.Loc) ? tab.Loc : KnownFolders.User;
            ShellOps.OwnVerb = verb =>
            {
                if (verb == "rename" && sel.Count >= 1) { StartRename(sel[0]); return true; }
                if ((verb == "open" || verb == "explore" || verb == "opennewwindow") && sel.Count == 1 && sel[0].IsDir) { if (verb == "opennewwindow") Open(sel[0].Path); else Navigate(sel[0].Path, true); return true; }
                if (verb == "opennewtab" && sel.Count == 1 && sel[0].IsDir) { NewTab(sel[0].Path); return true; }
                if (verb == "newfolder") { NewFolder(); return true; }
                if (verb == "refresh") { Load(true); return true; }
                if (verb == "delete") { DeleteSel(false); return true; }
                if (verb == "properties") { ShowProperties(sel.Count > 0 ? sel.Select(i => i.Path).ToList() : new List<string> { folder }); return true; }
                if (verb == "paste") { Paste(); return true; }
                if (verb == "copy") { CopySel(false); return true; }
                if (verb == "cut") { CopySel(true); return true; }
                return false;
            };
            if (sel.Count > 0)
            {
                var first = System.IO.Path.GetDirectoryName(sel[0].Path.TrimEnd('\\')) ?? folder;
                var same = sel.Where(s => string.Equals(System.IO.Path.GetDirectoryName(s.Path.TrimEnd('\\')), first, StringComparison.OrdinalIgnoreCase)).Select(s => s.Path).ToList();
                ShellOps.ContextMenu(this, first, same, screen);
            }
            else ShellOps.ContextMenu(this, folder, new List<string>(), screen);
            ShellOps.OwnVerb = null;
        }

        // =====================================================================================
        // Rename: a floating card over the item, checked as you type
        // =====================================================================================
        static readonly string[] reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

        string NameProblem(string n, FileItem it)
        {
            if (n.Length == 0) return "Type a name";
            if (n.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) return "A name can't contain  \\ / : * ? \" < > |";
            if (n.EndsWith(".") || n.EndsWith(" ")) return "A name can't end with a dot or a space";
            if (reserved.Contains(System.IO.Path.GetFileNameWithoutExtension(n).ToUpperInvariant())) return "Windows keeps that name for itself";
            if (n.Length > 240) return "That name is too long";
            var dir = System.IO.Path.GetDirectoryName(it.Path.TrimEnd('\\')) ?? "";
            if (!string.Equals(n, it.Name, StringComparison.OrdinalIgnoreCase) && Exists(System.IO.Path.Combine(dir, n))) return "There's already an item with that name here";
            return null;
        }

        void StartRename(FileItem it)
        {
            if (list == null || it == null) return;
            var sel = Selected;
            if (sel.Count > 1 && sel.Contains(it)) { BatchRename(sel); return; }
            list.ScrollIntoView(it); list.UpdateLayout();
            var container = list.ItemContainerGenerator.ContainerFromItem(it) as FrameworkElement;
            string view = Settings.FilesView;
            bool tile = view == "icons" || view == "gallery";

            var box = new TextBox
            {
                Text = it.Name, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Br(P.Text), CaretBrush = Br(P.Accent),
                SelectionBrush = Br(P.Accent), FontSize = 13, FontFamily = UI.Font, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0), Height = 26
            };
            var icon = new Image { Source = it.Icon, Width = 18, Height = 18, Margin = new Thickness(2, 0, 9, 0) };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            var field = new DockPanel(); DockPanel.SetDock(icon, Dock.Left); field.Children.Add(icon); field.Children.Add(box);
            var ring = new Border { Background = Br(P.Field), BorderBrush = Br(P.Accent), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(P.Radius), Padding = new Thickness(8, 3, 8, 3), Child = field };
            var hint = Txt("Enter to save  ·  Esc to cancel  ·  Tab for next", 11, P.Sub);
            hint.Margin = new Thickness(4, 7, 4, 1);
            var card = new Border
            {
                Background = Br(P.Menu), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(P.Radius + 4), Padding = new Thickness(6, 6, 6, 5),
                Effect = Shadow(P.Dark ? 0.5 : 0.2, 22), Child = Col(ring, hint), Margin = new Thickness(14, 6, 14, 20),
                Width = Math.Max(280, tile ? 280 : (container?.ActualWidth ?? 300) * 0.55)
            };
            // the editor sits inside the window, right on the item's row or tile (where the name will be once saved)
            card.Margin = new Thickness(0);
            var host = new Canvas { ClipToBounds = true };
            host.Children.Add(card);
            toastLayer?.Children.Add(host);
            int tries = 0;
            void Place()
            {
                var c = list.ItemContainerGenerator.ContainerFromItem(it) as FrameworkElement;
                if ((c == null || !c.IsVisible || PresentationSource.FromVisual(c) == null) && tries++ < 6)
                { list.ScrollIntoView(it); Dispatcher.BeginInvoke(new Action(Place), DispatcherPriority.Background); return; }
                if (c == null || toastLayer == null || !c.IsVisible) { Canvas.SetLeft(card, Math.Max(0, (toastLayer.ActualWidth - card.Width) / 2)); Canvas.SetTop(card, 120); return; }
                var at = c.TransformToVisual(toastLayer).Transform(new Point(0, 0));
                if (!tile) card.Width = Math.Max(280, Math.Min(520, c.ActualWidth * 0.55));
                double x = tile ? at.X + (c.ActualWidth - card.Width) / 2 : at.X + 4;
                double y = tile ? at.Y + c.ActualHeight - 52 : at.Y + (c.ActualHeight - 38) / 2;
                x = Math.Max(8, Math.Min(toastLayer.ActualWidth - card.Width - 8, x));
                y = Math.Max(8, Math.Min(toastLayer.ActualHeight - 80, y));
                Canvas.SetLeft(card, x); Canvas.SetTop(card, y);
            }
            card.Opacity = 0; Fade(card, 1, 120);
            Place();
            // clicking anywhere else saves, like File Explorer; scrolling or resizing keeps it on its item
            bool done = false; EventHandler away = null; MouseButtonEventHandler outside = null; ScrollChangedEventHandler moved = null; SizeChangedEventHandler resized = null;
            away = (s, e) => Finish(true);
            outside = (s, e) => { if (!card.IsMouseOver) Finish(true); };
            PreviewMouseDown += outside;
            moved = (s, e) => Place();
            list.AddHandler(ScrollViewer.ScrollChangedEvent, moved);
            resized = (s, e) => Place();
            SizeChanged += resized;
            void CloseEditor() { Deactivated -= away; PreviewMouseDown -= outside; SizeChanged -= resized; list?.RemoveHandler(ScrollViewer.ScrollChangedEvent, moved); toastLayer?.Children.Remove(host); }

            void Check()
            {
                var p = NameProblem(box.Text.Trim(), it);
                ring.BorderBrush = Br(p == null ? P.Accent : Danger);
                hint.Text = p ?? "Enter to save  ·  Esc to cancel  ·  Tab for next";
                hint.Foreground = Br(p == null ? P.Sub : Danger);
            }
            box.TextChanged += (s, e) => Check();

            async void Finish(bool apply, bool next = false)
            {
                if (done) return; done = true;
                var n = box.Text.Trim();
                CloseEditor();
                if (apply && n != it.Name && NameProblem(n, it) == null)
                {
                    if (!it.IsDir && !string.Equals(System.IO.Path.GetExtension(n), it.Ext, StringComparison.OrdinalIgnoreCase))
                    {
                        var oldExt = it.Ext.Length > 0 ? it.Ext : "no extension";
                        var newExt = System.IO.Path.GetExtension(n); if (newExt.Length == 0) newExt = "no extension";
                        var a = await Dialog("Change the file type?", $"You're changing {oldExt} to {newExt}. The file might not open correctly afterwards.", null, G.Rename, null,
                            ("change", "Change it", "accent"), ("keep", $"Keep {it.Ext}", "plain"));
                        if (a == null) { list?.Focus(); return; }
                        if (a == "keep") n = System.IO.Path.GetFileNameWithoutExtension(n) + it.Ext;
                        if (n == it.Name || NameProblem(n, it) != null) { list?.Focus(); return; }
                    }
                    var dir = System.IO.Path.GetDirectoryName(it.Path.TrimEnd('\\')) ?? "";
                    var to = System.IO.Path.Combine(dir, n); var from = it.Path;
                    pendingSelect = to;
                    if (ShellOps.Rename(Hwnd, from, n))
                        undo.Push(($"Rename to {n}", () => { if (Exists(to) && !Exists(from)) { MovePath(to, from); return true; } return false; }));
                    Load(false);
                }
                if (next)
                {
                    int idx = items.IndexOf(it);
                    var nextItem = idx >= 0 && idx + 1 < items.Count ? items[idx + 1] : null;
                    if (nextItem != null) await Dispatcher.BeginInvoke(new Action(() =>
                    {
                        var hit = items.FirstOrDefault(x => string.Equals(x.Path, nextItem.Path, StringComparison.OrdinalIgnoreCase)) ?? nextItem;
                        list.SelectedItems.Clear(); list.SelectedItem = hit; StartRename(hit);
                    }), DispatcherPriority.ApplicationIdle);
                }
                list?.Focus();
            }
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { if (NameProblem(box.Text.Trim(), it) == null || box.Text.Trim() == it.Name) Finish(true); e.Handled = true; }
                else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
                else if (e.Key == Key.Tab) { Finish(true, true); e.Handled = true; }
            };
            Deactivated += away;
            box.Focus(); Keyboard.Focus(box);
            Dispatcher.BeginInvoke(new Action(() => { box.Focus(); Keyboard.Focus(box); }), DispatcherPriority.Input);
            int dot = it.IsDir ? -1 : it.Name.LastIndexOf('.');
            box.Select(0, dot > 0 ? dot : it.Name.Length);
        }

        // =====================================================================================
        // Batch rename
        // =====================================================================================
        async void BatchRename(List<FileItem> sel)
        {
            var mode = "number";
            var baseBox = DlgField(sel[0].IsDir ? sel[0].Name : System.IO.Path.GetFileNameWithoutExtension(sel[0].Name));
            var startBox = DlgField("1"); startBox.Width = 70;
            var findBox = DlgField(""); var replBox = DlgField("");
            var numPane = new DockPanel();
            var sp = Labeled("Start at", startBox); DockPanel.SetDock(sp, Dock.Right); ((FrameworkElement)sp).Margin = new Thickness(10, 0, 0, 10);
            numPane.Children.Add(sp); numPane.Children.Add(Labeled("Name", baseBox));
            var repPane = new StackPanel { Visibility = Visibility.Collapsed };
            repPane.Children.Add(Labeled("Find", findBox)); repPane.Children.Add(Labeled("Replace with", replBox));
            var preview = new StackPanel();
            var previewCard = new Border { Background = Br(P.CardAlt), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(P.Radius), Padding = new Thickness(12, 8, 12, 8), Child = preview, Margin = new Thickness(0, 4, 0, 0) };

            List<(FileItem it, string name)> Plan()
            {
                var res = new List<(FileItem, string)>();
                int.TryParse(startBox.Text, out int start); if (start < 0) start = 1;
                int i = 0;
                foreach (var it in sel)
                {
                    string ext = it.IsDir ? "" : it.Ext, stem = it.IsDir ? it.Name : System.IO.Path.GetFileNameWithoutExtension(it.Name);
                    string n = mode == "number" ? $"{baseBox.Text.Trim()} ({start + i})" + ext
                                                : (findBox.Text.Length == 0 ? it.Name : stem.Replace(findBox.Text, replBox.Text, StringComparison.OrdinalIgnoreCase) + ext);
                    res.Add((it, n)); i++;
                }
                return res;
            }
            void Refresh()
            {
                preview.Children.Clear();
                foreach (var (it, n) in Plan().Take(5))
                {
                    var bad = NameProblem(n, it) != null && n != it.Name;
                    var r = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                    var a = Txt(it.Name, 12, P.Sub); a.Width = 150; DockPanel.SetDock(a, Dock.Left); r.Children.Add(a);
                    var arrow = Ico(G.Fwd, P.Sub, 11, 2); arrow.Margin = new Thickness(6, 0, 10, 0); DockPanel.SetDock(arrow, Dock.Left); r.Children.Add(arrow);
                    r.Children.Add(Txt(n, 12, bad ? Danger : P.Text, true));
                    preview.Children.Add(r);
                }
                if (sel.Count > 5) preview.Children.Add(Txt($"and {sel.Count - 5} more", 11.5, P.Sub));
            }
            foreach (var b in new[] { baseBox, startBox, findBox, replBox }) b.TextChanged += (s, e) => Refresh();

            var seg = new Border { Background = Br(P.CardAlt), CornerRadius = new CornerRadius(P.Radius), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14) };
            var segRow = new StackPanel { Orientation = Orientation.Horizontal }; seg.Child = segRow;
            Button numBtn = null, repBtn = null;
            void SetMode(string m)
            {
                mode = m;
                numPane.Visibility = m == "number" ? Visibility.Visible : Visibility.Collapsed;
                repPane.Visibility = m == "replace" ? Visibility.Visible : Visibility.Collapsed;
                numBtn.Background = Br(m == "number" ? P.Card : "#00000000"); repBtn.Background = Br(m == "replace" ? P.Card : "#00000000");
                Refresh();
            }
            numBtn = new Button { Style = (Style)Resources["SegBtn"], Content = Txt("Number them", 12, P.Text) }; numBtn.Click += (s, e) => SetMode("number");
            repBtn = new Button { Style = (Style)Resources["SegBtn"], Content = Txt("Find and replace", 12, P.Text) }; repBtn.Click += (s, e) => SetMode("replace");
            segRow.Children.Add(numBtn); segRow.Children.Add(repBtn);
            var body = Col(seg, numPane, repPane, Txt("Preview", 11.5, P.Sub, true), previewCard);
            body.Loaded += (s, e) => Dispatcher.BeginInvoke(new Action(() => { baseBox.Focus(); baseBox.SelectAll(); }), DispatcherPriority.Input);
            SetMode("number");

            var ans = await Dialog($"Rename {sel.Count} items", "Give them one name with numbers, or change part of each name.", body, G.Rename, null,
                ("rename", "Rename", "accent"), ("cancel", "Cancel", "plain"));
            if (ans != "rename") return;
            var plan = Plan().Where(p => p.name != p.it.Name && NameProblem(p.name, p.it) == null).ToList();
            if (plan.Count == 0) return;
            // two steps so names can swap without clashing
            var moves = new List<(string from, string to)>();
            var temps = new List<(string tmp, string to, string from)>();
            int k = 0;
            foreach (var (it, n) in plan)
            {
                var dir = System.IO.Path.GetDirectoryName(it.Path.TrimEnd('\\')) ?? "";
                var tmp = System.IO.Path.Combine(dir, $".renaming-{Environment.TickCount}-{k++}");
                try { MovePathOrThrow(it.Path, tmp); temps.Add((tmp, System.IO.Path.Combine(dir, n), it.Path)); } catch { }
            }
            foreach (var (tmp, to, from) in temps)
            {
                try { MovePathOrThrow(tmp, Exists(to) ? Unique(System.IO.Path.GetDirectoryName(to), System.IO.Path.GetFileNameWithoutExtension(to), System.IO.Path.GetExtension(to)) : to); moves.Add((from, to)); }
                catch { MovePath(tmp, from); }
            }
            undo.Push(($"Rename {Count(moves.Count)}", () => { foreach (var (from, to) in moves) if (Exists(to) && !Exists(from)) MovePath(to, from); return true; }));
            Load(false);
            Toast($"Renamed {Count(moves.Count)}", "Undo", UndoLast, G.Rename);
        }

        static void MovePathOrThrow(string from, string to) { if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to); }

        // =====================================================================================
        // Properties
        // =====================================================================================
        async void ShowProperties(List<string> paths)
        {
            if (paths == null || paths.Count == 0) return;
            if (paths.All(p => p.Length <= 3)) { ShellOps.Properties(Hwnd, paths[0]); return; }   // drives: Windows' sheet has the tools
            var cts = new CancellationTokenSource();
            bool one = paths.Count == 1; var p0 = paths[0]; bool dir = Directory.Exists(p0);
            var body = new StackPanel();
            var icon = new Image { Source = dir ? IconArt.Get(ArtFor(p0), 128) : FileIcons.Get(p0, 96), Width = 56, Height = 56, Margin = new Thickness(0, 0, 14, 0) };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            if (one && !dir) FileIcons.Thumb(p0, 128, t => icon.Source = t);
            var name = Txt(one ? Leaf(p0) : $"{paths.Count} items", 14, P.Text, true); name.TextWrapping = TextWrapping.Wrap; name.TextTrimming = TextTrimming.None;
            var type = Txt(one ? (dir ? "File folder" : FileTypes.Name(System.IO.Path.GetExtension(p0))) : "Several items", 12, P.Sub);
            var head = new DockPanel(); DockPanel.SetDock(icon, Dock.Left); head.Children.Add(icon); head.Children.Add(Col(name, type));
            body.Children.Add(head);

            var grid = new Grid { Margin = new Thickness(0, 16, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) }); grid.ColumnDefinitions.Add(new ColumnDefinition());
            TextBlock Prop(string k, string v)
            {
                int r = grid.RowDefinitions.Count; grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var kt = Txt(k, 12, P.Sub); kt.Margin = new Thickness(0, 5, 0, 5); kt.VerticalAlignment = VerticalAlignment.Top;
                var vt = Txt(v, 12, P.Text); vt.Margin = new Thickness(0, 5, 0, 5); vt.TextWrapping = TextWrapping.Wrap; vt.TextTrimming = TextTrimming.None;
                Grid.SetRow(kt, r); Grid.SetRow(vt, r); Grid.SetColumn(vt, 1); grid.Children.Add(kt); grid.Children.Add(vt);
                return vt;
            }
            string Date(DateTime d) => d.ToString("dddd, MMM d, yyyy  ·  h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
            Prop("Location", System.IO.Path.GetDirectoryName(p0.TrimEnd('\\')) ?? p0);
            var sizeT = Prop("Size", "Working it out…");
            TextBlock containsT = (one && !dir) ? null : Prop("Contains", "…");
            CheckBox ro = null, hid = null; FileAttributes attrs = 0;
            if (one)
            {
                try
                {
                    FileSystemInfo fi = dir ? new DirectoryInfo(p0) : new FileInfo(p0);
                    attrs = fi.Attributes;
                    Prop("Created", Date(fi.CreationTime)); Prop("Modified", Date(fi.LastWriteTime)); Prop("Opened", Date(fi.LastAccessTime));
                }
                catch { }
                ro = new CheckBox { Content = Txt("Read-only", 12.5, P.Text), IsChecked = (attrs & FileAttributes.ReadOnly) != 0, Margin = new Thickness(0, 0, 18, 0) };
                hid = new CheckBox { Content = Txt("Hidden", 12.5, P.Text), IsChecked = (attrs & FileAttributes.Hidden) != 0 };
            }
            body.Children.Add(new Border { Height = 1, Background = Br(P.Line), Margin = new Thickness(0, 14, 0, 0) });
            body.Children.Add(grid);
            if (ro != null) { var r = Row(0, ro, hid); r.Margin = new Thickness(0, 12, 0, 0); body.Children.Add(r); }

            _ = Task.Run(() =>
            {
                long bytes = 0; int files = 0, folders = 0; var last = DateTime.MinValue;
                void Push(bool final)
                {
                    var (b, f, d) = (bytes, files, folders);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        sizeT.Text = $"{Downloads.Size(b)}  ({b:N0} bytes){(final ? "" : "…")}";
                        if (containsT != null) containsT.Text = $"{f:N0} files, {d:N0} folders{(final ? "" : "…")}";
                    }));
                }
                foreach (var p in paths)
                {
                    if (cts.IsCancellationRequested) return;
                    try
                    {
                        if (Directory.Exists(p))
                        {
                            if (!one) folders++;
                            foreach (var fi in new DirectoryInfo(p).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }))
                            {
                                if (cts.IsCancellationRequested) return;
                                if (fi is FileInfo f) { files++; try { bytes += f.Length; } catch { } } else folders++;
                                if ((DateTime.Now - last).TotalMilliseconds > 250) { last = DateTime.Now; Push(false); }
                            }
                        }
                        else { files++; bytes += new FileInfo(p).Length; }
                    }
                    catch { }
                }
                Push(true);
            });

            var ans = await Dialog(one ? "Properties" : "Properties", null, body, G.Info, null, ("done", "Done", "accent"), ("windows", "More in Windows…", "plain"));
            cts.Cancel();
            if (ans == "windows") { ShellOps.Properties(Hwnd, p0); return; }
            if (ans == "done" && ro != null)
            {
                var want = attrs;
                want = ro.IsChecked == true ? want | FileAttributes.ReadOnly : want & ~FileAttributes.ReadOnly;
                want = hid.IsChecked == true ? want | FileAttributes.Hidden : want & ~FileAttributes.Hidden;
                if (want != attrs) { try { File.SetAttributes(p0, want); Load(true); } catch (Exception ex) { await Info("Couldn't change that", ex.Message, G.Info, Danger); } }
            }
        }

        // =====================================================================================
        // Box selection, dragging several items, the drag preview and drop highlight
        // =====================================================================================
        Canvas marqueeLayer; Border marquee;
        bool marqueeOn; Point marqueeStart; HashSet<FileItem> marqueeBase; FileItem deferSingle;
        ScrollViewer listScroll;

        FrameworkElement WrapListing(ListBox lb)
        {
            var g = new Grid();
            g.Children.Add(lb);
            marqueeLayer = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
            marquee = new Border { BorderBrush = Br(P.Accent), BorderThickness = new Thickness(1), Background = Tint(P.Accent, 0x22), CornerRadius = new CornerRadius(4), Visibility = Visibility.Collapsed };
            marqueeLayer.Children.Add(marquee);
            g.Children.Add(marqueeLayer);
            lb.PreviewMouseLeftButtonDown += OnListDown;
            lb.PreviewMouseLeftButtonUp += OnListUp;
            lb.PreviewMouseMove += OnMarqueeMove;   // before the ListBox's own drag-select, which would otherwise take the moves
            lb.LostMouseCapture += (s, e) => EndMarquee();
            lb.GiveFeedback += (s, e) => MoveGhost();
            lb.DragLeave += (s, e) => SetDropHover(null);
            lb.Loaded += (s, e) => { listScroll = FindChild<ScrollViewer>(lb); if (listScroll != null) listScroll.ScrollChanged += OnListScrolled; };
            return g;
        }

        static bool OnScrollBar(DependencyObject d)
        {
            while (d != null) { if (d is ScrollBar) return true; if (d is ListBoxItem) return false; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d); }
            return false;
        }

        void OnListDown(object s, MouseButtonEventArgs e)
        {
            dragStart = e.GetPosition(list); dragItem = ItemAt(e); deferSingle = null;
            if (OnScrollBar(e.OriginalSource as DependencyObject)) return;
            var mod = Keyboard.Modifiers;
            if (dragItem == null)
            {
                // empty space: start a selection box
                marqueeOn = true; marqueeStart = dragStart;
                marqueeBase = mod.HasFlag(ModifierKeys.Control) || mod.HasFlag(ModifierKeys.Shift) ? list.SelectedItems.Cast<FileItem>().ToHashSet() : new HashSet<FileItem>();
                if (marqueeBase.Count == 0) list.SelectedItems.Clear();
                list.Focus(); list.CaptureMouse();
                e.Handled = true;
                return;
            }
            // pressing one of several selected items keeps the selection so they can all be dragged
            if (e.ClickCount == 1 && mod == ModifierKeys.None && list.SelectedItems.Count > 1 && list.SelectedItems.Contains(dragItem))
            {
                deferSingle = dragItem; list.Focus(); e.Handled = true;
            }
        }

        void OnListUp(object s, MouseButtonEventArgs e)
        {
            if (marqueeOn) { EndMarquee(); e.Handled = true; return; }
            if (deferSingle != null) { list.SelectedItems.Clear(); list.SelectedItem = deferSingle; deferSingle = null; }
        }

        void EndMarquee()
        {
            if (!marqueeOn) return;
            marqueeOn = false; marquee.Visibility = Visibility.Collapsed;
            if (list.IsMouseCaptured) list.ReleaseMouseCapture();
        }

        void OnListScrolled(object s, ScrollChangedEventArgs e)
        {
            if (!marqueeOn || e.VerticalChange == 0) return;
            double unit = 1;
            if (ScrollViewer.GetCanContentScroll(list) && items.Count > 0 && list.ItemContainerGenerator.ContainerFromIndex(FirstRealized()) is FrameworkElement c) unit = c.ActualHeight + 2;
            marqueeStart.Y -= e.VerticalChange * unit;
        }

        int FirstRealized() { for (int i = 0; i < items.Count; i++) if (list.ItemContainerGenerator.ContainerFromIndex(i) != null) return i; return 0; }

        void OnMarqueeMove(object s, MouseEventArgs e)
        {
            if (!marqueeOn) return;
            if (e.LeftButton != MouseButtonState.Pressed) { EndMarquee(); return; }
            var p = e.GetPosition(list);
            e.Handled = true;
            var r = new Rect(marqueeStart, p);
            if (r.Width < 3 && r.Height < 3) return;
            marquee.Visibility = Visibility.Visible;
            Canvas.SetLeft(marquee, r.X); Canvas.SetTop(marquee, r.Y); marquee.Width = r.Width; marquee.Height = r.Height;
            // scroll when the box reaches the top or bottom
            if (listScroll != null) { if (p.Y < 12) listScroll.LineUp(); else if (p.Y > list.ActualHeight - 12) listScroll.LineDown(); }
            var want = new HashSet<FileItem>(marqueeBase);
            for (int i = 0; i < items.Count; i++)
            {
                if (!(list.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement c) || !c.IsVisible) continue;
                Rect b;
                try { b = c.TransformToAncestor(list).TransformBounds(new Rect(c.RenderSize)); } catch { continue; }
                if (b.IntersectsWith(r)) want.Add(items[i]);
            }
            foreach (var old in list.SelectedItems.Cast<FileItem>().Where(x => !want.Contains(x)).ToList()) list.SelectedItems.Remove(old);
            foreach (var n in want) if (!list.SelectedItems.Contains(n)) list.SelectedItems.Add(n);
        }

        Popup ghost;
        void ShowGhost(List<FileItem> sel)
        {
            var it = sel[0];
            var img = new Image { Source = it.Icon, Width = 44, Height = 44 };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var stack = new Grid { Width = 64, Height = 60 };
            if (sel.Count > 1)
                for (int i = Math.Min(2, sel.Count - 1); i >= 1; i--)
                    stack.Children.Add(new Border { Width = 50, Height = 50, CornerRadius = new CornerRadius(10), Background = Br(P.Card), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), RenderTransform = new RotateTransform(i * 6, 25, 25), Margin = new Thickness(i * 3, 0, 0, 0) });
            stack.Children.Add(new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(12), Background = Br(P.Card), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), Child = img });
            if (sel.Count > 1)
                stack.Children.Add(new Border { MinWidth = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Br(P.Accent), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(6, 0, 6, 0), Child = new TextBlock { Text = sel.Count.ToString(), Foreground = Br(P.OnAccent), FontSize = 11.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center } });
            var label = Txt(sel.Count == 1 ? it.Display ?? it.Name : $"{sel.Count} items", 12, P.Text, true); label.MaxWidth = 160; label.Margin = new Thickness(10, 0, 4, 0);
            var card = new Border { Background = Tint(P.Menu, 0xF0), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(6, 4, 12, 4), Effect = Shadow(P.Dark ? 0.5 : 0.2, 18), Child = Row(0, stack, label), Margin = new Thickness(4, 4, 16, 16), IsHitTestVisible = false };
            ghost = new Popup { AllowsTransparency = true, Placement = PlacementMode.AbsolutePoint, Child = card, IsHitTestVisible = false, Focusable = false };
            MoveGhost();
            ghost.IsOpen = true;
        }

        void MoveGhost()
        {
            if (ghost == null) return;
            Native.GetCursorPos(out var pt);
            var src = PresentationSource.FromVisual(this);
            double sx = src?.CompositionTarget?.TransformToDevice.M11 ?? 1, sy = src?.CompositionTarget?.TransformToDevice.M22 ?? 1;
            ghost.HorizontalOffset = pt.x / sx + 18; ghost.VerticalOffset = pt.y / sy + 14;
        }

        void HideGhost() { if (ghost != null) { ghost.IsOpen = false; ghost = null; } }

        void OnListMouseMove(object s, MouseEventArgs e)
        {
            if (marqueeOn || e.LeftButton != MouseButtonState.Pressed || dragItem == null) return;
            var p = e.GetPosition(list);
            if (Math.Abs(p.X - dragStart.X) < 6 && Math.Abs(p.Y - dragStart.Y) < 6) return;
            if (!list.SelectedItems.Contains(dragItem)) return;
            deferSingle = null;
            var sel = Selected;
            var paths = sel.Select(i => i.Path).ToArray();
            dragItem = null;
            var data = new DataObject(DataFormats.FileDrop, paths);
            ShowGhost(sel);
            try { DragDrop.DoDragDrop(list, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); } catch { }
            finally { HideGhost(); SetDropHover(null); }
        }

        ListBoxItem dropHover; readonly DispatcherTimer spring = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
        string springTarget;
        void SetDropHover(ListBoxItem c)
        {
            if (dropHover == c) return;
            if (dropHover != null) dropHover.Tag = null;
            dropHover = c;
            spring.Stop();
            if (c != null && c.DataContext is FileItem it && it.IsDir)
            {
                c.Tag = "drop";
                springTarget = it.Path;
                spring.Tick -= OnSpring; spring.Tick += OnSpring; spring.Start();   // hover a folder while dragging to open it
            }
        }
        void OnSpring(object s, EventArgs e) { spring.Stop(); var t = springTarget; dropHover = null; if (t != null && Directory.Exists(t)) Navigate(t, true); }

        void OnDragOver(object s, DragEventArgs e)
        {
            MoveGhost();
            var d = e.OriginalSource as DependencyObject;
            while (d != null && !(d is ListBoxItem)) d = d is Visual ? VisualTreeHelper.GetParent(d) : null;
            var c = d as ListBoxItem;
            SetDropHover(c != null && c.DataContext is FileItem fi && fi.IsDir && !list.SelectedItems.Contains(fi) ? c : null);
            var t = DropTarget(e); e.Effects = t == null ? DragDropEffects.None : Effect(e, t); e.Handled = true;
        }
        void OnDrop(object s, DragEventArgs e) { SetDropHover(null); var t = DropTarget(e); if (t != null) DoDrop(e, t); e.Handled = true; }

        async void DoDrop(DragEventArgs e, string target)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            var eff = Effect(e, target);
            if (eff == DragDropEffects.Link) { foreach (var f in files) MakeShortcut(f, target); return; }
            if (eff == DragDropEffects.None) return;
            bool move = eff == DragDropEffects.Move;
            if (await Transfer(files, target, move) && !string.Equals(target.TrimEnd('\\'), Here?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                Toast($"{(move ? "Moved" : "Copied")} {Count(files.Length)} to {NameOf(target)}", "Undo", UndoLast, move ? G.MoveTo : G.Copy);
        }
    }
}
