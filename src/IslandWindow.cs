using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Island
{
    /// The black island at the top of the screen: compact live activity, expands on click.
    internal class IslandWindow : Window
    {
        enum Kind { Clock, Music, Timer, Charging, Alert, Toast, LowBattery, Bar, Download, Mic, Volume, Wifi, Saved }
        enum Tab { Music, Notes, Downloads, System, Battery }

        readonly Media media; readonly Stats stats; readonly Settings settings;
        readonly Border pill;
        readonly Grid compactHost = new Grid(), expandedHost = new Grid();
        readonly ContentControl body = new ContentControl();
        readonly StackPanel tabsRow = new StackPanel { Orientation = Orientation.Horizontal };
        readonly DispatcherTimer collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        readonly DispatcherTimer fastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        const double ExpandedW = 500;

        bool expanded; Kind kind = (Kind)(-1); Tab tab = Tab.Music;
        DateTime transientUntil = DateTime.MinValue; Kind transientKind; string alertText = "";
        bool wasOnAc; int lastLowWarn = 101;
        // notification banners
        readonly Queue<Toast> toasts = new Queue<Toast>(); Toast toast;
        public event Action<Toast> ToastClicked;
        public event Action ControlCentreRequested;

        // focus timer
        int timerTotal = 25 * 60, timerLeft = 25 * 60; bool timerRunning;

        // live references updated every tick
        TextBlock cValue, cLabel; Border cArt, cBar; readonly List<Rectangle> eqBars = new List<Rectangle>();

        // activities: downloads, mic / camera, volume, Wi-Fi, network history
        readonly DispatcherTimer volTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        double lastVol = -1; bool lastMute; string savedPath, netKey; bool netKnown;
        readonly List<double> netHist = new List<double>();
        Action refreshBody;

        public IslandWindow(Media media, Stats stats, Settings settings)
        {
            this.media = media; this.stats = stats; this.settings = settings;
            live = new LiveVideo(this);
            vid = new IslandVideo(this);
            vid.Clicked += () => { media.Toggle(); refreshBody?.Invoke(); };
            fastTimer.Tick += (s, e) => { if (expanded && tab == Tab.Music) refreshBody?.Invoke(); };
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            Width = 560; Height = 660; Top = 0;
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            Title = "Island";

            pill = new Border
            {
                Background = Brushes.Black, CornerRadius = new CornerRadius(18), Width = 220, Height = 36,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 8, 0, 0), ClipToBounds = true, Cursor = System.Windows.Input.Cursors.Hand
            };
            var layers = new Grid();
            layers.Children.Add(compactHost);
            layers.Children.Add(expandedHost);
            pill.Child = layers;
            Content = new Grid { Children = { pill } };

            BuildExpandedFrame();
            expandedHost.Visibility = Visibility.Collapsed;
            // the open island's contents keep one fixed width: the growing pill just reveals them, with no re-layout every frame
            expandedHost.Width = ExpandedW; expandedHost.HorizontalAlignment = HorizontalAlignment.Center; expandedHost.VerticalAlignment = VerticalAlignment.Top;

            pill.MouseLeftButtonUp += (s, e) =>
            {
                if (kind == Kind.Toast) return;   // the notification card handles its own clicks
                if (kind == Kind.Bar) { SetHiddenIsland(false); return; }
                if (!expanded) Expand();
            };
            var menu = new ContextMenu();
            var hideItem = new MenuItem();
            hideItem.Click += (s, e) => SetHiddenIsland(!settings.IslandHidden);
            menu.Opened += (s, e) => hideItem.Header = settings.IslandHidden ? "Show the island" : "Hide the island";
            var ccItem = new MenuItem { Header = "Control Centre" };
            ccItem.Click += (s, e) => { Collapse(); ControlCentreRequested?.Invoke(); };
            menu.Items.Add(ccItem);
            menu.Items.Add(hideItem);
            pill.ContextMenu = menu;
            pill.MouseEnter += BarEnter; pill.MouseLeave += BarLeave;
            pill.MouseEnter += (s, e) => collapseTimer.Stop();
            pill.MouseLeave += (s, e) => { if (expanded) collapseTimer.Start(); };
            collapseTimer.Tick += (s, e) => { collapseTimer.Stop(); Collapse(); };

            SourceInitialized += (s, e) => Native.MakeOverlay(new WindowInteropHelper(this).Handle);
            Power.Sample(); wasOnAc = Power.OnAc;

            Downloads.Finished += path => { savedPath = path; ShowTransient(Kind.Saved, 5, System.IO.Path.GetFileName(path)); Present(); };
            volTimer.Tick += (s, e) => Prof.Time("island.CheckVolume (5/s)", CheckVolume);
            volTimer.Start();
        }

        // the demo download (README screenshots) also shows on the network graph
        static readonly Random demoRnd = new Random(7);
        bool demoMoveShown;   // ISLAND_DEMO=move opens the Move to… picker once, for screenshots
        double DownBps => Demo.Has("download") ? 3_600_000 + demoRnd.NextDouble() * 1_400_000 : stats.DownBps;
        // ---------- tick ----------
        public void Tick()
        {
            if (timerRunning && timerLeft > 0)
            {
                timerLeft--;
                if (timerLeft == 0) { timerRunning = false; ShowTransient(Kind.Alert, 8, "Time's up"); SystemSounds.Asterisk.Play(); }
            }
            Prof.Time("  Downloads.Sample", Downloads.Sample); Prof.Time("  Sensors.Sample", Sensors.Sample); Prof.Time("  CheckNetwork", CheckNetwork);
            while (Demo.Has("download") && netHist.Count < 39) netHist.Add(DownBps);
            netHist.Add(DownBps); if (netHist.Count > 40) netHist.RemoveAt(0);
            if (Power.OnAc && !wasOnAc) ShowTransient(Kind.Charging, 5, "");
            wasOnAc = Power.OnAc;
            // low battery warnings at 20% and 10%, like a phone
            if (Power.OnAc) lastLowWarn = 101;
            else if (Power.HasBattery && (Power.Percent <= 10 && lastLowWarn > 10 || Power.Percent <= 20 && lastLowWarn > 20))
            { lastLowWarn = Power.Percent <= 10 ? 10 : 20; ShowTransient(Kind.LowBattery, 6, "Low battery"); }

            // notification banners: keep the current one while the mouse is on it, then show the next
            if (kind == Kind.Toast && (pill.IsMouseOver || typing || pill.ContextMenu?.IsOpen == true) && DateTime.Now > transientUntil.AddSeconds(-1)) transientUntil = DateTime.Now.AddSeconds(1.5);
            if (DateTime.Now >= transientUntil && toasts.Count > 0 && !expanded) { toast = toasts.Dequeue(); ShowTransient(Kind.Toast, toast.Seconds == 0 ? 3600 : toast.Seconds, ""); }

            Prof.Time("  Present", Present);
            if (expanded) refreshBody?.Invoke();
        }

        /// Pick what the compact island shows right now.
        void Present()
        {
            Kind want;
            if (DateTime.Now < transientUntil) want = transientKind;
            else if (settings.IslandHidden) want = Kind.Bar;
            else if (Sensors.InUse.Count > 0) want = Kind.Mic;
            else if (Downloads.Active.Count > 0) want = Kind.Download;
            else if (media.Playing) want = Kind.Music;
            else if (timerRunning) want = Kind.Timer;
            else want = Kind.Clock;
            if (want != kind) { kind = want; BuildCompact(); }
            UpdateCompact();
            SetEq(media.Playing);
        }

        /// The volume changed (keys, mixer, any app): show a short volume bar, like a phone.
        void CheckVolume()
        {
            double v; bool m;
            try { v = Audio.Volume; m = Audio.Muted; } catch { return; }
            bool first = lastVol < 0;
            bool changed = Math.Abs(v - lastVol) > 0.004 || m != lastMute;
            lastVol = v; lastMute = m;
            if (first || !changed || kind == Kind.Toast || expanded) return;
            if (kind == Kind.Volume && DateTime.Now < transientUntil) { transientUntil = DateTime.Now.AddSeconds(1.8); UpdateCompact(); return; }
            ShowTransient(Kind.Volume, 2, ""); transientUntil = DateTime.Now.AddMilliseconds(1800); Present();
        }

        /// Wi-Fi or cable connected / disconnected.
        int netCheck;
        void CheckNetwork()
        {
            if (netCheck++ % 3 != 0) return;   // every 3 s is plenty to notice a network change
            string key = "", label = "";
            try
            {
                var p = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
                if (p != null) { key = (p.IsWlanConnectionProfile ? "w:" : "e:") + p.ProfileName; label = p.IsWlanConnectionProfile ? p.ProfileName : "Ethernet"; }
            }
            catch { return; }
            if (!netKnown) { netKnown = true; netKey = key; return; }
            if (key == netKey) return;
            netKey = key;
            ShowTransient(Kind.Wifi, 3, label);
        }

        void ShowTransient(Kind k, int seconds, string text) { transientKind = k; alertText = text; transientUntil = DateTime.Now.AddSeconds(seconds); kind = (Kind)(-1); }

        // ---------- compact ----------
        void BuildCompact()
        {
            compactHost.Children.Clear(); eqBars.Clear(); cArt = null; cBar = null;
            if (kind == Kind.Toast && toast != null) { BuildToast(); return; }
            if (kind == Kind.Bar) { BuildBar(); return; }
            var g = new Grid { Height = 36, Margin = new Thickness(8, 0, 14, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            cLabel = UI.Text("", 13, UI.Grey); cLabel.MaxWidth = 170;
            cValue = UI.Text("", 15, UI.White, true);
            double w = 230;
            switch (kind)
            {
                case Kind.Clock:
                    cLabel.Margin = new Thickness(8, 0, 0, 0);
                    left.Children.Add(cLabel);
                    w = 220; break;
                case Kind.Music:
                    cArt = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), Background = UI.Br(UI.Purple), ClipToBounds = true };
                    left.Children.Add(cArt);
                    cLabel.Margin = new Thickness(8, 0, 0, 0); left.Children.Add(cLabel);
                    w = 300; break;
                case Kind.Timer:
                    left.Children.Add(UI.Badge(Glyph.Timer, UI.Orange, "#000", 22, 7, 14));
                    cLabel.Margin = new Thickness(8, 0, 0, 0); left.Children.Add(cLabel);
                    cValue.Foreground = UI.Br(UI.Orange); break;
                case Kind.Charging:
                    left.Children.Add(UI.Badge(Glyph.Bolt, UI.Green, "#000", 22, 7, 14));
                    cLabel.Margin = new Thickness(8, 0, 0, 0); left.Children.Add(cLabel);
                    cValue.Foreground = UI.Br(UI.Green); break;
                case Kind.Alert:
                    left.Children.Add(UI.Badge(Glyph.Timer, UI.Red, "#000", 22, 7, 14));
                    cLabel.Margin = new Thickness(8, 0, 0, 0); left.Children.Add(cLabel);
                    cValue.Foreground = UI.Br(UI.Red); break;
                case Kind.LowBattery:
                    var b = UI.Battery(Power.Percent, false, false, 28); b.Margin = new Thickness(4, 0, 0, 0);
                    left.Children.Add(b);
                    cLabel.Margin = new Thickness(10, 0, 0, 0); left.Children.Add(cLabel);
                    cValue.Foreground = UI.Br(UI.Red); w = 250; break;
                case Kind.Download:
                    left.Children.Add(UI.Badge(Glyph.Download, UI.Cyan, "#000", 22, 7, 14));
                    cLabel.Margin = new Thickness(8, 0, 0, 0); cLabel.MaxWidth = 150; left.Children.Add(cLabel);
                    cValue.Foreground = UI.Br(UI.Cyan); w = 300; break;
                case Kind.Saved:
                    left.Children.Add(UI.Badge("M5 12l5 5 9-10", UI.Green, "#000", 22, 7, 14));
                    cLabel.Margin = new Thickness(8, 0, 0, 0); cLabel.MaxWidth = 170; left.Children.Add(cLabel);
                    cValue.Foreground = UI.Br(UI.Green); w = 320; break;
                case Kind.Mic:
                    bool cam = Sensors.InUse.Any(x => x.Camera);
                    left.Children.Add(UI.Badge(cam ? Glyph.Camera : Glyph.Mic, cam ? UI.Green : UI.Red, "#000", 22, 7, 14));
                    cLabel.Margin = new Thickness(8, 0, 0, 0); left.Children.Add(cLabel);
                    cValue.Foreground = UI.Br(cam ? UI.Green : UI.Red); w = 270; break;
                case Kind.Volume:
                    var spk = UI.Icon(lastMute || lastVol < 0.01 ? Glyph.Mute : Glyph.Speaker, UI.White, 18, 2.2); spk.Margin = new Thickness(6, 0, 0, 0);
                    left.Children.Add(spk);
                    var track = new Border { Width = 120, Height = 6, CornerRadius = new CornerRadius(3), Background = UI.Br(UI.Track), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                    cBar = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = UI.Br(UI.White), HorizontalAlignment = HorizontalAlignment.Left };
                    track.Child = cBar; left.Children.Add(track);
                    w = 250; break;
                case Kind.Wifi:
                    bool on = (netKey ?? "").Length > 0;
                    var wi = on && netKey.StartsWith("e:") ? UI.Icon(Glyph.Ethernet, UI.Blue, 18, 2.2) : NetIcon.Wifi(3, on, on ? UI.Blue : UI.Grey, 18);
                    wi.Margin = new Thickness(6, 0, 0, 0); left.Children.Add(wi);
                    cLabel.Margin = new Thickness(10, 0, 0, 0); left.Children.Add(cLabel);
                    cValue.Foreground = UI.Br(on ? UI.Blue : UI.Grey); w = 290; break;
            }
            g.Children.Add(left);
            FrameworkElement right = kind == Kind.Music ? Eq() : (FrameworkElement)cValue;
            right.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(right, 1); g.Children.Add(right);
            compactHost.Children.Add(g);
            if (kind == Kind.Download)
            {
                // a thin progress line along the bottom of the pill
                cBar = new Border { Height = 2.5, CornerRadius = new CornerRadius(1.25), Background = UI.Br(UI.Cyan), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(18, 0, 18, 3), Width = 0 };
                compactHost.Children.Add(cBar);
            }
            if (!expanded) Animate(w, 36, 18);
        }

        void UpdateCompact()
        {
            var now = DateTime.Now;
            switch (kind)
            {
                case Kind.Clock:
                    cLabel.Text = now.ToString("ddd d MMM");
                    cValue.Text = UI.Clock(now);
                    break;
                case Kind.Music:
                    cLabel.Text = string.IsNullOrEmpty(media.Title) ? "Now playing" : media.Title;
                    if (cArt != null) cArt.Child = media.Art != null ? new Image { Source = media.Art, Stretch = Stretch.UniformToFill } : UI.Icon(Glyph.Music, "#000", 14, 2.4);
                    break;
                case Kind.Timer: cLabel.Text = "Focus"; cValue.Text = Fmt(timerLeft); break;
                case Kind.Charging: cLabel.Text = "Charging"; cValue.Text = Power.Percent + "%"; break;
                case Kind.Alert: cLabel.Text = alertText; cValue.Text = "0:00"; break;
                case Kind.LowBattery: cLabel.Text = "Low battery"; cValue.Text = Power.Percent + "%"; break;
                case Kind.Download:
                {
                    var ds = Downloads.Active;
                    if (ds.Count == 0) break;
                    cLabel.Text = ds.Count > 1 ? ds.Count + " downloads" : ds[0].Name;
                    long rec = ds.Sum(x => x.Received), tot = ds.All(x => x.Total > 0) ? ds.Sum(x => x.Total) : 0;
                    cValue.Text = tot > 0 ? (100.0 * rec / tot).ToString("0") + "%" : Stats.Rate(ds.Sum(x => x.Bps));
                    if (cBar != null) cBar.Width = tot > 0 ? Math.Max(2, (300 - 36) * (double)rec / tot) : 0;
                    break;
                }
                case Kind.Saved: cLabel.Text = alertText; cValue.Text = "Saved"; break;
                case Kind.Mic:
                {
                    var u = Sensors.InUse.OrderBy(x => x.Camera ? 0 : 1).FirstOrDefault();
                    if (u == null) break;
                    cLabel.Text = (u.Camera ? "Camera · " : "Mic · ") + u.App;
                    cValue.Text = Fmt((int)Math.Max(0, (now - u.Since).TotalSeconds));
                    break;
                }
                case Kind.Volume:
                    if (cBar != null) cBar.Width = lastMute ? 0 : 120 * Math.Max(0, Math.Min(1, lastVol));
                    cValue.Text = lastMute ? "Muted" : Math.Round(lastVol * 100) + "%";
                    break;
                case Kind.Wifi:
                    bool connected = (netKey ?? "").Length > 0;
                    cLabel.Text = connected ? alertText : "Disconnected";
                    cValue.Text = connected ? "Connected" : "";
                    break;
            }
        }

        /// A notification banner: the island grows into the notification card.
        void BuildToast()
        {
            var t = toast;
            pill.ToolTip = null;
            var card = NoteCard.Build(t, Notes, 404, true, EndToast, InputFocus);
            var host = new Border { Padding = new Thickness(18, 14, 18, 16), Child = card };
            compactHost.Children.Add(host);
            host.Measure(new Size(440, double.PositiveInfinity));
            double h = Math.Ceiling(host.DesiredSize.Height);
            if (!expanded) Animate(440, h, 28);
            if (SystemParameters.ClientAreaAnimation)
                host.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { BeginTime = TimeSpan.FromMilliseconds(90) });
        }

        void EndToast() { transientUntil = DateTime.MinValue; toast = null; typing = false; kind = (Kind)(-1); Tick(); }

        bool typing;
        /// Typing a reply: the island must accept keys for a moment (it normally never takes focus).
        void InputFocus(bool on)
        {
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero || typing == on) return;
            typing = on;
            Native.SetNoActivate(h, !on);
            if (on) { Native.Focus(h); Activate(); }
        }

        /// Notifications from Windows (the Notifications tab and the banners use this).
        public Notifications Notes;

        /// The list changed: refresh the Notifications tab if it is showing (not while the user is typing a reply).
        public void NotesChanged() { if (expanded && tab == Tab.Notes && !typing) ShowTab(); }

        /// Hidden: the island shrinks to a small bar at the top; clicking the bar brings it back.
        /// Notifications and alerts still show, then it goes back to the bar.
        void BuildBar()
        {
            var line = new Border { Width = 64, Height = 4, CornerRadius = new CornerRadius(2), Background = UI.Br("#8CFFFFFF"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var host = new Grid { Background = Brushes.Transparent, Children = { line } };
            pill.ToolTip = UI.Tip("Show the island");
            compactHost.Children.Add(host);
            if (!expanded) Animate(100, 12, 6);
        }
        void BarEnter(object s, System.Windows.Input.MouseEventArgs e) { if (kind == Kind.Bar && !expanded) Animate(130, 16, 8); }
        void BarLeave(object s, System.Windows.Input.MouseEventArgs e) { if (kind == Kind.Bar && !expanded) Animate(100, 12, 6); }

        public void SetHiddenIsland(bool hide)
        {
            settings.IslandHidden = hide; settings.Save();
            if (hide) Collapse();
            pill.ToolTip = null;
            kind = (Kind)(-1); Tick();
        }

        /// Stay above everything, full-screen apps included.
        public void KeepOnTop() { var h = new WindowInteropHelper(this).Handle; if (h != IntPtr.Zero) Native.RaiseTopmost(h); }

        /// Follow the dock to another monitor: centred at the top of that screen.
        public void MoveToScreen(Monitors.Screen s)
        {
            var h = new WindowInteropHelper(this).Handle; if (h == IntPtr.Zero) return;
            void Put() { int w = (int)Math.Round(Width * s.Scale), ht = (int)Math.Round(Height * s.Scale); Monitors.Place(h, s.Bounds.Left + (s.Bounds.Width - w) / 2, s.Bounds.Top, w, ht); }
            Put(); Dispatcher.BeginInvoke(new Action(Put), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// Preview switch: open the expanded island straight away.
        /// Win+N: open (or close) the notifications tab. Closes by itself after a few seconds unless the pointer is on it.
        public void ToggleNotifications()
        {
            if (expanded && tab == Tab.Notes) { Collapse(); return; }
            ExpandForTest("Notes");
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            t.Tick += (s, e) => { t.Stop(); if (expanded && !pill.IsMouseOver) Collapse(); };
            t.Start();
        }

        public void ExpandForTest(string which = null)
        {
            if (!expanded) Expand();
            if (which != null && Enum.TryParse<Tab>(which, true, out var t)) { tab = t; ShowTab(); }
        }

        /// Queue a notification banner.
        public void ShowToast(Toast t)
        {
            toasts.Enqueue(t);
            if (kind != Kind.Toast && !expanded) Tick();
        }

        FrameworkElement Eq()
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Height = 16 };
            for (int i = 0; i < 4; i++)
            {
                var r = new Rectangle { Width = 3, Height = 6, RadiusX = 1.5, RadiusY = 1.5, Fill = UI.Br(UI.Purple), Margin = new Thickness(i == 0 ? 0 : 3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                eqBars.Add(r); sp.Children.Add(r);
            }
            eqPlaying = null;
            return sp;
        }

        bool? eqPlaying;
        void SetEq(bool playing)
        {
            if (eqPlaying == playing) return;
            eqPlaying = playing;
            for (int i = 0; i < eqBars.Count; i++)
            {
                var r = eqBars[i];
                if (playing && SystemParameters.ClientAreaAnimation)
                {
                    var a = new DoubleAnimation(4, 16, TimeSpan.FromMilliseconds(420 + i * 90)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(i * 110) };
                    r.BeginAnimation(HeightProperty, a);
                }
                else { r.BeginAnimation(HeightProperty, null); r.Height = 6; }
            }
        }

        // ---------- expanded ----------
        void BuildExpandedFrame()
        {
            var root = new DockPanel { Margin = new Thickness(18, 16, 18, 16), LastChildFill = true };
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var collapse = UI.RoundButton(Glyph.Up, UI.Card, UI.Grey, 32, Collapse, "Collapse");
            DockPanel.SetDock(collapse, Dock.Right);
            header.Children.Add(collapse);
            var hide = UI.RoundButton("M5 12h14", UI.Card, UI.Grey, 32, () => SetHiddenIsland(true), "Hide the island (it becomes a small bar)");
            hide.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(hide, Dock.Right);
            header.Children.Add(hide);
            var cc = UI.RoundButton("M4 7h10M18 7h2M4 17h2M10 17h10M16 5v4M8 15v4", UI.Card, UI.Grey, 32, () => { Collapse(); ControlCentreRequested?.Invoke(); }, "Control Centre");
            cc.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(cc, Dock.Right);
            header.Children.Add(cc);
            header.Children.Add(tabsRow);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);
            root.Children.Add(body);
            expandedHost.Children.Add(root);
        }

        void BuildTabs()
        {
            tabsRow.Children.Clear();
            var defs = new (Tab t, string icon, string color, string tip)[]
            {
                (Tab.Music, Glyph.Music, UI.Purple, "Now playing"), (Tab.Notes, Glyph.Bell, UI.Red, "Notifications"), (Tab.Downloads, Glyph.Download, UI.Cyan, "Downloads"),
                (Tab.System, Glyph.Pulse, UI.Yellow, "System"), (Tab.Battery, Glyph.Bolt, UI.Green, "Battery")
            };
            foreach (var d in defs)
            {
                bool on = d.t == tab;
                var b = UI.RoundButton(d.icon, on ? d.color : UI.Card, on ? "#000" : UI.Grey, 32, () => { tab = d.t; ShowTab(); }, d.tip);
                b.Margin = new Thickness(0, 0, 6, 0);
                tabsRow.Children.Add(b);
            }
        }

        void Expand()
        {
            tab = kind switch
            {
                Kind.Music => Tab.Music, Kind.Timer => Tab.Notes, Kind.Alert => Tab.Notes, Kind.Toast => Tab.Notes, Kind.Charging => Tab.Battery, Kind.LowBattery => Tab.Battery,
                Kind.Download => Tab.Downloads, Kind.Saved => Tab.Downloads, Kind.Wifi => Tab.System, Kind.Mic => Tab.System,
                _ => media.HasSession ? Tab.Music : Tab.System
            };
            expanded = true;
            compactHost.Visibility = Visibility.Collapsed; expandedHost.Visibility = Visibility.Visible;
            FadeIn(expandedHost, 60);
            ShowTab();
        }

        void Collapse()
        {
            if (!expanded) return;
            expanded = false; refreshBody = null; live.Stop(); fastTimer.Stop(); leaveBody?.Invoke(); leaveBody = null; seekNow = null;
            CompositionTarget.Rendering -= OnFrame;
            expandedHost.Visibility = Visibility.Collapsed; compactHost.Visibility = Visibility.Visible;
            FadeIn(compactHost, 80);
            kind = (Kind)(-1); Tick();
        }

        void ShowTab()
        {
            BuildTabs();
            live.Stop(); leaveBody?.Invoke(); leaveBody = null; seekNow = null;
            switch (tab)
            {
                case Tab.Music: body.Content = MusicView(); break;
                case Tab.Notes: body.Content = NotesView(); break;
                case Tab.Downloads: body.Content = DownloadsView(); break;
                case Tab.System: body.Content = SystemView(); break;
                case Tab.Battery: body.Content = BatteryView(); break;
            }
            refreshBody?.Invoke();
            fastTimer.IsEnabled = tab == Tab.Music;
            // the per-frame video sync is only needed on the Music tab; elsewhere it would keep WPF redrawing nonstop
            CompositionTarget.Rendering -= OnFrame;
            if (tab == Tab.Music) CompositionTarget.Rendering += OnFrame; else vid.Hide();
            Relayout();
        }

        /// Size the expanded island to fit what the current tab shows.
        void Relayout()
        {
            if (!expanded) return;
            UpdateLayout();   // apply pending size changes first, or the measurement below is stale
            body.Measure(new Size(ExpandedW - 36, double.PositiveInfinity));
            double h = 16 + 32 + 14 + body.DesiredSize.Height + 18;
            Animate(ExpandedW, Math.Ceiling(h), 30);
        }

        // ---------- mini player ----------
        readonly LiveVideo live;
        bool? lastVideo;

        FrameworkElement MusicView()
        {
            const double W = ExpandedW - 36;

            // ---- the picture: VLC's engine plays the same file muted, synced to the player; else a live mirror ----
            var videoNote = UI.Text("", 12, UI.Grey); videoNote.HorizontalAlignment = HorizontalAlignment.Center; videoNote.VerticalAlignment = VerticalAlignment.Center;
            videoNote.TextAlignment = TextAlignment.Center; videoNote.TextWrapping = TextWrapping.Wrap; videoNote.TextTrimming = TextTrimming.None;
            var bigPlay = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Background = UI.Br("#8C000000"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = UI.Icon(Glyph.Play, UI.White, 26, 2, true), Opacity = 0, IsHitTestVisible = false };
            var videoBox = new Grid { Height = 261, Background = Brushes.Black, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = UI.Tip("Play / pause") };
            videoBox.Children.Add(videoNote); videoBox.Children.Add(bigPlay);
            videoBox.SizeChanged += (s, e) => videoBox.Clip = new RectangleGeometry(new Rect(e.NewSize), 18, 18);
            videoBox.MouseLeftButtonUp += (s, e) => { e.Handled = true; media.Toggle(); refreshBody?.Invoke(); };
            var videoWrap = new Border { Child = videoBox, Margin = new Thickness(0, 0, 0, 16) };
            live.Box = videoBox; live.Aspect = () => media.VideoAspect;

            vid.Box = videoBox; vidOn = false;
            leaveBody = () => { vid.Stop(); vidOn = false; };

            // ---- title row: artwork (music), title / subtitle, open-in-app ----
            var art = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(12), Background = UI.Br(UI.Purple), ClipToBounds = true, Margin = new Thickness(0, 0, 14, 0) };
            var title = UI.Text("", 17, UI.White, true);
            var sub = UI.Text("", 13, UI.Grey);
            var info = UI.Col(2, title, sub); info.VerticalAlignment = VerticalAlignment.Center;
            var openBtn = Ghost(Glyph.Open, 34, 16, () => media.OpenApp(), "Open in the player");
            openBtn.Margin = new Thickness(10, 0, 0, 0);
            var head = new DockPanel();
            DockPanel.SetDock(art, Dock.Left); DockPanel.SetDock(openBtn, Dock.Right);
            head.Children.Add(art); head.Children.Add(openBtn); head.Children.Add(info);

            // ---- position ----
            var seek = new SeekBar { Margin = new Thickness(0, 16, 0, 0) };
            seek.Seek += f => { if (media.Duration > 0) media.SeekTo(f * media.Duration); };

            // ---- transport: evenly spaced, big play in the middle ----
            var playIcon = new ContentControl { Content = UI.Icon(Glyph.Pause, "#000", 22, 2, true) };
            var playBtn = new Border { Width = 58, Height = 58, CornerRadius = new CornerRadius(29), Background = UI.Br(UI.White), Child = playIcon, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = UI.Tip("Play / pause"), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1) };
            playBtn.MouseLeftButtonDown += (s, e) => { e.Handled = true; Press(playBtn, 0.9); };
            playBtn.MouseLeftButtonUp += (s, e) => { e.Handled = true; Press(playBtn, 1); media.Toggle(); refreshBody?.Invoke(); };
            playBtn.MouseLeave += (s, e) => Press(playBtn, 1);
            var back = Ghost(Glyph.Back10, 42, 21, () => media.Skip(-10), "Back 10 seconds");
            var prev = Ghost(Glyph.Prev, 46, 24, () => media.Prev(), "Previous", true);
            var next = Ghost(Glyph.Next, 46, 24, () => media.Next(), "Next", true);
            var fwd = Ghost(Glyph.Fwd10, 42, 21, () => media.Skip(10), "Forward 10 seconds");
            var transport = new System.Windows.Controls.Primitives.UniformGrid { Columns = 5, Rows = 1, Margin = new Thickness(6, 8, 6, 0) };
            foreach (var c in new FrameworkElement[] { back, prev, playBtn, next, fwd }) { c.HorizontalAlignment = HorizontalAlignment.Center; c.VerticalAlignment = VerticalAlignment.Center; transport.Children.Add(c); }

            // ---- volume: quiet icon, thin slider, loud icon ----
            var vol = new ThinSlider { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
            vol.Changed += v => media.SetAppVolume(v);
            var volLow = UI.Icon("M4 9h4l5-4v14l-5-4H4z", UI.Grey, 14, 2.2); volLow.VerticalAlignment = VerticalAlignment.Center;
            var volHigh = UI.Icon("M4 9h4l5-4v14l-5-4H4zM16.5 8.5a5 5 0 0 1 0 7M19.5 5.5a9 9 0 0 1 0 13", UI.Grey, 16, 2.2); volHigh.VerticalAlignment = VerticalAlignment.Center;
            var volRow = new DockPanel { Margin = new Thickness(4, 14, 4, 0), ToolTip = UI.Tip("Volume of this app") };
            DockPanel.SetDock(volLow, Dock.Left); DockPanel.SetDock(volHigh, Dock.Right);
            volRow.Children.Add(volLow); volRow.Children.Add(volHigh); volRow.Children.Add(vol);

            // ---- VLC web remote offer ----
            var setupText = UI.Text("Turn on VLC's web remote for the seek bar, exact position, artwork and the video in here.", 12, UI.Grey);
            setupText.TextWrapping = TextWrapping.Wrap; setupText.TextTrimming = TextTrimming.None;
            var setupBtn = new Border { CornerRadius = new CornerRadius(14), Background = UI.Br(UI.Blue), Padding = new Thickness(14, 6, 14, 6), Cursor = System.Windows.Input.Cursors.Hand, Child = UI.Text("Turn on", 12, UI.White, true), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            var setup = new DockPanel();
            DockPanel.SetDock(setupBtn, Dock.Right); setup.Children.Add(setupBtn); setup.Children.Add(setupText);
            var setupCard = new Border { CornerRadius = new CornerRadius(14), Background = UI.Br(UI.Card), Padding = new Thickness(12, 10, 12, 10), Child = setup, Margin = new Thickness(0, 14, 0, 0) };
            setupBtn.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                media.EnableVlcRemote();
                setupText.Text = media.VlcSetupMessage; setupBtn.Visibility = Visibility.Collapsed; Relayout();
            };

            var empty = UI.Text("Nothing playing. Start music or a video in Spotify, a browser, Media Player or VLC.", 13, UI.Grey);
            empty.TextWrapping = TextWrapping.Wrap; empty.TextTrimming = TextTrimming.None;
            var col = UI.Col(0, videoWrap, head, seek, transport, volRow, setupCard);
            var host = new Grid(); host.Children.Add(col); host.Children.Add(empty);

            string lastArtKey = null; bool? lastPlaying = null; lastVideo = null; bool setupShown = false;
            refreshBody = () =>
            {
                bool has = media.HasSession;
                col.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
                empty.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
                if (!has) { live.Stop(); leaveBody?.Invoke(); if (lastVideo != null) { lastVideo = null; Relayout(); } return; }

                bool video = media.IsVideo && (media.Window != IntPtr.Zero || media.FilePath != null);
                videoWrap.Visibility = video ? Visibility.Visible : Visibility.Collapsed;
                art.Visibility = video ? Visibility.Collapsed : Visibility.Visible;
                double aspect = 0;
                if (video && media.FilePath != null && IslandVideo.Available && !vid.Failed)
                {
                    // VLC's engine plays the same file, muted, following the player (see SyncVideo, every frame)
                    live.Stop(); videoNote.Text = "";
                    vid.Load(media.FilePath); vidOn = true;
                    aspect = vid.Aspect;
                }
                else if (video)
                {
                    leaveBody?.Invoke();
                    if (Native.IsIconic(media.Window)) { live.Stop(); videoNote.Text = media.App + " is minimised.\nRestore it to see the video here."; }
                    else { videoNote.Text = ""; live.Show(media.Window, media.App == "VLC"); aspect = live.SourceAspect; }
                }
                else { live.Stop(); leaveBody?.Invoke(); }
                bigPlay.Opacity = video && !media.Playing ? 1 : 0;
                if (aspect > 0.3)
                {
                    double want = Math.Round(Math.Max(170, Math.Min(320, W / aspect)));
                    if (Math.Abs(videoBox.Height - want) > 4) { videoBox.Height = want; Relayout(); }
                }

                title.Text = string.IsNullOrEmpty(media.Title) ? "Unknown" : media.Title;
                sub.Text = string.Join(" · ", new[] { media.Artist, media.App }.Where(x => !string.IsNullOrEmpty(x)));
                string key = media.Title + media.Art?.GetHashCode();
                if (key != lastArtKey)
                {
                    lastArtKey = key;
                    art.Child = media.Art != null ? new Image { Source = media.Art, Stretch = Stretch.UniformToFill } : UI.Icon(Glyph.Music, "#000", 26);
                }
                seekNow = seek;
                if (seek.Visibility != Visibility.Visible || !expanded) seek.Update(media.LivePosition, media.Duration, media.CanSeek);
                seek.Visibility = media.Duration > 0 ? Visibility.Visible : Visibility.Collapsed;
                bool canSkip = media.CanSeek || media.VlcCanUpgrade;
                back.Opacity = fwd.Opacity = canSkip ? 1 : 0.3; back.IsHitTestVisible = fwd.IsHitTestVisible = canSkip;
                if (lastPlaying != media.Playing) { lastPlaying = media.Playing; playIcon.Content = UI.Icon(media.Playing ? Glyph.Pause : Glyph.Play, "#000", 22, 2, true); }
                var v = media.AppVolume;
                volRow.Visibility = v.HasValue ? Visibility.Visible : Visibility.Collapsed;
                if (v.HasValue && !vol.Dragging) vol.Value = v.Value;
                bool showSetup = media.VlcCanUpgrade || setupBtn.Visibility == Visibility.Collapsed && media.App == "VLC" && !media.CanSeek;
                setupCard.Visibility = showSetup ? Visibility.Visible : Visibility.Collapsed;

                string shape = seek.Visibility + "|" + volRow.Visibility;
                if (lastVideo != video || setupShown != showSetup || shape != lastShape) { lastVideo = video; setupShown = showSetup; lastShape = shape; Relayout(); }
            };
            return host;
        }

        Action leaveBody; string lastShape;
        readonly IslandVideo vid; bool vidOn; SeekBar seekNow; DateTime lastSeekDraw;

        static void FadeIn(UIElement e, int delayMs)
        {
            if (!SystemParameters.ClientAreaAnimation) { e.BeginAnimation(OpacityProperty, null); e.Opacity = 1; return; }
            e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { BeginTime = TimeSpan.FromMilliseconds(delayMs), FillBehavior = FillBehavior.HoldEnd });
        }

        /// Every frame while open: keep the video over its box and in step with the player, and glide the progress bar.
        void OnFrame(object s, EventArgs e)
        {
            if (!expanded || tab != Tab.Music) { vid.Hide(); return; }
            if (vidOn)
            {
                double len = vid.Length;
                double target = media.Fraction > 0 && len > 0 ? media.Fraction * len + (media.Playing ? media.SinceRead : 0) : media.LivePosition;
                vid.Sync(target, media.Playing);
                vid.Place(VideoFits());
            }
            else vid.Hide();
            // the bar glides ten times a second (each change redraws the see-through island, so not every frame)
            if (seekNow != null && seekNow.IsVisible && media.Duration > 0 && (DateTime.Now - lastSeekDraw).TotalMilliseconds >= 100)
            { lastSeekDraw = DateTime.Now; seekNow.Update(media.LivePosition, media.Duration, media.CanSeek); }
        }

        /// The island has finished growing around the video box.
        bool VideoFits()
        {
            if (vid.Box == null || !vid.Box.IsVisible) return false;
            try
            {
                var bo = vid.Box.TransformToAncestor(pill).Transform(new Point(0, 0));
                return bo.Y + vid.Box.ActualHeight <= pill.ActualHeight - 6 && bo.X + vid.Box.ActualWidth <= pill.ActualWidth;
            }
            catch { return false; }
        }

        /// A borderless icon button that lights up a soft circle on hover and shrinks a little when pressed.
        static Border Ghost(string icon, double size, double iconSize, Action click, string tip, bool fill = false)
        {
            var b = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand,
                Child = UI.Icon(icon, UI.White, iconSize, 2.2, fill), ToolTip = UI.Tip(tip), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1)
            };
            b.MouseEnter += (s, e) => b.Background = UI.Br("#1FFFFFFF");
            b.MouseLeave += (s, e) => { b.Background = Brushes.Transparent; Press(b, 1); };
            b.MouseLeftButtonDown += (s, e) => { e.Handled = true; Press(b, 0.88); };
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; Press(b, 1); click(); };
            return b;
        }

        static void Press(FrameworkElement e, double to)
        {
            if (!(e.RenderTransform is ScaleTransform st)) return;
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(to < 1 ? 80 : 160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, a); st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        readonly HashSet<string> openGroups = new HashSet<string>();
        static bool IsInside(DependencyObject d, DependencyObject parent)
        {
            for (; d != null; d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d)) if (d == parent) return true;
            return false;
        }

        /// Every notification in Windows' notification centre, newest first; click one to go to it.
        FrameworkElement NotesView()
        {
            var list = Notes?.All ?? new List<Toast>();
            var title = UI.Text("Notifications", 17, UI.White, true); title.VerticalAlignment = VerticalAlignment.Center;
            var count = UI.Text(list.Count > 0 ? list.Count.ToString() : "", 13, UI.Grey); count.VerticalAlignment = VerticalAlignment.Center; count.Margin = new Thickness(8, 1, 0, 0);
            var clear = new Border { CornerRadius = new CornerRadius(14), Background = UI.Br("#2C2C2E"), Padding = new Thickness(12, 5, 12, 5), Cursor = System.Windows.Input.Cursors.Hand, Child = UI.Text("Clear all", 12, UI.White, true), Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed };
            clear.MouseLeftButtonUp += (s, e) => { e.Handled = true; Notes?.ClearAll(); };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(clear, Dock.Right); head.Children.Add(clear);
            head.Children.Add(UI.Row(8, title, count));
            var col = new StackPanel();
            col.Children.Add(head);
            if (list.Count == 0)
            {
                var empty = UI.Col(8, UI.Icon(Glyph.Bell, "#48484A", 34), UI.Text("No notifications", 14, UI.Grey));
                foreach (FrameworkElement c in empty.Children) c.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Margin = new Thickness(0, 30, 0, 34);
                col.Children.Add(empty);
                return col;
            }
            var cards = new StackPanel();
            Border Card(Toast n, double opacity = 1)
            {
                var card = NoteCard.Build(n, Notes, ExpandedW - 36 - 28, false, () => { }, InputFocus);
                return new Border { CornerRadius = new CornerRadius(20), Background = UI.Br("#161618"), Padding = new Thickness(14, 12, 14, 14), Margin = new Thickness(0, 0, 0, 8), Child = card, Opacity = opacity };
            }
            // grouped by app, like Windows: an app with several notifications shows as a stack until it's opened
            foreach (var grp in list.GroupBy(n => n.Aumid ?? n.App ?? ""))
            {
                var items = grp.ToList();
                if (items.Count == 1) { cards.Children.Add(Card(items[0])); continue; }
                string key = grp.Key; bool open = openGroups.Contains(key);
                var name = UI.Text(items[0].App ?? "App", 12, UI.Grey, true);
                var num = UI.Text(items.Count.ToString(), 11, UI.Grey); num.Margin = new Thickness(6, 0, 0, 0);
                var chev = UI.Icon(open ? Glyph.Up : "M6 9l6 6 6-6", UI.Grey, 11); chev.Margin = new Thickness(6, 1, 0, 0);
                var acts = new StackPanel { Orientation = Orientation.Horizontal };
                var mute = UI.RoundButton("M18 8a6 6 0 1 0-12 0c0 7-3 9-3 9h18s-3-2-3-9M3 3l18 18", "#00000000", UI.Grey, 24, () => { Notes?.Mute(items[0]); ShowTab(); }, "Don't show this app's banners", false, 12);
                var clr = UI.RoundButton(Glyph.Close, "#00000000", UI.Grey, 24, () => { foreach (var t in items) Notes?.Dismiss(t); openGroups.Remove(key); }, "Clear this app's notifications", false, 11);
                acts.Children.Add(mute); acts.Children.Add(clr);
                var hdr = new DockPanel { Margin = new Thickness(6, 2, 2, 6), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };
                DockPanel.SetDock(acts, Dock.Right); hdr.Children.Add(acts);
                hdr.Children.Add(UI.Row(0, name, num, chev));
                hdr.MouseLeftButtonUp += (s, e) => { if (e.OriginalSource is DependencyObject d && IsInside(d, acts)) return; if (!openGroups.Remove(key)) openGroups.Add(key); ShowTab(); };
                cards.Children.Add(hdr);
                if (open) { foreach (var t in items) cards.Children.Add(Card(t)); continue; }
                // closed: the newest card with two slivers under it, hinting there's more
                var stack = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                for (int i = Math.Min(2, items.Count - 1); i >= 1; i--)
                    stack.Children.Add(new Border { CornerRadius = new CornerRadius(20), Background = UI.Br(i == 1 ? "#121214" : "#0E0E10"), Margin = new Thickness(10 * i, 0, 10 * i, -7 * i), VerticalAlignment = VerticalAlignment.Stretch });
                var top = Card(items[0]); top.Margin = new Thickness(0);
                stack.Children.Add(top);
                stack.Margin = new Thickness(0, 0, 0, 22);
                cards.Children.Add(stack);
            }
            var scroll = new ScrollViewer { Content = cards, MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningMode = PanningMode.VerticalOnly };
            col.Children.Add(scroll);
            return col;
        }

        FrameworkElement TimerView()
        {
            var ring = new Ring(92, 8, UI.Orange, "#3A2A12", 1);
            ring.Label.Visibility = Visibility.Collapsed;
            var big = UI.Text("", 44, UI.Orange, true);
            var info = UI.Col(0, UI.Text("Focus timer", 13, UI.Grey), big);
            info.Margin = new Thickness(18, 0, 0, 0); info.VerticalAlignment = VerticalAlignment.Center;
            var playBtn = UI.RoundButton(Glyph.Play, UI.Orange, "#000", 44, () => { if (timerRunning) timerRunning = false; else { if (timerLeft == 0) timerLeft = timerTotal; timerRunning = true; } refreshBody(); }, "Start / pause", true, 18);
            var resetBtn = UI.RoundButton(Glyph.Close, UI.Track, UI.White, 44, () => { timerRunning = false; timerLeft = timerTotal; refreshBody(); }, "Reset");
            var btns = UI.Col(8, playBtn, resetBtn); btns.VerticalAlignment = VerticalAlignment.Center;
            var top = new DockPanel();
            DockPanel.SetDock(ring, Dock.Left); DockPanel.SetDock(btns, Dock.Right);
            top.Children.Add(ring); top.Children.Add(btns); top.Children.Add(info);

            var presets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            foreach (int m in new[] { 5, 15, 25, 50 })
            {
                var chip = new Border { CornerRadius = new CornerRadius(14), Background = UI.Br(UI.Card), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0), Cursor = System.Windows.Input.Cursors.Hand, Child = UI.Text(m + " min", 12, UI.White, true) };
                int mm = m;
                chip.MouseLeftButtonUp += (s, e) => { e.Handled = true; timerTotal = mm * 60; timerLeft = timerTotal; timerRunning = true; refreshBody(); };
                presets.Children.Add(chip);
            }
            refreshBody = () =>
            {
                big.Text = Fmt(timerLeft);
                ring.SetFraction(timerTotal > 0 ? (double)timerLeft / timerTotal : 0);
                playBtn.Child = UI.Icon(timerRunning ? Glyph.Pause : Glyph.Play, "#000", 18, 2, true);
            };
            return UI.Col(0, top, presets);
        }

        FrameworkElement SystemView()
        {
            var cpu = new Ring(64, 6, UI.Yellow, UI.Track, 14);
            var ram = new Ring(64, 6, UI.Purple, UI.Track, 14);
            var disk = new Ring(64, 6, UI.Cyan, UI.Track, 14);
            FrameworkElement Cell(Ring r, string name) { var c = UI.Col(4, r, UI.Text(name, 11, UI.Grey)); ((TextBlock)c.Children[1]).HorizontalAlignment = HorizontalAlignment.Center; return c; }
            var down = UI.Text("", 13, UI.Green); var up = UI.Text("", 13, UI.Cyan);
            var net = UI.Col(6, down, up); net.VerticalAlignment = VerticalAlignment.Center;
            var g = new UniformGrid4(Cell(cpu, "CPU"), Cell(ram, "RAM"), Cell(disk, "Disk C:"), net);
            // network speed over the last 40 seconds
            var bars = new NetBars(40);
            var netHead = new DockPanel { Margin = new Thickness(0, 12, 0, 8) };
            var netNow = UI.Text("", 13, UI.Green); DockPanel.SetDock(netNow, Dock.Right); netHead.Children.Add(netNow);
            netHead.Children.Add(UI.Text("Network", 13, UI.Grey));
            var netCard = new Border { CornerRadius = new CornerRadius(18), Background = UI.Br("#121214"), Padding = new Thickness(14, 0, 14, 14), Child = UI.Col(0, netHead, bars), Margin = new Thickness(0, 16, 0, 0) };
            var sensors = UI.Text("", 12, UI.Red); sensors.Margin = new Thickness(2, 12, 0, 0);
            var col = new StackPanel(); col.Children.Add(g); col.Children.Add(netCard); col.Children.Add(sensors);
            refreshBody = () =>
            {
                netNow.Text = "↓ " + Stats.Rate(DownBps);
                bars.Set(netHist);
                var u = Sensors.InUse;
                sensors.Text = string.Join("   ", u.Select(x => (x.Camera ? "● Camera: " : "● Microphone: ") + x.App));
                var sv = u.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                if (sensors.Visibility != sv) { sensors.Visibility = sv; Relayout(); }
                cpu.SetFraction(stats.Cpu); cpu.Label.Text = (stats.Cpu * 100).ToString("0") + "%";
                ram.SetFraction(stats.MemFrac); ram.Label.Text = stats.MemUsedGb.ToString("0.0") + "G";
                disk.SetFraction(stats.DiskFrac); disk.Label.Text = (stats.DiskFrac * 100).ToString("0") + "%";
                down.Text = "↓ " + Stats.Rate(DownBps); up.Text = "↑ " + Stats.Rate(stats.UpBps);
            };
            return col;
        }

        /// Downloads in progress with their progress bars, then the newest files in Downloads (click to open).
        FrameworkElement DownloadsView()
        {
            var col = new StackPanel();
            var title = UI.Text("Downloads", 17, UI.White, true);
            var openFolder = new Border { CornerRadius = new CornerRadius(14), Background = UI.Br("#2C2C2E"), Padding = new Thickness(12, 5, 12, 5), Cursor = System.Windows.Input.Cursors.Hand, Child = UI.Text("Open folder", 12, UI.White, true) };
            openFolder.MouseLeftButtonUp += (s, e) => { e.Handled = true; Collapse(); FilesWindow.Open(Downloads.Folder); };
            // Clear: empties the island's list (files stay where they are); new downloads show again
            var clear = new Border { CornerRadius = new CornerRadius(14), Background = UI.Br("#2C2C2E"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0), Cursor = System.Windows.Input.Cursors.Hand, Child = UI.Text("Clear", 12, UI.White, true), ToolTip = UI.Tip("Clear this list (your files aren't deleted)") };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(openFolder, Dock.Right); DockPanel.SetDock(clear, Dock.Right);
            head.Children.Add(openFolder); head.Children.Add(clear); head.Children.Add(title);
            col.Children.Add(head);
            var active = new StackPanel(); var recent = new StackPanel(); var picker = new StackPanel { Visibility = Visibility.Collapsed };
            col.Children.Add(active); col.Children.Add(recent); col.Children.Add(picker);
            var updates = new List<Action>();
            string shape = null;

            // ---- Move to…: pick a folder for a finished download, in the island instead of Windows' Save As box ----
            string movePath = null, moveDir = null, movedNote = null, movedTo = null;
            void EndPick() { movePath = null; moveDir = null; picker.Visibility = Visibility.Collapsed; head.Visibility = active.Visibility = recent.Visibility = Visibility.Visible; shape = null; refreshBody?.Invoke(); Dispatcher.BeginInvoke(new Action(Relayout), DispatcherPriority.Loaded); }
            Border FolderRow(string dir, string label, string sub, bool browse)
            {
                var icon = new Image { Width = 26, Height = 26, Source = IconArt.Get(FilesWindow.ArtFor(dir), 64), Margin = new Thickness(0, 0, 12, 0) };
                var name = UI.Text(label, 13, UI.White, true); name.TextTrimming = TextTrimming.CharacterEllipsis;
                var info = UI.Text(sub ?? "", 11.5, UI.Grey); info.TextTrimming = TextTrimming.CharacterEllipsis;
                var row = new DockPanel();
                DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon);
                if (browse)
                {
                    // › looks inside the folder; the row itself moves the file there
                    var into = UI.RoundButton("M9 6l6 6-6 6", "#2C2C2E", UI.Grey, 28, () => { moveDir = dir; ShowPicker(); }, "Choose a folder inside", false, 12);
                    into.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(into, Dock.Right); row.Children.Add(into);
                }
                row.Children.Add(sub == null ? (UIElement)name : UI.Col(1, name, info));
                var b = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 7, 8, 7), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, Child = row, ToolTip = UI.Tip("Move here") };
                b.MouseEnter += (s, e) => b.Background = UI.Br("#161618");
                b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
                b.MouseLeftButtonUp += (s, e) => { e.Handled = true; MoveTo(dir); };
                return b;
            }
            void MoveTo(string dir)
            {
                var from = movePath;
                if (from == null || !File.Exists(from) || !Directory.Exists(dir)) { EndPick(); return; }
                if (string.Equals(System.IO.Path.GetDirectoryName(from)?.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) { EndPick(); return; }
                // never overwrite: "photo.jpg" becomes "photo (2).jpg" if the name is taken
                string baseName = System.IO.Path.GetFileNameWithoutExtension(from), ext = System.IO.Path.GetExtension(from), to = System.IO.Path.Combine(dir, System.IO.Path.GetFileName(from));
                for (int n = 2; File.Exists(to) || Directory.Exists(to); n++) to = System.IO.Path.Combine(dir, $"{baseName} ({n}){ext}");
                try
                {
                    File.Move(from, to);
                    settings.DownloadMoveTargets.RemoveAll(t => string.Equals(t, dir, StringComparison.OrdinalIgnoreCase));
                    settings.DownloadMoveTargets.Insert(0, dir);
                    if (settings.DownloadMoveTargets.Count > 5) settings.DownloadMoveTargets.RemoveRange(5, settings.DownloadMoveTargets.Count - 5);
                    settings.Save();
                    movedNote = $"Moved to {System.IO.Path.GetFileName(dir.TrimEnd('\\'))}"; movedTo = to;
                    if (string.Equals(savedPath, from, StringComparison.OrdinalIgnoreCase)) savedPath = to;
                }
                catch (Exception ex) { movedNote = ex is IOException ? "Couldn't move it: the file is in use" : "Couldn't move it"; movedTo = null; }
                EndPick();
            }
            void ShowPicker()
            {
                picker.Children.Clear();
                head.Visibility = active.Visibility = recent.Visibility = Visibility.Collapsed;
                picker.Visibility = Visibility.Visible;
                var back = UI.RoundButton(moveDir == null ? Glyph.Close : "M15 6l-6 6 6 6", "#2C2C2E", UI.Grey, 30,
                    () => { if (moveDir == null) EndPick(); else { var up = System.IO.Path.GetDirectoryName(moveDir.TrimEnd('\\')); moveDir = up != null && up.Length > 3 ? up : null; ShowPicker(); } },
                    moveDir == null ? "Cancel" : "Back", false, 12);
                back.Margin = new Thickness(0, 0, 12, 0);
                var t1 = UI.Text("Move to", 17, UI.White, true);
                var t2 = UI.Text(System.IO.Path.GetFileName(movePath), 12, UI.Grey); t2.TextTrimming = TextTrimming.CharacterEllipsis;
                var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                DockPanel.SetDock(back, Dock.Left); top.Children.Add(back);
                if (moveDir != null)
                {
                    var here = new Border { CornerRadius = new CornerRadius(14), Background = UI.Br(UI.Cyan), Padding = new Thickness(14, 6, 14, 6), Cursor = System.Windows.Input.Cursors.Hand, Child = UI.Text("Move here", 12, "#000000", true), VerticalAlignment = VerticalAlignment.Center };
                    var target = moveDir; here.MouseLeftButtonUp += (s, e) => { e.Handled = true; MoveTo(target); };
                    DockPanel.SetDock(here, Dock.Right); top.Children.Add(here);
                    t1.Text = System.IO.Path.GetFileName(moveDir.TrimEnd('\\')) is var nm && nm.Length > 0 ? nm : moveDir;
                    t2.Text = "Move " + System.IO.Path.GetFileName(movePath) + " here, or pick a folder inside";
                }
                top.Children.Add(UI.Col(1, t1, t2));
                picker.Children.Add(top);
                var rows = new StackPanel();
                if (moveDir == null)
                {
                    var lastUsed = settings.DownloadMoveTargets.Where(Directory.Exists).Take(3).ToList();
                    if (lastUsed.Count > 0)
                    {
                        var lab = UI.Text("Recent", 12, UI.Grey); lab.Margin = new Thickness(2, 0, 0, 4); rows.Children.Add(lab);
                        foreach (var d in lastUsed) rows.Children.Add(FolderRow(d, System.IO.Path.GetFileName(d.TrimEnd('\\')), System.IO.Path.GetDirectoryName(d.TrimEnd('\\')), true));
                        var lab2 = UI.Text("Places", 12, UI.Grey); lab2.Margin = new Thickness(2, 8, 0, 4); rows.Children.Add(lab2);
                    }
                    foreach (var (d, n) in new[] { (KnownFolders.Desktop, "Desktop"), (KnownFolders.Documents, "Documents"), (KnownFolders.Pictures, "Pictures"), (KnownFolders.Videos, "Videos"), (KnownFolders.Music, "Music") })
                        if (Directory.Exists(d) && !lastUsed.Contains(d, StringComparer.OrdinalIgnoreCase)) rows.Children.Add(FolderRow(d, n, null, true));
                    foreach (var drive in DriveInfo.GetDrives().Where(x => x.IsReady && x.DriveType != DriveType.CDRom))
                        rows.Children.Add(FolderRow(drive.RootDirectory.FullName, string.IsNullOrEmpty(drive.VolumeLabel) ? $"Local Disk ({drive.Name.TrimEnd('\\')})" : $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})", Downloads.Size(drive.AvailableFreeSpace) + " free", true));
                }
                else
                {
                    try
                    {
                        var subs = new DirectoryInfo(moveDir).EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true })
                            .Where(d => (d.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).Take(60).ToList();
                        foreach (var d in subs) rows.Children.Add(FolderRow(d.FullName, d.Name, null, true));
                        if (subs.Count == 0) { var none = UI.Text("No folders inside", 13, UI.Grey); none.HorizontalAlignment = HorizontalAlignment.Center; none.Margin = new Thickness(0, 14, 0, 14); rows.Children.Add(none); }
                    }
                    catch { }
                }
                picker.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
                Dispatcher.BeginInvoke(new Action(Relayout), DispatcherPriority.Loaded);
            }
            clear.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                settings.DownloadsClearedAt = DateTime.Now; settings.Save();
                if (kind == Kind.Saved) transientUntil = DateTime.Now;
                shape = null; refreshBody?.Invoke();
            };
            refreshBody = () =>
            {
                var ds = Downloads.Active;
                string sh = string.Join("|", ds.Select(d => d.Partial)) + "#" + savedPath;
                if (sh != shape)
                {
                    shape = sh; active.Children.Clear(); recent.Children.Clear(); updates.Clear();
                    foreach (var d in ds)
                    {
                        string key = d.Partial;
                        var name = UI.Text(d.Name, 14, UI.White, true);
                        var info = UI.Text("", 12, UI.Grey);
                        var pct = UI.Text("", 20, UI.Cyan, true);
                        var track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = UI.Br("#16323D"), Margin = new Thickness(0, 10, 0, 0) };
                        var fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = UI.Br(UI.Cyan), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
                        track.Child = fill;
                        var badge = UI.Badge(Glyph.Download, "#0E2A36", UI.Cyan, 40, 11, 20); badge.Margin = new Thickness(0, 0, 12, 0);
                        var top = new DockPanel();
                        DockPanel.SetDock(badge, Dock.Left); DockPanel.SetDock(pct, Dock.Right);
                        top.Children.Add(badge); top.Children.Add(pct); top.Children.Add(UI.Col(2, name, info));
                        active.Children.Add(new Border { CornerRadius = new CornerRadius(18), Background = UI.Br("#121214"), Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 8), Child = UI.Col(0, top, track) });
                        updates.Add(() =>
                        {
                            var cur = Downloads.Active.FirstOrDefault(x => x.Partial == key);
                            if (cur == null) return;
                            name.Text = cur.Name;
                            info.Text = cur.Total > 0
                                ? $"{Downloads.Size(cur.Received)} of {Downloads.Size(cur.Total)} · {Stats.Rate(cur.Bps)}" + (cur.Bps > 0 ? " · " + TimeLeft((cur.Total - cur.Received) / cur.Bps) : "")
                                : $"{Downloads.Size(cur.Received)} · {Stats.Rate(cur.Bps)}";
                            pct.Text = cur.Total > 0 ? (cur.Fraction * 100).ToString("0") + "%" : "";
                            fill.Width = cur.Total > 0 ? Math.Max(4, (ExpandedW - 36 - 28) * cur.Fraction) : 0;
                        });
                    }
                    if (movedNote != null)
                    {
                        // "Moved to Documents" with Show, for a few seconds after a move
                        var note = UI.Text(movedNote, 13, movedTo != null ? UI.Green : UI.Orange, true);
                        var nrow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                        if (movedTo != null)
                        {
                            var target = movedTo;
                            var showIt = new Border { CornerRadius = new CornerRadius(12), Background = UI.Br("#2C2C2E"), Padding = new Thickness(12, 4, 12, 4), Cursor = System.Windows.Input.Cursors.Hand, Child = UI.Text("Show", 12, UI.White, true) };
                            showIt.MouseLeftButtonUp += (s, e) => { e.Handled = true; Collapse(); FilesWindow.Open(System.IO.Path.GetDirectoryName(target), target); };
                            DockPanel.SetDock(showIt, Dock.Right); nrow.Children.Add(showIt);
                        }
                        nrow.Children.Add(note);
                        recent.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = UI.Br("#121214"), Padding = new Thickness(14, 9, 10, 9), Margin = new Thickness(0, 0, 0, 8), Child = nrow });
                        var shown = movedNote;
                        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
                        t.Tick += (s, e) => { t.Stop(); if (movedNote == shown) { movedNote = null; shape = null; refreshBody?.Invoke(); } };
                        t.Start();
                    }
                    var cleared = settings.DownloadsClearedAt;
                    var hidden = new HashSet<string>(settings.DownloadsHidden, StringComparer.OrdinalIgnoreCase);
                    var files = Downloads.Recent(5, cleared, hidden);
                    clear.Visibility = files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                    if (files.Count > 0)
                    {
                        var lab = UI.Text("Recent", 12, UI.Grey); lab.Margin = new Thickness(2, ds.Count > 0 ? 6 : 0, 0, 4);
                        recent.Children.Add(lab);
                    }
                    foreach (var f in files)
                    {
                        string path = f.FullName;
                        var icon = new Image { Width = 30, Height = 30, Source = FileIcons.Get(path, 48), Margin = new Thickness(0, 0, 12, 0) };
                        var when = UI.Text(Ago(f.LastWriteTime) + " · " + Downloads.Size(f.Length), 12, UI.Grey);
                        var show = UI.RoundButton("M3 7h6l2 2h10v10H3z", "#2C2C2E", UI.Grey, 30, () => { Collapse(); FilesWindow.Open(System.IO.Path.GetDirectoryName(path), path); }, "Show in folder");
                        // ✕ takes just this one off the list (the file stays)
                        var remove = UI.RoundButton(Glyph.Close, "#2C2C2E", UI.Grey, 30, () =>
                        {
                            if (!settings.DownloadsHidden.Contains(path, StringComparer.OrdinalIgnoreCase)) settings.DownloadsHidden.Add(path);
                            if (settings.DownloadsHidden.Count > 200) settings.DownloadsHidden.RemoveAt(0);
                            settings.Save(); shape = null; refreshBody?.Invoke();
                        }, "Remove from list", false, 12);
                        var move = UI.RoundButton("M3 7h6l2 2h10v10H3zM12 12h5M15 10l2 2-2 2", "#2C2C2E", UI.Grey, 30, () => { movePath = path; moveDir = null; ShowPicker(); }, "Move to…");
                        remove.Margin = new Thickness(6, 0, 0, 0); show.Margin = new Thickness(6, 0, 0, 0); move.Margin = new Thickness(6, 0, 0, 0);
                        var name = UI.Text(f.Name, 13, UI.White, true); name.TextTrimming = TextTrimming.CharacterEllipsis;
                        var row = new DockPanel();
                        DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(remove, Dock.Right); DockPanel.SetDock(show, Dock.Right); DockPanel.SetDock(move, Dock.Right);
                        row.Children.Add(icon); row.Children.Add(remove); row.Children.Add(show); row.Children.Add(move); row.Children.Add(UI.Col(1, name, when));
                        var item = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 7, 8, 7), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, Child = row };
                        item.MouseEnter += (s, e) => item.Background = UI.Br("#161618");
                        item.MouseLeave += (s, e) => item.Background = Brushes.Transparent;
                        item.MouseLeftButtonUp += (s, e) => { e.Handled = true; Collapse(); ShellOps.Open(path); };
                        recent.Children.Add(item);
                    }
                    if (Demo.Has("move") && !demoMoveShown && files.Count > 0) { demoMoveShown = true; var first = files[0].FullName; Dispatcher.BeginInvoke(new Action(() => { movePath = first; moveDir = null; ShowPicker(); }), DispatcherPriority.ApplicationIdle); }
                    if (ds.Count == 0 && files.Count == 0)
                    {
                        // empty: a small centred icon and two words
                        var empty = UI.Col(8, UI.Icon(Glyph.Download, UI.Grey, 22, 2), UI.Text("No downloads", 13, UI.Grey));
                        foreach (FrameworkElement c in empty.Children) c.HorizontalAlignment = HorizontalAlignment.Center;
                        empty.HorizontalAlignment = HorizontalAlignment.Center; empty.Margin = new Thickness(0, 18, 0, 22);
                        recent.Children.Add(empty);
                    }
                    Relayout();
                }
                foreach (var u in updates) u();
            };
            return col;
        }

        static string TimeLeft(double sec) { if (sec < 60) return (int)sec + " s left"; if (sec < 3600) return (int)(sec / 60) + " min left"; return $"{(int)(sec / 3600)} h {(int)(sec % 3600 / 60)} min left"; }
        internal static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            if (d.TotalMinutes < 1) return "Just now";
            if (d.TotalHours < 1) return (int)d.TotalMinutes + " min ago";
            if (t.Date == DateTime.Today) return "Today, " + UI.Clock(t);
            if (t.Date == DateTime.Today.AddDays(-1)) return "Yesterday, " + UI.Clock(t);
            return t.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
        }

        FrameworkElement BatteryView()
        {
            var big = UI.Text("", 44, UI.Green, true);
            var status = UI.Text("", 13, UI.Grey);
            var info = UI.Col(0, status, big); info.VerticalAlignment = VerticalAlignment.Center;
            var shell = new Border { Width = 150, Height = 58, CornerRadius = new CornerRadius(14), BorderBrush = UI.Br("#2C3A2F"), BorderThickness = new Thickness(2), Padding = new Thickness(5) };
            var level = new Border { CornerRadius = new CornerRadius(9), Background = UI.Br(UI.Green), HorizontalAlignment = HorizontalAlignment.Left };
            shell.Child = level;
            var d = new DockPanel();
            DockPanel.SetDock(shell, Dock.Right); d.Children.Add(shell); d.Children.Add(info);
            refreshBody = () =>
            {
                big.Text = Power.Percent + "%";
                string col = Power.Percent <= 20 && !Power.OnAc ? UI.Red : UI.Green;
                big.Foreground = UI.Br(col); level.Background = UI.Br(col);
                level.Width = Math.Max(10, 136 * Power.Percent / 100.0);
                if (!Power.HasBattery) status.Text = "Plugged in";
                else if (Power.Charging) status.Text = "Charging";
                else if (Power.OnAc) status.Text = "Plugged in · not charging";
                else status.Text = Power.SecondsLeft > 0 ? $"On battery · about {Power.SecondsLeft / 3600}h {Power.SecondsLeft % 3600 / 60}m left" : "On battery";
            };
            return d;
        }

        // ---------- helpers ----------
        void Animate(double w, double h, double radius)
        {
            pill.CornerRadius = new CornerRadius(radius);
            bool reduce = !SystemParameters.ClientAreaAnimation;
            if (reduce) { pill.BeginAnimation(WidthProperty, null); pill.BeginAnimation(HeightProperty, null); pill.Width = w; pill.Height = h; return; }
            // Grow with a soft spring overshoot; shrink quickly with no bounce.
            bool grow = w * h >= pill.ActualWidth * pill.ActualHeight;
            IEasingFunction ease = grow ? new BackEase { Amplitude = 0.18, EasingMode = EasingMode.EaseOut } : new QuinticEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(grow ? 300 : 240);
            pill.BeginAnimation(WidthProperty, new DoubleAnimation(w, dur) { EasingFunction = ease });
            pill.BeginAnimation(HeightProperty, new DoubleAnimation(h, dur) { EasingFunction = ease });
        }

        static string Fmt(int sec) { if (sec < 0) sec = 0; return sec >= 3600 ? $"{sec / 3600}:{sec % 3600 / 60:00}:{sec % 60:00}" : $"{sec / 60}:{sec % 60:00}"; }
    }

    /// A row of thin bars (the network graph); the newest few are bright.
    internal class NetBars : Grid
    {
        readonly List<Border> bars = new List<Border>();
        public NetBars(int n)
        {
            Height = 56;
            for (int i = 0; i < n; i++)
            {
                ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var b = new Border { CornerRadius = new CornerRadius(2), Background = UI.Br("#1E4D2B"), VerticalAlignment = VerticalAlignment.Bottom, Height = 3, Margin = new Thickness(1.5, 0, 1.5, 0) };
                SetColumn(b, i); Children.Add(b); bars.Add(b);
            }
        }
        public void Set(IList<double> values)
        {
            double max = Math.Max(64 * 1024, values.Count > 0 ? values.Max() : 1);
            int off = bars.Count - values.Count;
            for (int i = 0; i < bars.Count; i++)
            {
                double v = i >= off ? values[i - off] : 0;
                bars[i].Height = Math.Max(3, 56 * v / max);
                bars[i].Background = UI.Br(i >= bars.Count - 6 ? UI.Green : "#1E4D2B");
            }
        }
    }

    /// Four equal columns.
    internal class UniformGrid4 : Grid
    {
        public UniformGrid4(params FrameworkElement[] items)
        {
            for (int i = 0; i < items.Length; i++)
            {
                ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                items[i].HorizontalAlignment = HorizontalAlignment.Center;
                SetColumn(items[i], i); Children.Add(items[i]);
            }
        }
    }
}
