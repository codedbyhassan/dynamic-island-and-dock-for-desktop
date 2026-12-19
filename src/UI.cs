using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Island
{
    /// Colours, text and icon helpers shared by every window (matches the design concept).
    internal static class UI
    {
        public const string White = "#F5F5F7", Grey = "#A1A1A6", Card = "#1C1C1E", Track = "#2C2C2E";
        public const string Purple = "#BF5AF2", Orange = "#FF9F0A", Cyan = "#64D2FF", Green = "#30D158", Yellow = "#FFD60A", Red = "#FF453A", Blue = "#0A84FF";

        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Display, Segoe UI");
        static readonly Dictionary<string, SolidColorBrush> cache = new Dictionary<string, SolidColorBrush>();

        public static SolidColorBrush Br(string hex)
        {
            if (cache.TryGetValue(hex, out var b)) return b;
            b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            cache[hex] = b;
            return b;
        }

        public static TextBlock Text(string s, double size, string color = White, bool bold = false)
        {
            return new TextBlock
            {
                Text = s, FontSize = size, Foreground = Br(color), FontFamily = Font,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        public static Viewbox Icon(string data, string color, double size, double stroke = 2, bool fill = false)
        {
            var p = new Path { Data = Geometry.Parse(data) };
            if (fill) p.Fill = Br(color);
            else
            {
                p.Stroke = Br(color); p.StrokeThickness = stroke;
                p.StrokeStartLineCap = PenLineCap.Round; p.StrokeEndLineCap = PenLineCap.Round; p.StrokeLineJoin = PenLineJoin.Round;
            }
            var c = new Canvas { Width = 24, Height = 24 };
            c.Children.Add(p);
            return new Viewbox { Width = size, Height = size, Child = c, Stretch = Stretch.Uniform };
        }

        /// Rounded square with an icon inside (activity badges, app tiles).
        public static Border Badge(string data, string bg, string fg, double size, double radius, double iconSize, bool fill = false)
        {
            return new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = Br(bg),
                Child = Icon(data, fg, iconSize, 2.4, fill), VerticalAlignment = VerticalAlignment.Center
            };
        }

        /// A round button with an icon; click runs the action.
        public static Border RoundButton(string data, string bg, string fg, double size, Action click, string tip, bool fill = false, double iconSize = 0)
        {
            var b = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Br(bg),
                Child = Icon(data, fg, iconSize > 0 ? iconSize : size * 0.42, 2.4, fill), Cursor = Cursors.Hand, ToolTip = Tip(tip)
            };
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            b.MouseEnter += (s, e) => b.Opacity = 0.85;
            b.MouseLeave += (s, e) => b.Opacity = 1;
            return b;
        }

        public static ToolTip Tip(string s)
        {
            return new ToolTip
            {
                Content = s, Background = Br("#E6202024"), Foreground = Br(White), BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 5, 10, 5), FontFamily = Font, FontSize = 12, HasDropShadow = false
            };
        }

        public static Border CardBox(UIElement child, Thickness pad)
        {
            return new Border
            {
                Background = Br("#EB1C1C20"), BorderBrush = Br("#14FFFFFF"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(24), Padding = pad, Child = child
            };
        }

        public static StackPanel Row(double gap, params UIElement[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] is FrameworkElement fe && i > 0) fe.Margin = new Thickness(gap, fe.Margin.Top, fe.Margin.Right, fe.Margin.Bottom);
                sp.Children.Add(items[i]);
            }
            return sp;
        }

        public static StackPanel Col(double gap, params UIElement[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Vertical };
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] is FrameworkElement fe && i > 0) fe.Margin = new Thickness(fe.Margin.Left, gap, fe.Margin.Right, fe.Margin.Bottom);
                sp.Children.Add(items[i]);
            }
            return sp;
        }

        /// 12-hour clock with AM/PM everywhere, e.g. "6:43 PM".
        public static string Clock(DateTime t) => t.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture);

        /// iOS-style battery: an outline that fills to the charge level (green while charging, red when low).
        public static Grid Battery(int percent, bool charging, bool onAc, double width = 30)
        {
            double h = width * 0.5, f = Math.Max(0, Math.Min(100, percent)) / 100.0;
            string color = charging || (onAc && percent >= 99) ? Green : percent <= 20 ? Red : White;
            var g = new Grid { Width = width + 3, Height = h, VerticalAlignment = VerticalAlignment.Center };
            var shell = new Border { Width = width, Height = h, CornerRadius = new CornerRadius(h * 0.3), BorderBrush = Br("#8CFFFFFF"), BorderThickness = new Thickness(1.3), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(2) };
            var level = new Border { CornerRadius = new CornerRadius(h * 0.18), Background = Br(color), HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(2.5, (width - 6.6) * f) };
            shell.Child = level;
            var nub = new Border { Width = 2.2, Height = h * 0.38, CornerRadius = new CornerRadius(0, 1.2, 1.2, 0), Background = Br("#8CFFFFFF"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            g.Children.Add(shell); g.Children.Add(nub);
            if (charging)
            {
                var bolt = Icon(Glyph.Bolt, "#FFFFFF", h * 0.95, 2, true);
                bolt.HorizontalAlignment = HorizontalAlignment.Left; bolt.Margin = new Thickness((width - h * 0.95) / 2, 0, 0, 0);
                bolt.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 2, ShadowDepth = 0, Opacity = 0.9, Color = Colors.Black };
                g.Children.Add(bolt);
            }
            return g;
        }
    }

    internal static class Glyph
    {
        public const string Music = "M9 18V5l11-2v13M9 18a3 3 0 1 1-6 0 3 3 0 0 1 6 0zM20 16a3 3 0 1 1-6 0 3 3 0 0 1 6 0z";
        public const string Timer = "M12 8v5l3 2M9 2h6M12 22a8 8 0 1 0 0-16 8 8 0 0 0 0 16z";
        public const string Bolt = "M13 2L4 14h7l-1 8 9-12h-7z";
        public const string Pulse = "M3 12h4l3-8 4 16 3-8h4";
        public const string Battery = "M3 8h15v8H3zM21 11v2";
        public const string Download = "M12 4v11M7 10l5 5 5-5M5 20h14";
        public const string Play = "M7 5v14l12-7z";
        public const string Pause = "M6 5h4v14H6zM14 5h4v14h-4z";
        public const string Prev = "M6 5h2v14H6zM20 5v14L9 12z";
        public const string Next = "M16 5h2v14h-2zM4 5v14l11-7z";
        public const string Close = "M6 6l12 12M18 6L6 18";
        public const string Up = "M6 15l6-6 6 6";
        public const string Reset = "M4 12a8 8 0 1 0 3-6.2M4 4v4h4";
        public const string Wifi = "M2 9a15 15 0 0 1 20 0M5 12.5a10 10 0 0 1 14 0M8.5 16a5 5 0 0 1 7 0M12 19.5h.01";
        public const string Bluetooth = "M7 7l10 10-5 5V2l5 5L7 17";
        public const string Moon = "M21 13A9 9 0 1 1 11 3a7 7 0 0 0 10 10z";
        public const string Speaker = "M4 9h4l5-4v14l-5-4H4zM17 9a4 4 0 0 1 0 6";
        public const string Mute = "M4 9h4l5-4v14l-5-4H4zM17 9l4 6M21 9l-4 6";
        public const string Sun = "M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8zM12 2v2M12 20v2M2 12h2M20 12h2M5 5l1.5 1.5M17.5 17.5L19 19M5 19l1.5-1.5M17.5 6.5L19 5";
        public const string Snip = "M6 3a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM6 15a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM8.5 7.5L20 18M8.5 16.5L20 6";
        public const string Gear = "M4 7h10M18 7h2M4 17h4M12 17h8M16 5v4M10 15v4";
        public const string Lock = "M6 11h12v10H6zM8 11V7a4 4 0 0 1 8 0v4";
        public const string Chart = "M4 20V10M10 20V4M16 20v-7M22 20H2";
        public const string Windows = "M3 3h8v8H3zM13 3h8v8h-8zM3 13h8v8H3zM13 13h8v8h-8z";
        public const string Back10 = "M3 12a9 9 0 1 0 2.64-6.36L3 8M3 3v5h5";
        public const string Fwd10 = "M21 12a9 9 0 1 1-2.64-6.36L21 8M21 3v5h-5";
        public const string Open = "M14 4h6v6M10 14L20 4M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5";
        public const string Ethernet = "M4 7h16v10H4zM8 17v3M12 17v3M16 17v3M9 7V4h6v3";
        public const string Bell = "M18 8a6 6 0 1 0-12 0c0 7-3 9-3 9h18s-3-2-3-9M13.7 21a2 2 0 0 1-3.4 0";
        public const string Chevron = "M9 6l6 6-6 6";
        public const string Mic = "M12 3a3 3 0 0 0-3 3v6a3 3 0 0 0 6 0V6a3 3 0 0 0-3-3zM5 11a7 7 0 0 0 14 0M12 18v3";
        public const string Camera = "M3 7h12v10H3zM15 10l6-3v10l-6-3z";
    }

    /// Network status icons drawn like iOS: Wi-Fi arcs that fill with signal strength,
    /// greyed with a slash when not connected, or an Ethernet plug.
    internal static class NetIcon
    {
        static readonly string[] Arcs = { "M8.6 15.6a4.8 4.8 0 0 1 6.8 0", "M5.4 12.4a9.3 9.3 0 0 1 13.2 0", "M2.2 9.2a13.8 13.8 0 0 1 19.6 0" };

        /// bars: 0-3 arcs lit. connected false draws the "no connection" look.
        public static Viewbox Wifi(int bars, bool connected, string color, double size)
        {
            var c = new Canvas { Width = 24, Height = 24 };
            double dim = 0.28;
            var dot = new Ellipse { Width = 3.4, Height = 3.4, Fill = UI.Br(color), Opacity = connected ? 1 : dim };
            Canvas.SetLeft(dot, 10.3); Canvas.SetTop(dot, 17.6); c.Children.Add(dot);
            for (int i = 0; i < Arcs.Length; i++)
            {
                var p = new Path { Data = Geometry.Parse(Arcs[i]), Stroke = UI.Br(color), StrokeThickness = 2.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                p.Opacity = connected && i < bars ? 1 : dim;
                c.Children.Add(p);
            }
            if (!connected)
            {
                // a crisp slash with a dark outline so it reads on top of the arcs
                c.Children.Add(new Path { Data = Geometry.Parse("M4 4l16 16"), Stroke = UI.Br("#000000"), StrokeThickness = 4.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Opacity = 0.55 });
                c.Children.Add(new Path { Data = Geometry.Parse("M4 4l16 16"), Stroke = UI.Br(color), StrokeThickness = 2.1, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            }
            return new Viewbox { Width = size, Height = size, Child = c };
        }

        public static Viewbox Ethernet(string color, double size) => UI.Icon(Glyph.Ethernet, color, size, 2.1);
    }

    /// Draggable playback position bar with elapsed / remaining times.
    internal class SeekBar : Grid
    {
        readonly Border track, fill, knob; readonly TextBlock left, right;
        readonly Grid bar;
        double value; bool enabled = true;
        public bool Dragging { get; private set; }
        public event Action<double> Seek;

        public SeekBar()
        {
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(16) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            bar = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
            track = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Background = UI.Br("#3A3A3C"), VerticalAlignment = VerticalAlignment.Center };
            fill = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Background = UI.Br(UI.White), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            knob = new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(6.5), Background = UI.Br(UI.White), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
            bar.Children.Add(track); bar.Children.Add(fill); bar.Children.Add(knob);
            Children.Add(bar);
            left = UI.Text("", 11, UI.Grey); right = UI.Text("", 11, UI.Grey);
            right.HorizontalAlignment = HorizontalAlignment.Right;
            var times = new Grid { Margin = new Thickness(0, 2, 0, 0) }; times.Children.Add(left); times.Children.Add(right);
            SetRow(times, 1); Children.Add(times);

            bar.MouseEnter += (s, e) => { if (enabled) { knob.Opacity = 1; track.Height = fill.Height = 7; } };
            bar.MouseLeave += (s, e) => { if (!Dragging) { knob.Opacity = 0; track.Height = fill.Height = 5; } };
            bar.MouseLeftButtonDown += (s, e) => { if (!enabled) return; e.Handled = true; Dragging = true; bar.CaptureMouse(); Set(e.GetPosition(bar).X); };
            bar.MouseMove += (s, e) => { if (Dragging) Set(e.GetPosition(bar).X); };
            bar.MouseLeftButtonUp += (s, e) =>
            {
                if (!Dragging) return; e.Handled = true;
                Dragging = false; bar.ReleaseMouseCapture();
                if (!bar.IsMouseOver) { knob.Opacity = 0; track.Height = fill.Height = 5; }
                Seek?.Invoke(value);
            };
            bar.SizeChanged += (s, e) => Draw();
        }

        void Set(double x) { value = Math.Max(0, Math.Min(1, x / Math.Max(1, bar.ActualWidth))); Draw(); if (total > 0) ShowTimes(value * total, total); }

        double total;
        /// Update from the player (ignored while the user is dragging).
        public void Update(double pos, double dur, bool canSeek)
        {
            enabled = canSeek; bar.Cursor = canSeek ? Cursors.Hand : Cursors.Arrow;
            total = dur;
            if (Dragging) return;
            value = dur > 0 ? Math.Max(0, Math.Min(1, pos / dur)) : 0;
            Draw();
            if (dur > 0) ShowTimes(pos, dur); else { left.Text = ""; right.Text = ""; }
        }

        void ShowTimes(double pos, double dur) { left.Text = Fmt(pos); right.Text = "-" + Fmt(dur - pos); }
        void Draw()
        {
            double w = bar.ActualWidth;
            fill.Width = Math.Max(0, w * value);
            knob.Margin = new Thickness(Math.Max(0, Math.Min(w - 13, w * value - 6.5)), 0, 0, 0);
        }
        public static string Fmt(double s) { int sec = Math.Max(0, (int)s); return sec >= 3600 ? $"{sec / 3600}:{sec % 3600 / 60:00}:{sec % 60:00}" : $"{sec / 60}:{sec % 60:00}"; }
    }

    /// Circular progress ring (CPU, RAM, timer).
    internal class Ring : Grid
    {
        readonly Path arc;
        readonly double size, thick;
        public readonly TextBlock Label;

        public Ring(double size, double thickness, string color, string track, double fontSize)
        {
            this.size = size; thick = thickness;
            Width = size; Height = size;
            Children.Add(new Ellipse { Stroke = UI.Br(track), StrokeThickness = thickness });
            arc = new Path { Stroke = UI.Br(color), StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            Children.Add(arc);
            Label = UI.Text("", fontSize, UI.White, true);
            Label.HorizontalAlignment = HorizontalAlignment.Center;
            Children.Add(Label);
        }

        public void SetFraction(double f)
        {
            f = Math.Max(0, Math.Min(0.9999, f));
            double r = (size - thick) / 2, c = size / 2;
            double a = f * 2 * Math.PI;
            var start = new Point(c, c - r);
            var end = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
            var fig = new PathFigure { StartPoint = start, IsClosed = false };
            fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, f > 0.5, SweepDirection.Clockwise, true));
            var g = new PathGeometry();
            g.Figures.Add(fig);
            arc.Data = f < 0.002 ? null : g;
        }
    }

    /// A slim slider (the mini player's volume): thin track, knob appears on hover.
    internal class ThinSlider : Grid
    {
        readonly Border track, fill, knob;
        double value;
        public bool Dragging { get; private set; }
        public event Action<double> Changed;

        public ThinSlider()
        {
            Height = 20; Background = Brushes.Transparent; Cursor = Cursors.Hand;
            track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = UI.Br("#3A3A3C"), VerticalAlignment = VerticalAlignment.Center };
            fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = UI.Br("#E5E5EA"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            knob = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = UI.Br(UI.White), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
            Children.Add(track); Children.Add(fill); Children.Add(knob);
            MouseEnter += (s, e) => { knob.Opacity = 1; track.Height = fill.Height = 6; };
            MouseLeave += (s, e) => { if (!Dragging) { knob.Opacity = 0; track.Height = fill.Height = 4; } };
            MouseLeftButtonDown += (s, e) => { e.Handled = true; Dragging = true; CaptureMouse(); Set(e.GetPosition(this).X); };
            MouseMove += (s, e) => { if (Dragging) Set(e.GetPosition(this).X); };
            MouseLeftButtonUp += (s, e) => { if (!Dragging) return; e.Handled = true; Dragging = false; ReleaseMouseCapture(); if (!IsMouseOver) { knob.Opacity = 0; track.Height = fill.Height = 4; } };
            MouseWheel += (s, e) => { Value = value + (e.Delta > 0 ? 0.05 : -0.05); Changed?.Invoke(value); };
            SizeChanged += (s, e) => Draw();
        }

        void Set(double x) { Value = x / Math.Max(1, ActualWidth); Changed?.Invoke(value); }
        public double Value { get => value; set { this.value = Math.Max(0, Math.Min(1, value)); Draw(); } }
        void Draw()
        {
            double w = ActualWidth;
            fill.Width = Math.Max(0, w * value);
            knob.Margin = new Thickness(Math.Max(0, Math.Min(w - 12, w * value - 6)), 0, 0, 0);
        }
    }

    /// iOS-style pill slider (volume, brightness).
    internal class PillSlider : Grid
    {
        readonly Border fill;
        double value;
        public event Action<double> Changed;
        public event Action<double> Committed;
        public readonly ContentControl IconHost = new ContentControl();

        public PillSlider(string icon)
        {
            Height = 34; Cursor = Cursors.Hand;
            var track = new Border { CornerRadius = new CornerRadius(17), Background = UI.Br(UI.Track) };
            fill = new Border { CornerRadius = new CornerRadius(17), Background = UI.Br(UI.White), HorizontalAlignment = HorizontalAlignment.Left };
            Children.Add(track); Children.Add(fill);
            IconHost.Content = UI.Icon(icon, "#1C1C1E", 14);
            IconHost.Margin = new Thickness(9, 0, 0, 0);
            IconHost.HorizontalAlignment = HorizontalAlignment.Left; IconHost.VerticalAlignment = VerticalAlignment.Center;
            IconHost.IsHitTestVisible = false;
            Children.Add(IconHost);
            MouseLeftButtonDown += (s, e) => { CaptureMouse(); Set(e.GetPosition(this).X); };
            MouseMove += (s, e) => { if (IsMouseCaptured) Set(e.GetPosition(this).X); };
            MouseLeftButtonUp += (s, e) => { if (IsMouseCaptured) { ReleaseMouseCapture(); Committed?.Invoke(value); } };
            MouseWheel += (s, e) => { Value = value + (e.Delta > 0 ? 0.05 : -0.05); Changed?.Invoke(value); Committed?.Invoke(value); };
            SizeChanged += (s, e) =>
            {
                track.CornerRadius = fill.CornerRadius = new CornerRadius(ActualHeight / 2);
                Draw();
            };
        }

        void Set(double x) { Value = x / Math.Max(1, ActualWidth); Changed?.Invoke(value); }
        public double Value { get => value; set { this.value = Math.Max(0, Math.Min(1, value)); Draw(); } }
        void Draw() { fill.Width = Math.Max(ActualHeight, ActualWidth * value); }
    }
}
