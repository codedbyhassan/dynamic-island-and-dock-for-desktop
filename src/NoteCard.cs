using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Island
{
    /// The look of one notification, in the island's style (black, rounded, white type), carrying
    /// everything a Windows notification can: app and site, time, sender picture, title and message,
    /// big and inline pictures, progress, reply box / choice list, buttons and the app's extra menu items.
    internal static class NoteCard
    {
        /// focus(true) is called when the user starts typing a reply (the window must accept keys), focus(false) when done.
        public static FrameworkElement Build(Toast t, Notifications notes, double width, bool banner, Action done, Action<bool> focus)
        {
            var root = new StackPanel { Width = width, Background = Brushes.Transparent, Cursor = Cursors.Hand };

            // big picture on top
            if (t.Hero != null) root.Children.Add(Picture(t.Hero, width, 168, new Thickness(0, 0, 0, 12)));

            // header: app · site, time, ⋯ and ✕
            var appIcon = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(4), ClipToBounds = true, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            if (t.AppIcon != null) appIcon.Child = new Image { Source = t.AppIcon, Stretch = Stretch.Uniform }; else appIcon.Child = UI.Icon(Glyph.Bell, UI.Grey, 12);
            var source = UI.Text(t.App + (string.IsNullOrWhiteSpace(t.Attribution) ? "" : "  ·  " + t.Attribution), 12, "#8E8E93", true);
            source.VerticalAlignment = VerticalAlignment.Center;
            var when = UI.Text(Ago(t.When), 12, "#8E8E93"); when.VerticalAlignment = VerticalAlignment.Center; when.Margin = new Thickness(8, 0, 0, 0);
            var more = Mini("M6 12h.01M12 12h.01M18 12h.01", "More options");
            var close = Mini(Glyph.Close, banner ? "Close" : "Clear");
            more.Opacity = close.Opacity = 0;
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8), LastChildFill = true };
            DockPanel.SetDock(appIcon, Dock.Left); DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(more, Dock.Right); DockPanel.SetDock(when, Dock.Right);
            head.Children.Add(appIcon); head.Children.Add(close); head.Children.Add(more); head.Children.Add(when); head.Children.Add(source);
            root.Children.Add(head);
            if (!string.IsNullOrWhiteSpace(t.Header) && t.Header != t.Title) { var hd = UI.Text(t.Header, 12, "#AEAEB2", true); hd.Margin = new Thickness(0, -4, 0, 6); root.Children.Add(hd); }

            // sender picture + text
            var title = UI.Text(t.Title ?? "", 15, UI.White, true);
            title.TextWrapping = TextWrapping.Wrap; title.TextTrimming = TextTrimming.CharacterEllipsis; title.MaxHeight = 42;
            var body = UI.Text(t.Body ?? "", 13.5, "#D1D1D6");
            body.TextWrapping = TextWrapping.Wrap; body.TextTrimming = TextTrimming.CharacterEllipsis; body.MaxHeight = banner ? 74 : 92; body.Margin = new Thickness(0, 2, 0, 0);
            body.Visibility = string.IsNullOrWhiteSpace(t.Body) ? Visibility.Collapsed : Visibility.Visible;
            var text = UI.Col(0, title, body); text.VerticalAlignment = VerticalAlignment.Center;
            var main = new DockPanel();
            if (t.Logo == null && t.AppIcon != null)
            {
                // no sender picture: the app's icon on a soft tile, like an app notification on a phone
                var tile = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(12), Background = UI.Br("#1C1C1E"), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top, Child = new Image { Source = t.AppIcon, Width = 28, Height = 28 } };
                DockPanel.SetDock(tile, Dock.Left); main.Children.Add(tile);
            }
            if (t.Logo != null)
            {
                var face = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(t.LogoCircle ? 23 : 12), ClipToBounds = true, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top, Background = UI.Br("#1C1C1E") };
                face.Child = new Image { Source = t.Logo, Stretch = Stretch.UniformToFill };
                face.Clip = new RectangleGeometry(new Rect(0, 0, 46, 46), t.LogoCircle ? 23 : 12, t.LogoCircle ? 23 : 12);
                DockPanel.SetDock(face, Dock.Left); main.Children.Add(face);
            }
            main.Children.Add(text);
            root.Children.Add(main);

            // inline picture
            if (t.Inline != null) root.Children.Add(Picture(t.Inline, width, 160, new Thickness(0, 10, 0, 0)));

            // progress
            if (t.Progress is var (ptitle, pval, ptext, pstatus))
            {
                var bar = new Grid { Height = 5, Margin = new Thickness(0, 6, 0, 4) };
                bar.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = UI.Br("#3A3A3C") });
                var fill = new Border { CornerRadius = new CornerRadius(2.5), Background = UI.Br(UI.Blue), HorizontalAlignment = HorizontalAlignment.Left, Width = pval < 0 ? width * 0.3 : width * Math.Max(0, Math.Min(1, pval)) };
                bar.Children.Add(fill);
                var labels = new Grid();
                var l = UI.Text(ptitle ?? "", 12, "#AEAEB2"); var r = UI.Text(ptext ?? (pval >= 0 ? Math.Round(pval * 100) + "%" : ""), 12, "#AEAEB2"); r.HorizontalAlignment = HorizontalAlignment.Right;
                labels.Children.Add(l); labels.Children.Add(r);
                var st = UI.Text(pstatus ?? "", 12, "#8E8E93");
                root.Children.Add(UI.Col(0, labels, bar, st)); ((FrameworkElement)root.Children[root.Children.Count - 1]).Margin = new Thickness(0, 10, 0, 0);
            }

            // inputs (reply box / choice) and buttons
            var values = new Dictionary<string, Func<string>>();
            var buttons = t.Actions.Where(a => !a.InMenu).ToList();
            foreach (var inp in t.Inputs)
            {
                if (inp.Type == "selection")
                {
                    var cb = new ComboBox { Margin = new Thickness(0, 10, 0, 0), Height = 32, FontFamily = UI.Font, FontSize = 13 };
                    foreach (var c in inp.Choices) cb.Items.Add(new ComboBoxItem { Content = c.content, Tag = c.id });
                    cb.SelectedIndex = Math.Max(0, inp.Choices.FindIndex(c => c.id == inp.Default));
                    cb.PreviewMouseDown += (s, e) => focus(true);
                    values[inp.Id] = () => (cb.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
                    root.Children.Add(cb);
                }
                else
                {
                    var send = buttons.FirstOrDefault(a => a.InputId == inp.Id);
                    var box = new TextBox
                    {
                        Background = Brushes.Transparent, Foreground = UI.Br(UI.White), CaretBrush = UI.Br(UI.White), BorderThickness = new Thickness(0),
                        FontFamily = UI.Font, FontSize = 13.5, VerticalContentAlignment = VerticalAlignment.Center, Text = inp.Default ?? "", Cursor = Cursors.IBeam
                    };
                    var hint = UI.Text(inp.Placeholder ?? "Reply", 13.5, "#8E8E93"); hint.IsHitTestVisible = false; hint.VerticalAlignment = VerticalAlignment.Center; hint.Margin = new Thickness(2, 0, 0, 0);
                    box.TextChanged += (s, e) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                    hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                    var field = new Grid { Children = { hint, box } };
                    var pill = new Border { CornerRadius = new CornerRadius(18), Background = UI.Br("#1C1C1E"), BorderBrush = UI.Br("#2C2C2E"), BorderThickness = new Thickness(1), Padding = new Thickness(14, 0, 4, 0), Height = 38, Margin = new Thickness(0, 10, 0, 0) };
                    var row = new DockPanel();
                    if (send != null)
                    {
                        var go = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = UI.Br(UI.Blue), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, ToolTip = UI.Tip(string.IsNullOrEmpty(send.Content) ? "Send" : send.Content) };
                        go.Child = send.Icon != null ? (UIElement)new Image { Source = send.Icon, Width = 16, Height = 16 } : UI.Icon("M5 12h14M13 6l6 6-6 6", UI.White, 15, 2.4);
                        go.MouseLeftButtonUp += (s, e) => { e.Handled = true; Fire(send); };
                        DockPanel.SetDock(go, Dock.Right); row.Children.Add(go);
                        buttons.Remove(send);
                        box.KeyDown += (s, e) => { if (e.Key == Key.Enter && box.Text.Length > 0) { e.Handled = true; Fire(send); } };
                    }
                    row.Children.Add(field); pill.Child = row;
                    box.PreviewMouseDown += (s, e) => { focus(true); box.Focus(); };
                    box.KeyDown += (s, e) => { if (e.Key == Key.Escape) { focus(false); } };
                    values[inp.Id] = () => box.Text;
                    root.Children.Add(pill);
                }
            }
            if (buttons.Count > 0)
            {
                var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
                for (int i = 0; i < buttons.Count; i++)
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition());
                    var a = buttons[i];
                    string bg = a.Style == "Success" ? "#30D158" : a.Style == "Critical" ? "#FF453A" : "#2C2C2E";
                    var b = new Border { Height = 34, CornerRadius = new CornerRadius(17), Background = UI.Br(bg), Margin = new Thickness(i == 0 ? 0 : 4, 0, i == buttons.Count - 1 ? 0 : 4, 0), Cursor = Cursors.Hand, ToolTip = UI.Tip(a.Content) };
                    var label = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    if (a.Icon != null) label.Children.Add(new Image { Source = a.Icon, Width = 16, Height = 16, Margin = new Thickness(0, 0, string.IsNullOrEmpty(a.Content) ? 0 : 6, 0) });
                    var lt = UI.Text(a.Content, 13, UI.White, true); lt.TextTrimming = TextTrimming.CharacterEllipsis; label.Children.Add(lt);
                    b.Child = label;
                    b.MouseEnter += (s, e) => b.Opacity = 0.82; b.MouseLeave += (s, e) => b.Opacity = 1;
                    b.MouseLeftButtonUp += (s, e) => { e.Handled = true; Fire(a); };
                    Grid.SetColumn(b, i); grid.Children.Add(b);
                }
                root.Children.Add(grid);
            }

            void Fire(ToastAction a)
            {
                var data = values.ToDictionary(kv => kv.Key, kv => kv.Value());
                focus(false);
                notes.Press(t, a, data);
                done();
            }

            // ⋯ menu: the app's own extra items, then ours
            var menu = new ContextMenu();
            foreach (var a in t.Actions.Where(a => a.InMenu)) { var mi = new MenuItem { Header = a.Content }; var act = a; mi.Click += (s, e) => Fire(act); menu.Items.Add(mi); }
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var mute = new MenuItem { Header = "Don't pop up " + t.App + " in the island" }; mute.Click += (s, e) => { notes.Mute(t); done(); };
            var clear = new MenuItem { Header = "Clear this notification" }; clear.Click += (s, e) => { notes.Dismiss(t); done(); };
            menu.Items.Add(mute); menu.Items.Add(clear);
            more.MouseLeftButtonUp += (s, e) => { e.Handled = true; menu.PlacementTarget = more; menu.IsOpen = true; };
            close.MouseLeftButtonUp += (s, e) => { e.Handled = true; focus(false); if (!banner) notes.Dismiss(t); done(); };

            // hover shows ⋯ / ✕ ; clicking the card opens what it is about
            root.MouseEnter += (s, e) => { more.Opacity = close.Opacity = 1; };
            root.MouseLeave += (s, e) => { if (!menu.IsOpen) more.Opacity = close.Opacity = 0; };
            root.MouseLeftButtonUp += (s, e) => { if (e.Handled || e.OriginalSource is TextBox) return; e.Handled = true; focus(false); notes.Open(t); done(); };
            return root;
        }

        static Border Mini(string icon, string tip)
        {
            var b = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = UI.Br("#2C2C2E"), Margin = new Thickness(6, 0, 0, 0), Cursor = Cursors.Hand, Child = UI.Icon(icon, "#D1D1D6", 10, 2.6), ToolTip = UI.Tip(tip), VerticalAlignment = VerticalAlignment.Center };
            b.MouseEnter += (s, e) => b.Background = UI.Br("#3A3A3C");
            b.MouseLeave += (s, e) => b.Background = UI.Br("#2C2C2E");
            return b;
        }

        static FrameworkElement Picture(ImageSource src, double width, double maxH, Thickness margin)
        {
            double h = maxH;
            if (src is System.Windows.Media.Imaging.BitmapSource bs && bs.PixelWidth > 0) h = Math.Min(maxH, width * bs.PixelHeight / bs.PixelWidth);
            var g = new Border { Height = h, Margin = margin, Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill }, CornerRadius = new CornerRadius(14) };
            return g;
        }

        public static string Ago(DateTime when)
        {
            var d = DateTime.Now - when;
            if (d.TotalSeconds < 60) return "now";
            if (d.TotalMinutes < 60) return (int)d.TotalMinutes + "m ago";
            if (when.Date == DateTime.Today) return UI.Clock(when);
            if (when.Date == DateTime.Today.AddDays(-1)) return "Yesterday";
            return when.ToString("ddd d MMM");
        }
    }
}
