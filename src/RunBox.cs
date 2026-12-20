using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace Island
{
    /// Our Run box (Win+R), in the island's style: type a program, folder, document or web address.
    /// Suggestions come from what you ran before, the apps Windows knows by name and folder paths.
    /// Enter runs it, Ctrl+Shift+Enter runs it as administrator, Esc or clicking away closes it.
    internal sealed class RunBox : Window
    {
        static RunBox current;
        public static void Toggle()
        {
            if (current != null && current.IsVisible) { current.Close(); return; }
            current = new RunBox(); current.Show(); current.Activate();
        }

        readonly TextBox box;
        readonly StackPanel list = new StackPanel();
        readonly Border listCard;
        readonly TextBlock note;
        List<string> shown = new List<string>();
        int sel = -1;
        bool closing;

        static string HistoryFile => Path.Combine(Settings.Folder, "run-history.txt");

        RunBox()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            Topmost = true; ShowInTaskbar = false; Width = 560; SizeToContent = SizeToContent.Height; Title = "Run";
            FontFamily = UI.Font;
            var wa = SystemParameters.WorkArea;
            Left = wa.Left + (wa.Width - Width) / 2; Top = wa.Top + wa.Height * 0.26;

            var icon = UI.Icon("M4 17l6-6-6-6M12 19h8", UI.Orange, 20, 2.2);
            icon.Margin = new Thickness(0, 0, 12, 0);
            box = new TextBox
            {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = UI.Br(UI.White), CaretBrush = UI.Br(UI.Orange),
                SelectionBrush = UI.Br(UI.Orange), FontSize = 19, FontFamily = UI.Font, VerticalContentAlignment = VerticalAlignment.Center
            };
            var hint = UI.Text("Type a program, folder, document or web address", 19, "#6E6E73");
            hint.IsHitTestVisible = false; hint.VerticalAlignment = VerticalAlignment.Center;
            var field = new Grid(); field.Children.Add(hint); field.Children.Add(box);
            box.TextChanged += (s, e) => { hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Update(); };
            var row = new DockPanel { Height = 40 };
            DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon); row.Children.Add(field);

            note = UI.Text("Enter to run  ·  Ctrl+Shift+Enter as administrator  ·  Esc to close", 11.5, UI.Grey);
            note.Margin = new Thickness(2, 10, 0, 0);
            listCard = new Border { Margin = new Thickness(-8, 10, -8, 0), Child = list, Visibility = Visibility.Collapsed };

            var stack = new StackPanel(); stack.Children.Add(row); stack.Children.Add(listCard); stack.Children.Add(note);
            var card = new Border
            {
                Background = UI.Br("#F21C1C1E"), BorderBrush = UI.Br("#3A3A3C"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(22),
                Padding = new Thickness(20, 14, 20, 14), Child = stack, Margin = new Thickness(24),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 8, Opacity = 0.5, Color = Colors.Black }
            };
            Content = card;

            PreviewKeyDown += OnKey;
            Deactivated += (s, e) => { if (!closing) Close(); };
            Closing += (s, e) => closing = true;
            Loaded += (s, e) =>
            {
                var last = History().FirstOrDefault();
                if (last != null) { box.Text = last; box.SelectAll(); }
                box.Focus(); Keyboard.Focus(box);
                card.Opacity = 0; card.RenderTransform = new TranslateTransform(0, 8);
                card.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
                ((TranslateTransform)card.RenderTransform).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase() });
            };
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Down && shown.Count > 0) { sel = Math.Min(shown.Count - 1, sel + 1); Paint(); e.Handled = true; }
            else if (e.Key == Key.Up && shown.Count > 0) { sel = Math.Max(-1, sel - 1); Paint(); e.Handled = true; }
            else if (e.Key == Key.Tab && shown.Count > 0) { Pick(shown[Math.Max(0, sel)]); e.Handled = true; }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                var text = sel >= 0 && sel < shown.Count ? shown[sel] : box.Text;
                bool admin = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift);
                Run(text, admin);
            }
        }

        void Pick(string t) { box.Text = t; box.CaretIndex = t.Length; }

        void Run(string text, bool admin)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return;
            string file = text, args = "";
            var expanded = Environment.ExpandEnvironmentVariables(text.Trim('"'));
            if (!File.Exists(expanded) && !Directory.Exists(expanded))
            {
                // "notepad C:\notes.txt", "\"C:\Program Files\x.exe\" -flag"
                if (text.StartsWith("\"")) { int q = text.IndexOf('"', 1); if (q > 0) { file = text.Substring(1, q - 1); args = text.Substring(q + 1).Trim(); } }
                else { int sp = text.IndexOf(' '); if (sp > 0 && !text.Contains("://")) { file = text.Substring(0, sp); args = text.Substring(sp + 1); } }
            }
            else file = expanded;
            // a folder path opens in our Files window when that's on
            if (Directory.Exists(file) && args.Length == 0 && Settings.Current?.FilesReplaceExplorer == true) { Remember(text); Close(); FilesWindow.Open(file); return; }
            try
            {
                var psi = new ProcessStartInfo(Environment.ExpandEnvironmentVariables(file), args) { UseShellExecute = true };
                if (admin) psi.Verb = "runas";
                Process.Start(psi);
                Remember(text); Close();
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { }   // the admin prompt was cancelled
            catch
            {
                note.Text = $"Windows can't find \"{text}\". Check the name and try again.";
                note.Foreground = UI.Br(UI.Red);
            }
        }

        // ---------- history and suggestions ----------
        static List<string> History()
        {
            var list = new List<string>();
            try { if (File.Exists(HistoryFile)) list.AddRange(File.ReadAllLines(HistoryFile).Where(l => l.Trim().Length > 0)); } catch { }
            // what was typed into Windows' own Run box before
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU");
                var order = k?.GetValue("MRUList") as string ?? "";
                foreach (var c in order) if (k.GetValue(c.ToString()) is string v) list.Add(v.EndsWith("\\1") ? v.Substring(0, v.Length - 2) : v);
            }
            catch { }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).Take(30).ToList();
        }

        static void Remember(string t)
        {
            try
            {
                var list = new List<string> { t };
                if (File.Exists(HistoryFile)) list.AddRange(File.ReadAllLines(HistoryFile));
                File.WriteAllLines(HistoryFile, list.Where(l => l.Trim().Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(30));
            }
            catch { }
        }

        static List<string> appNames;
        static IEnumerable<string> AppNames()
        {
            if (appNames != null) return appNames;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "cmd", "powershell", "notepad", "regedit", "control", "msconfig", "taskmgr", "calc", "mspaint", "explorer", "services.msc", "devmgmt.msc", "diskmgmt.msc", "compmgmt.msc", "eventvwr.msc", "appwiz.cpl", "ncpa.cpl", "sysdm.cpl", "powercfg.cpl", "mmsys.cpl", "winver", "dxdiag", "cleanmgr", "msinfo32", "resmon", "perfmon", "osk", "snippingtool", "wt", "ms-settings:" };
            foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
                try
                {
                    using var k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths");
                    if (k != null) foreach (var n in k.GetSubKeyNames()) names.Add(n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n.Substring(0, n.Length - 4) : n);
                }
                catch { }
            return appNames = names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        void Update()
        {
            var t = box.Text.Trim();
            var found = new List<string>();
            if (t.Length > 0)
            {
                found.AddRange(History().Where(h => h.StartsWith(t, StringComparison.OrdinalIgnoreCase) && !h.Equals(t, StringComparison.OrdinalIgnoreCase)));
                var ex = Environment.ExpandEnvironmentVariables(t.Trim('"'));
                if (ex.Contains('\\') || (ex.Length >= 2 && ex[1] == ':'))
                    try
                    {
                        string dir = ex.EndsWith("\\") ? ex : Path.GetDirectoryName(ex), part = ex.EndsWith("\\") ? "" : Path.GetFileName(ex);
                        if (dir == null && ex.Length == 2) { dir = ex + "\\"; part = ""; }
                        if (dir != null && Directory.Exists(dir))
                            found.AddRange(new DirectoryInfo(dir).EnumerateFileSystemInfos(part + "*", new EnumerationOptions { IgnoreInaccessible = true })
                                .Where(f => (f.Attributes & FileAttributes.Hidden) == 0).Take(8).Select(f => f.FullName + (f is DirectoryInfo ? "\\" : "")));
                    }
                    catch { }
                else found.AddRange(AppNames().Where(n => n.StartsWith(t, StringComparison.OrdinalIgnoreCase) && !n.Equals(t, StringComparison.OrdinalIgnoreCase)));
            }
            shown = found.Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList();
            sel = -1;
            list.Children.Clear();
            foreach (var item in shown)
            {
                var it = item;
                var label = UI.Text(it, 14, UI.White); label.TextTrimming = TextTrimming.CharacterEllipsis;
                var r = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 7, 12, 7), Child = label, Cursor = Cursors.Hand, Background = Brushes.Transparent };
                r.MouseEnter += (s, e) => { sel = shown.IndexOf(it); Paint(); };
                r.MouseLeftButtonUp += (s, e) => { Pick(it); if (!it.EndsWith("\\")) Run(it, false); };
                list.Children.Add(r);
            }
            listCard.Visibility = shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            note.Text = "Enter to run  ·  Ctrl+Shift+Enter as administrator  ·  Esc to close"; note.Foreground = UI.Br(UI.Grey);
        }

        void Paint()
        {
            for (int i = 0; i < list.Children.Count; i++) ((Border)list.Children[i]).Background = i == sel ? UI.Br("#3A3A3C") : Brushes.Transparent;
        }
    }
}

namespace Island
{
    /// Our Win+X menu (the "power user" menu), in the island's style, opening above the dock's left end.
    internal sealed class QuickLinkMenu : Window
    {
        static QuickLinkMenu current;
        public static void Toggle()
        {
            if (current != null && current.IsVisible) { current.Close(); return; }
            current = new QuickLinkMenu(); current.Show(); current.Activate();
        }

        bool closing;
        readonly List<Border> rows = new List<Border>();
        readonly List<Action> acts = new List<Action>();
        int sel = -1;

        static void Start(string file, string args = "", bool admin = false)
        {
            try { var p = new ProcessStartInfo(file, args) { UseShellExecute = true }; if (admin) p.Verb = "runas"; Process.Start(p); } catch { }
        }

        QuickLinkMenu()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            Topmost = true; ShowInTaskbar = false; Width = 300; SizeToContent = SizeToContent.Height; Title = "Quick links"; FontFamily = UI.Font;
            var items = new List<(string, Action)>
            {
                ("Installed apps", () => Start("ms-settings:appsfeatures")),
                ("Power options", () => Start("ms-settings:powersleep")),
                ("Event Viewer", () => Start("eventvwr.msc")),
                ("System", () => Start("ms-settings:about")),
                ("Device Manager", () => Start("devmgmt.msc")),
                ("Network connections", () => Start("ms-settings:network")),
                ("Disk Management", () => Start("diskmgmt.msc")),
                ("Computer Management", () => Start("compmgmt.msc")),
                ("Terminal", () => Start("wt.exe")),
                ("Terminal (Admin)", () => Start("wt.exe", "", true)),
                (null, null),
                ("Task Manager", () => Start("taskmgr.exe")),
                ("Settings", () => Start("ms-settings:")),
                ("Files", () => FilesWindow.Open("home")),
                ("Run", RunBox.Toggle),
                (null, null),
                ("Sleep", QuickSettings.Sleep),
                ("Sign out", QuickSettings.SignOut),
                ("Restart", QuickSettings.Restart),
                ("Shut down", QuickSettings.ShutDown),
            };
            var stack = new StackPanel();
            foreach (var entry in items)
            {
                if (entry.Item1 == null) { stack.Children.Add(new Border { Height = 1, Background = UI.Br("#3A3A3C"), Margin = new Thickness(10, 5, 10, 5) }); continue; }
                var (label, act) = entry;
                bool power = label == "Restart" || label == "Shut down" || label == "Sign out";
                var r = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(12, 7, 12, 7), Cursor = Cursors.Hand, Background = Brushes.Transparent, Child = UI.Text(label, 13.5, UI.White) };
                int index = rows.Count;
                r.MouseEnter += (s, e) => { sel = index; Paint(); };
                r.MouseLeftButtonUp += (s, e) => Do(index);
                rows.Add(r); acts.Add(power ? Confirm(r, label, act) : act);
                stack.Children.Add(r);
            }
            var card = new Border
            {
                Background = UI.Br("#F21C1C1E"), BorderBrush = UI.Br("#3A3A3C"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18),
                Padding = new Thickness(6), Child = stack, Margin = new Thickness(20),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.5, Color = Colors.Black }
            };
            Content = card;
            var wa = SystemParameters.WorkArea;
            Loaded += (s, e) => { Left = wa.Left + 4; Top = wa.Bottom - ActualHeight - 90; card.Opacity = 0; card.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(130))); };
            Deactivated += (s, e) => { if (!closing) Close(); };
            Closing += (s, e) => closing = true;
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
                else if (e.Key == Key.Down) { sel = (sel + 1) % rows.Count; Paint(); e.Handled = true; }
                else if (e.Key == Key.Up) { sel = sel <= 0 ? rows.Count - 1 : sel - 1; Paint(); e.Handled = true; }
                else if (e.Key == Key.Enter && sel >= 0) { Do(sel); e.Handled = true; }
            };
        }

        /// Restart, shut down and sign out ask once more: the row turns red, a second click does it.
        Action Confirm(Border r, string label, Action act)
        {
            DateTime armed = DateTime.MinValue;
            return () =>
            {
                if ((DateTime.Now - armed).TotalSeconds < 4) { act(); Close(); return; }
                armed = DateTime.Now;
                ((TextBlock)r.Child).Text = label + " — click again"; ((TextBlock)r.Child).Foreground = UI.Br(UI.Red);
            };
        }

        void Do(int i)
        {
            if (IsPowerRow(i)) { acts[i](); return; }   // asks for a second click first
            Close(); acts[i]();
        }

        bool IsPowerRow(int i) { var t = ((TextBlock)rows[i].Child).Text; return t.StartsWith("Restart") || t.StartsWith("Shut down") || t.StartsWith("Sign out"); }

        void Paint() { for (int i = 0; i < rows.Count; i++) rows[i].Background = i == sel ? UI.Br("#3A3A3C") : Brushes.Transparent; }
    }
}
