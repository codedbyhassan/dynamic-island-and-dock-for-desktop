using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Windows.Devices.Radios;

namespace Island
{
    /// Control centre: opens right above the status button, with Wi-Fi and Bluetooth pages.
    internal class PanelWindow : Window
    {
        const double W = 340, Gap = 10, Pad = 12;
        const string Plane = "M10 3.5a2 2 0 0 1 4 0V9l7 4v2l-7-2v4.5l2.5 2V21L12 20l-4.5 1v-1.5l2.5-2V13l-7 2v-2l7-4z",
            Leaf = "M5 19c0-8 5-13 15-14-1 10-6 15-14 15M5 19l7-7", Hotspot = "M12 13a1 1 0 1 0 0-2 1 1 0 0 0 0 2zM8.5 15.5a5 5 0 0 1 0-7M15.5 8.5a5 5 0 0 1 0 7M5.6 18.4a9 9 0 0 1 0-12.8M18.4 5.6a9 9 0 0 1 0 12.8",
            Cast = "M3 8V6a1 1 0 0 1 1-1h16a1 1 0 0 1 1 1v12a1 1 0 0 1-1 1h-6M3 12a7 7 0 0 1 7 7M3 16a3 3 0 0 1 3 3M3 19h.01",
            Share = "M18 8a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM6 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM18 22a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM8.6 13.5l6.8 4M15.4 6.5l-6.8 4",
            Captions = "M3 6h18v12H3zM7 11h3M7 14h6M14 11h3M16 14h1", Access = "M12 4a2 2 0 1 0 0 .01M5 8l7 1.5L19 8M12 9.5V14l-3 6M12 14l3 6",
            PowerG = "M12 3v9M6.3 6.3a8 8 0 1 0 11.4 0", SignOutG = "M15 4h4v16h-4M10 8l-4 4 4 4M6 12h10", CheckG = "M5 12l5 5 9-10",
            Chevron = "M9 6l6 6-6 6", Back = "M15 6l-6 6 6 6", LockG = "M7 11h10v9H7zM9 11V8a3 3 0 0 1 6 0v3";

        readonly Stats stats; readonly Media media;
        readonly Grid pages = new Grid();
        readonly ScrollViewer mainPage, wifiPage, btPage, soundPage, powerPage, calPage;
        DateTime calMonth = DateTime.Today; TextBlock calTitle; System.Windows.Controls.Primitives.UniformGrid calGrid;
        DateTime hiddenAt = DateTime.MinValue;
        public bool StayOpen;
        Rect anchor;

        // main page refs
        WideTile wifiTile, btTile, muteTile, darkTile;
        SmallTile airTile, saverTile, nightTile, dndTile, hotTile, micTile;
        TextBlock outName;
        // sound page refs
        StackPanel outList, inList; Switch soundSwitch;
        PillSlider bright, volume; FrameworkElement brightRow; TextBlock brightPct, volPct;
        TextBlock headDate, dayName, dayNum, month, battPct, battStatus, battTime, ipText, down, up;
        readonly Border[] battCells = new Border[4];
        TextBlock battUse, battLeft, battLeftCap, battHealth, battNote; Border battWear, battCard; WrapPanel trayRow; Border trayCard;
        Ring cpu, ram, disk;
        Border mediaCard, mediaArt; TextBlock mediaTitle, mediaSub; Border mediaPlay; string mediaKey;

        // wifi page refs
        StackPanel wifiList; TextBlock wifiStatus; Switch wifiSwitch;
        // bt page refs
        StackPanel btPaired, btNearby; TextBlock btStatus; Switch btSwitch;

        public PanelWindow(Stats stats, Media media)
        {
            this.stats = stats; this.media = media;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; Width = W; SizeToContent = SizeToContent.Height;
            Title = "Control centre";
            MaxHeight = SystemParameters.WorkArea.Height - 24;

            mainPage = Scroll(BuildMain());
            wifiPage = Scroll(BuildWifi());
            btPage = Scroll(BuildBt());
            soundPage = Scroll(BuildSound());
            powerPage = Scroll(BuildPower());
            calPage = Scroll(BuildCalendar()); pages.Children.Add(calPage);
            pages.Children.Add(mainPage); pages.Children.Add(wifiPage); pages.Children.Add(btPage); pages.Children.Add(soundPage); pages.Children.Add(powerPage);
            Content = pages;
            ShowPage(mainPage);
            Deactivated += (s, e) => { if (StayOpen) return; AnimateOut(); hiddenAt = DateTime.Now; };
            SizeChanged += (s, e) => Place();
        }

        static ScrollViewer Scroll(UIElement c) => new ScrollViewer { Content = c, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        void ShowPage(ScrollViewer p)
        {
            var current = pages.Children.OfType<ScrollViewer>().FirstOrDefault(s => s.Visibility == Visibility.Visible);
            foreach (ScrollViewer s in pages.Children) s.Visibility = s == p ? Visibility.Visible : Visibility.Collapsed;
            p.ScrollToTop();
            if (current == null || current == p || !IsVisible || !SystemParameters.ClientAreaAnimation) return;
            // slide in from the side it comes from: sub-pages from the right, back to the main page from the left
            double from = p == mainPage ? -28 : 28;
            var t = new TranslateTransform(from, 0); p.RenderTransform = t;
            var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
            p.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        }

        /// Pop up from the status button: rise, fade and grow slightly.
        void AnimateIn()
        {
            if (!SystemParameters.ClientAreaAnimation) { pages.RenderTransform = null; pages.Opacity = 1; return; }
            var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(280);
            var move = new TranslateTransform(0, 18);
            var scale = new ScaleTransform(0.96, 0.96);
            pages.RenderTransformOrigin = new Point(1, 1); // grows out of the bottom-right corner, where the button is
            pages.RenderTransform = new TransformGroup { Children = { scale, move } };
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, dur) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, dur) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, dur) { EasingFunction = ease });
            pages.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        }

        /// Sink back towards the button, then hide.
        void AnimateOut()
        {
            if (!SystemParameters.ClientAreaAnimation || !IsVisible) { Hide(); return; }
            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var dur = TimeSpan.FromMilliseconds(150);
            var move = new TranslateTransform();
            pages.RenderTransform = move;
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 12, dur) { EasingFunction = ease });
            var fade = new DoubleAnimation(0, dur) { EasingFunction = ease };
            fade.Completed += (s, e) => { if (pages.Opacity < 0.05) Hide(); };
            pages.BeginAnimation(OpacityProperty, fade);
        }

        // ================= main page =================
        UIElement BuildMain()
        {
            headDate = UI.Text("", 12, UI.Grey);
            var header = new DockPanel();
            var gear = UI.RoundButton(Glyph.Gear, "#00000000", UI.Grey, 26, () => { Hide(); SettingsWindow.Open(); }, "Island & Dock settings", false, 14);
            gear.Margin = new Thickness(6, 0, -4, 0);
            DockPanel.SetDock(gear, Dock.Right); header.Children.Add(gear);
            DockPanel.SetDock(headDate, Dock.Right); header.Children.Add(headDate);
            header.Children.Add(UI.Text("Control Centre", 15, UI.White, true));

            wifiTile = new WideTile(Glyph.Wifi, "Wi-Fi", UI.Blue, true);
            btTile = new WideTile(Glyph.Bluetooth, "Bluetooth", UI.Blue, true);
            muteTile = new WideTile(Glyph.Mute, "Mute", UI.Red, false);
            darkTile = new WideTile(Glyph.Moon, "Dark mode", UI.Purple, false);
            wifiTile.Toggled = async on => { await Radios.Set(RadioKind.WiFi, on); RefreshTiles(); };
            btTile.Toggled = async on => { await Radios.Set(RadioKind.Bluetooth, on); RefreshTiles(); };
            muteTile.Toggled = on => { Audio.Muted = on; RefreshTiles(); };
            darkTile.Toggled = on => { Theme.SetDark(on); RefreshTiles(); };
            wifiTile.Opened = () => { ShowPage(wifiPage); _ = LoadWifi(); };
            btTile.Opened = () => { ShowPage(btPage); _ = LoadBt(false); };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition());
            Place(grid, wifiTile, 0, 0); Place(grid, btTile, 0, 1); Place(grid, muteTile, 1, 0); Place(grid, darkTile, 1, 1);

            bright = new PillSlider(Glyph.Sun) { Height = 28 };
            brightPct = UI.Text("", 11, UI.Grey);
            bright.Changed += v => brightPct.Text = Math.Round(v * 100) + "%";
            bright.Committed += v => Brightness.Set((int)Math.Round(v * 100));
            volume = new PillSlider(Glyph.Speaker) { Height = 28 };
            volPct = UI.Text("", 11, UI.Grey);
            volume.Changed += v => { Audio.Volume = v; volPct.Text = Math.Round(v * 100) + "%"; };
            brightRow = Labeled("Display", brightPct, bright);
            // output device: opens the sound page to pick speakers / headphones / microphone
            outName = UI.Text("", 11, UI.Grey);
            var outIcon = UI.Icon(Glyph.Speaker, UI.Grey, 12); outIcon.Margin = new Thickness(0, 0, 6, 0); outIcon.VerticalAlignment = VerticalAlignment.Center;
            var outCh = UI.Icon(Chevron, UI.Grey, 11); outCh.VerticalAlignment = VerticalAlignment.Center;
            var outDp = new DockPanel();
            DockPanel.SetDock(outIcon, Dock.Left); DockPanel.SetDock(outCh, Dock.Right);
            outDp.Children.Add(outIcon); outDp.Children.Add(outCh); outDp.Children.Add(outName);
            var outRow = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, -4, 0, 0), Background = UI.Br("#00000000"), Cursor = Cursors.Hand, Child = outDp };
            outRow.MouseEnter += (s, e) => outRow.Background = UI.Br("#14FFFFFF"); outRow.MouseLeave += (s, e) => outRow.Background = UI.Br("#00000000");
            outRow.MouseLeftButtonUp += (s, e) => { ShowPage(soundPage); LoadSound(); };
            var sliders = Card(Stack(Gap, brightRow, Labeled("Sound", volPct, volume), outRow));

            // compact toggles, like Windows' quick settings
            airTile = new SmallTile(Plane, "Airplane", UI.Orange);
            saverTile = new SmallTile(Leaf, "Energy saver", UI.Green);
            nightTile = new SmallTile(Glyph.Sun, "Night light", UI.Orange);
            dndTile = new SmallTile(Glyph.Moon, "Focus", UI.Purple);
            hotTile = new SmallTile(Hotspot, "Hotspot", UI.Blue);
            micTile = new SmallTile(Glyph.Mic, "Mic", UI.Red);
            airTile.Toggled = async on => { await QuickSettings.SetAirplane(on); RefreshTiles(); };
            saverTile.Toggled = on =>
            {
                if (QuickSettings.EnergySaver == null) { Hide(); Run("ms-settings:batterysaver"); return; }
                QuickSettings.SetEnergySaver(on); RefreshTilesSoon();
            };
            nightTile.Toggled = on => { if (!QuickSettings.SetNightLight(on)) { Hide(); Run("ms-settings:nightlight"); } RefreshTilesSoon(); };
            dndTile.Toggled = on => { var st = Settings.Current; if (st == null) return; st.DoNotDisturb = on; st.Save(); RefreshTiles(); };
            hotTile.Toggled = async on => { if (!await QuickSettings.SetHotspot(on)) { Hide(); Run("ms-settings:network-mobilehotspot"); } RefreshTiles(); };
            micTile.Toggled = on => { AudioDevices.MicMuted = !on; RefreshTiles(); };
            var quick = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
            foreach (var t in new FrameworkElement[] {
                airTile, saverTile, nightTile, dndTile, hotTile, micTile,
                SmallTile.Launcher(Cast, "Cast", () => { Hide(); Native.SendKeys(0x5B, 0x4B); }),
                SmallTile.Launcher(Share, "Nearby", () => { Hide(); Run("ms-settings:crossdevice"); }),
                SmallTile.Launcher(Captions, "Captions", () => { Hide(); Native.SendKeys(0x5B, 0x11, 0x4C); }),
                SmallTile.Launcher(Access, "Accessibility", () => { Hide(); Run("ms-settings:easeofaccess"); }),
                SmallTile.Launcher(Glyph.Wifi, "Network", () => { Hide(); Run("ms-settings:network"); }),
                SmallTile.Launcher(Glyph.Battery, "Power", () => { Hide(); Run("ms-settings:powersleep"); }) })
                quick.Children.Add(t);

            // now playing
            mediaArt = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(10), Background = UI.Br(UI.Purple), ClipToBounds = true };
            mediaTitle = UI.Text("", 13, UI.White, true); mediaSub = UI.Text("", 11, UI.Grey);
            var mInfo = Stack(1, mediaTitle, mediaSub); mInfo.VerticalAlignment = VerticalAlignment.Center; mInfo.Margin = new Thickness(10, 0, 8, 0);
            mediaPlay = UI.RoundButton(Glyph.Pause, UI.White, "#000", 34, media.Toggle, "Play / pause", true, 14);
            var mBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            mBtns.Children.Add(UI.RoundButton(Glyph.Prev, "#00000000", UI.White, 28, media.Prev, "Previous", true, 14));
            mBtns.Children.Add(mediaPlay);
            mBtns.Children.Add(UI.RoundButton(Glyph.Next, "#00000000", UI.White, 28, media.Next, "Next", true, 14));
            var mRow = new DockPanel();
            DockPanel.SetDock(mediaArt, Dock.Left); DockPanel.SetDock(mBtns, Dock.Right);
            mRow.Children.Add(mediaArt); mRow.Children.Add(mBtns); mRow.Children.Add(mInfo);
            mediaCard = Card(Stack(8, SectionLabel("Now playing"), mRow));

            // date + battery
            dayName = UI.Text("", 11, "#FFFFFF", true); dayNum = UI.Text("", 30, "#FFFFFF", true); month = UI.Text("", 11, "#E6FFFFFF");
            var dateTile = new Border { Height = 118, CornerRadius = new CornerRadius(18), Background = UI.Br(UI.Blue), Padding = new Thickness(Pad), Margin = new Thickness(0, 0, Gap / 2, 0), Child = Stack(2, dayName, dayNum, month), Cursor = Cursors.Hand, ToolTip = "Calendar" };
            dateTile.MouseLeftButtonUp += (s, e) => { calMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); FillCalendar(); ShowPage(calPage); };
            battPct = UI.Text("", 20, "#111111", true); battStatus = UI.Text("", 10, "#3C3C43", true); battTime = UI.Text("", 10, "#3C3C43");
            var cells = new Grid { Height = 24, Margin = new Thickness(0, 6, 0, 6) };
            for (int i = 0; i < 4; i++)
            {
                cells.ColumnDefinitions.Add(new ColumnDefinition());
                var bg = new Border { CornerRadius = new CornerRadius(6), Background = UI.Br("#D9D9DE"), Margin = new Thickness(i == 0 ? 0 : 2, 0, i == 3 ? 0 : 2, 0), ClipToBounds = true };
                battCells[i] = new Border { Background = UI.Br("#1F8A3B"), VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(6) };
                bg.Child = battCells[i]; Grid.SetColumn(bg, i); cells.Children.Add(bg);
            }
            var bStack = new StackPanel(); bStack.Children.Add(battPct); bStack.Children.Add(cells); bStack.Children.Add(battStatus); bStack.Children.Add(battTime);
            var battTile = new Border { Height = 118, CornerRadius = new CornerRadius(18), Background = UI.Br(UI.White), Padding = new Thickness(Pad), Margin = new Thickness(Gap / 2, 0, 0, 0), Child = bStack };
            var tiles = new Grid();
            tiles.ColumnDefinitions.Add(new ColumnDefinition()); tiles.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(battTile, 1); tiles.Children.Add(dateTile); tiles.Children.Add(battTile);

            // what the battery itself reports: power in use, time left from the real drain, and wear
            Stat(out battUse, out var useCap); Stat(out battLeft, out battLeftCap); Stat(out battHealth, out var healthCap);
            useCap.Text = "Using"; healthCap.Text = "Health";
            var statsRow = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0, 6, 0, 0) };
            statsRow.Children.Add(Stack(1, battUse, useCap)); statsRow.Children.Add(Stack(1, battLeft, battLeftCap)); statsRow.Children.Add(Stack(1, battHealth, healthCap));
            battWear = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = UI.Br(UI.Green), HorizontalAlignment = HorizontalAlignment.Left };
            var wearTrack = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = UI.Br(UI.Track), Margin = new Thickness(0, 10, 0, 6), Child = battWear };
            battNote = Info("", 11);
            battCard = Card(Stack(0, SectionLabel("Battery"), statsRow, wearTrack, battNote));
            battCard.Visibility = Visibility.Collapsed;

            trayRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            trayCard = Card(Stack(0, SectionLabel("Running in the background"), trayRow), new Thickness(Pad, Pad, Pad, Pad - 6));
            trayCard.Visibility = Visibility.Collapsed;

            // system
            cpu = new Ring(42, 5, UI.Yellow, UI.Track, 10); ram = new Ring(42, 5, UI.Purple, UI.Track, 10); disk = new Ring(42, 5, UI.Cyan, UI.Track, 10);
            down = UI.Text("", 11, UI.Green); up = UI.Text("", 11, UI.Cyan);
            var net = Stack(4, down, up); net.VerticalAlignment = VerticalAlignment.Center;
            ipText = UI.Text("", 11, UI.Grey);
            var sys = Card(Stack(8, new UniformGrid4(Cell(cpu, "CPU"), Cell(ram, "RAM GB"), Cell(disk, "Disk"), net), ipText));

            var actions = Card(new UniformGrid4(
                ActionButton(Glyph.Snip, "Snip", () => { Hide(); Native.SendKeys(0x5B, 0x10, 0x53); }),
                ActionButton(Glyph.Gear, "Settings", () => { Hide(); Run("ms-settings:"); }),
                ActionButton(Glyph.Chart, "Tasks", () => { Hide(); Run("taskmgr.exe"); }),
                ActionButton(PowerG, "Power", () => { ShowPage(powerPage); })));

            return Stack(Gap, Card(header, new Thickness(Pad + 2, 10, Pad + 2, 10)), Card(grid, new Thickness(8)), Card(quick, new Thickness(6, 10, 6, 2)), sliders, trayCard, mediaCard, tiles, battCard, sys, actions);
        }

        // ---- background apps (the tray) ----
        void RefreshTray()
        {
            var apps = TrayApps.Running();
            trayRow.Children.Clear();
            trayCard.Visibility = apps.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            foreach (var a in apps)
            {
                var app = a;
                var box = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Background = UI.Br(UI.Track), Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand, ToolTip = app.Tip };
                box.Child = app.Icon != null ? new Image { Source = app.Icon, Width = 20, Height = 20 } : (UIElement)UI.Icon(Glyph.Windows, UI.Grey, 16);
                System.Windows.Automation.AutomationProperties.SetName(box, app.Tip);
                box.MouseEnter += (s, e) => box.Background = UI.Br("#3A3A3C"); box.MouseLeave += (s, e) => box.Background = UI.Br(UI.Track);
                box.MouseLeftButtonUp += (s, e) => { Hide(); TrayApps.Open(app); };
                var m = new ContextMenu();
                var open = new MenuItem { Header = "Open " + app.Tip }; open.Click += (s, e) => { Hide(); TrayApps.Open(app); };
                var loc = new MenuItem { Header = "Open file location" }; loc.Click += (s, e) => { Hide(); TrayApps.Reveal(app); };
                m.Items.Add(open); m.Items.Add(loc);
                box.ContextMenu = m;
                trayRow.Children.Add(box);
            }
        }

        static void Stat(out TextBlock value, out TextBlock caption)
        {
            value = UI.Text("", 15, UI.White, true);
            caption = UI.Text("", 10, UI.Grey);
        }

        void RefreshBattery()
        {
            BatteryInfo.Refresh();
            if (!BatteryInfo.Valid || !Power.HasBattery) { battCard.Visibility = Visibility.Collapsed; return; }
            battCard.Visibility = Visibility.Visible;
            int rate = BatteryInfo.RateMW, secs = BatteryInfo.SecondsLeft, health = BatteryInfo.HealthPct;
            battUse.Text = rate == 0 ? (Power.OnAc ? "Plugged in" : "—") : Math.Abs(rate / 1000.0).ToString("0.0") + " W";
            battUse.Foreground = UI.Br(rate > 0 ? UI.Green : Math.Abs(rate) > 20000 ? UI.Orange : UI.White);
            battLeftCap.Text = rate > 0 ? "Until full" : "Time left";
            battLeft.Text = secs < 0 ? "—" : BatteryInfo.Duration(secs);
            battLeft.Foreground = UI.Br(rate < 0 && secs >= 0 && secs < 1200 ? UI.Red : UI.White);
            battHealth.Text = health < 0 ? "—" : health + "%";
            battHealth.Foreground = UI.Br(health >= 80 ? UI.Green : health >= 60 ? UI.Yellow : UI.Orange);
            battWear.Width = Math.Max(4, (W - 2 * Pad - 2) * Math.Max(0, Math.Min(100, health)) / 100.0);
            battWear.Background = battHealth.Foreground;
            string note = BatteryInfo.Wh(BatteryInfo.RemainingMWh) + " left of " + BatteryInfo.Wh(BatteryInfo.FullMWh) + " when full";
            if (BatteryInfo.DesignMWh > 0) note += " (" + BatteryInfo.Wh(BatteryInfo.DesignMWh) + " when new).";
            if (health >= 0 && health < 60) note += " The battery is worn, so it drains faster and can drop suddenly near the end. A replacement would bring the time back.";
            battNote.Text = note;
        }

        static void Place(Grid g, FrameworkElement e, int r, int c) { Grid.SetRow(e, r); Grid.SetColumn(e, c); e.Margin = new Thickness(4); g.Children.Add(e); }

        // ================= Wi-Fi page =================
        UIElement BuildWifi()
        {
            wifiSwitch = new Switch();
            wifiSwitch.Changed = async on => { await Radios.Set(RadioKind.WiFi, on); await System.Threading.Tasks.Task.Delay(on ? 2500 : 300); _ = LoadWifi(); };
            wifiStatus = UI.Text("", 11, UI.Grey); wifiStatus.TextWrapping = TextWrapping.Wrap; wifiStatus.TextTrimming = TextTrimming.None;
            wifiList = new StackPanel();
            var links = new StackPanel { Orientation = Orientation.Horizontal };
            links.Children.Add(Pill("Scan again", () => _ = LoadWifi()));
            links.Children.Add(Pill("Network settings", () => { Hide(); Run("ms-settings:network-wifi"); }, 8));
            return Stack(Gap, PageHeader("Wi-Fi", wifiSwitch), Card(Stack(6, wifiStatus, ListScroll(wifiList))), links);
        }

        async System.Threading.Tasks.Task LoadWifi()
        {
            bool? on = Radios.IsOn(RadioKind.WiFi);
            wifiSwitch.Set(on == true);
            wifiList.Children.Clear();
            if (on == false) { wifiStatus.Text = "Wi-Fi is off."; return; }
            wifiStatus.Text = "Looking for networks…";
            var quick = await Wifi.Scan(false);
            if (quick.Count > 0)
            {
                wifiSwitch.Set(true); wifiList.Children.Clear();
                foreach (var q in quick) wifiList.Children.Add(NetworkRow(q));
                wifiStatus.Text = "Refreshing…";
            }
            var nets = await Wifi.Scan();
            wifiList.Children.Clear();
            if (nets.Count == 0)
            {
                wifiStatus.Text = Wifi.Error ?? "No networks found. If this keeps happening, turn on Location for desktop apps (Settings › Privacy › Location) — Windows needs it to list Wi-Fi networks.";
                wifiList.Children.Add(Pill("Open location settings", () => { Hide(); Run("ms-settings:privacy-location"); }));
                return;
            }
            wifiSwitch.Set(true);
            var cur = nets.FirstOrDefault(n => n.Connected);
            wifiStatus.Text = cur != null ? "Connected to " + cur.Ssid + (Wifi.LocalIp() is string ip ? " · " + ip : "") : nets.Count + " networks nearby";
            foreach (var n in nets) wifiList.Children.Add(NetworkRow(n));
        }

        FrameworkElement NetworkRow(WifiNet n)
        {
            var name = UI.Text(n.Ssid, 13, UI.White, n.Connected);
            var sub = UI.Text(n.Connected ? "Connected" : n.Saved ? "Saved" : n.Secure ? "Secured" : "Open", 10, n.Connected ? UI.Green : UI.Grey);
            var texts = Stack(0, name, sub); texts.Margin = new Thickness(10, 0, 0, 0); texts.VerticalAlignment = VerticalAlignment.Center;
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (n.Secure) right.Children.Add(UI.Icon(LockG, UI.Grey, 13));
            var top = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var bars = Bars(n.Bars);
            DockPanel.SetDock(bars, Dock.Left); DockPanel.SetDock(right, Dock.Right);
            top.Children.Add(bars); top.Children.Add(right); top.Children.Add(texts);

            var detail = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 4) };
            var msg = UI.Text("", 11, UI.Red); msg.TextWrapping = TextWrapping.Wrap; msg.TextTrimming = TextTrimming.None;
            var row = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 2, 0, 2), Background = UI.Br(n.Connected ? "#1A0A84FF" : "#00000000"), Child = Stack(0, top, detail) };
            row.MouseEnter += (s, e) => { if (!n.Connected) row.Background = UI.Br("#14FFFFFF"); };
            row.MouseLeave += (s, e) => { if (!n.Connected) row.Background = UI.Br("#00000000"); };

            async void DoConnect(string pw)
            {
                msg.Foreground = UI.Br(UI.Grey); msg.Text = "Connecting…"; msg.Visibility = Visibility.Visible;
                var err = await Wifi.Connect(n, pw);
                if (err == null) { msg.Foreground = UI.Br(UI.Green); msg.Text = "Connected."; await System.Threading.Tasks.Task.Delay(800); _ = LoadWifi(); RefreshTiles(); }
                else { msg.Foreground = UI.Br(UI.Red); msg.Text = err; if (err.StartsWith("Wrong") || (n.Secure && pw == null)) ShowPassword(); }
            }
            void ShowPassword()
            {
                detail.Children.Clear();
                var pb = new PasswordBox { Background = UI.Br(UI.Track), Foreground = UI.Br(UI.White), CaretBrush = UI.Br(UI.White), BorderThickness = new Thickness(0), Padding = new Thickness(10, 7, 10, 7), FontSize = 13, FontFamily = UI.Font };
                var tb = new TextBox { Background = UI.Br(UI.Track), Foreground = UI.Br(UI.White), CaretBrush = UI.Br(UI.White), BorderThickness = new Thickness(0), Padding = new Thickness(10, 7, 10, 7), FontSize = 13, FontFamily = UI.Font, Visibility = Visibility.Collapsed };
                var boxHost = new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = new Grid { Children = { pb, tb } } };
                var show = new CheckBox { Content = UI.Text("Show password", 11, UI.Grey), Margin = new Thickness(0, 6, 0, 0) };
                show.Checked += (s, e) => { tb.Text = pb.Password; tb.Visibility = Visibility.Visible; pb.Visibility = Visibility.Collapsed; };
                show.Unchecked += (s, e) => { pb.Password = tb.Text; pb.Visibility = Visibility.Visible; tb.Visibility = Visibility.Collapsed; };
                string Pw() => show.IsChecked == true ? tb.Text : pb.Password;
                var go = Pill("Connect", () => { if (Pw().Length > 0) DoConnect(Pw()); }, 0, UI.Blue);
                var cancel = Pill("Cancel", () => detail.Visibility = Visibility.Collapsed, 8);
                var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) }; btns.Children.Add(go); btns.Children.Add(cancel);
                pb.KeyDown += (s, e) => { if (e.Key == Key.Enter && Pw().Length > 0) DoConnect(Pw()); };
                tb.KeyDown += (s, e) => { if (e.Key == Key.Enter && Pw().Length > 0) DoConnect(Pw()); };
                detail.Children.Add(UI.Text("Password for " + n.Ssid, 11, UI.Grey));
                boxHost.Margin = new Thickness(0, 6, 0, 0);
                detail.Children.Add(boxHost); detail.Children.Add(show); detail.Children.Add(btns); detail.Children.Add(msg);
                detail.Visibility = Visibility.Visible;
                pb.Focus();
            }

            top.MouseLeftButtonUp += (s, e) =>
            {
                if (detail.Visibility == Visibility.Visible) { detail.Visibility = Visibility.Collapsed; return; }
                detail.Children.Clear();
                if (n.Connected)
                {
                    detail.Children.Add(UI.Text("Signal " + n.Bars + "/4" + (Wifi.LocalIp() is string ip ? " · IP " + ip : ""), 11, UI.Grey));
                    var b = Pill("Disconnect", async () => { Wifi.Disconnect(); await System.Threading.Tasks.Task.Delay(800); _ = LoadWifi(); }, 0, UI.Red);
                    b.Margin = new Thickness(0, 8, 0, 0); b.HorizontalAlignment = HorizontalAlignment.Left;
                    detail.Children.Add(b);
                    detail.Visibility = Visibility.Visible;
                }
                else if (n.Secure && !n.Saved) ShowPassword();
                else { detail.Children.Add(msg); detail.Visibility = Visibility.Visible; DoConnect(null); }
            };
            return row;
        }

        static FrameworkElement Bars(int n)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Width = 22, Height = 14 };
            for (int i = 1; i <= 4; i++)
                sp.Children.Add(new Border { Width = 3.5, Height = 3 + i * 2.6, Margin = new Thickness(i == 1 ? 0 : 1.8, 0, 0, 0), CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Bottom, Background = UI.Br(i <= n ? UI.White : "#48484A") });
            return sp;
        }

        // ================= Bluetooth page =================
        UIElement BuildBt()
        {
            btSwitch = new Switch();
            btSwitch.Changed = async on => { await Radios.Set(RadioKind.Bluetooth, on); await System.Threading.Tasks.Task.Delay(800); _ = LoadBt(false); };
            btStatus = UI.Text("", 11, UI.Grey); btStatus.TextWrapping = TextWrapping.Wrap; btStatus.TextTrimming = TextTrimming.None;
            btPaired = new StackPanel(); btNearby = new StackPanel();
            var nearbyHead = new DockPanel();
            var scan = Pill("Scan", () => _ = LoadBt(true));
            DockPanel.SetDock(scan, Dock.Right); nearbyHead.Children.Add(scan); nearbyHead.Children.Add(SectionLabel("Nearby devices"));
            var note = UI.Text("Headphones and speakers you've paired reconnect on their own when you switch them on. Use Bluetooth settings to connect one manually or pair a device that needs a PIN.", 10, UI.Grey);
            note.TextWrapping = TextWrapping.Wrap; note.TextTrimming = TextTrimming.None;
            var links = new StackPanel { Orientation = Orientation.Horizontal };
            links.Children.Add(Pill("Bluetooth settings", () => { Hide(); Run("ms-settings:bluetooth"); }));
            return Stack(Gap, PageHeader("Bluetooth", btSwitch), Card(Stack(6, btStatus, SectionLabel("My devices"), ListScroll(btPaired, 200))), Card(Stack(6, nearbyHead, ListScroll(btNearby, 200))), Card(note), links);
        }

        async System.Threading.Tasks.Task LoadBt(bool scanNearby)
        {
            bool? on = Radios.IsOn(RadioKind.Bluetooth);
            btSwitch.Set(on == true);
            if (on == false) { btStatus.Text = "Bluetooth is off."; btPaired.Children.Clear(); btNearby.Children.Clear(); return; }
            btStatus.Text = "Loading devices…";
            var paired = await Bluetooth.Paired();
            btPaired.Children.Clear();
            foreach (var d in paired) btPaired.Children.Add(DeviceRow(d));
            if (paired.Count == 0) btPaired.Children.Add(Info("No paired devices yet.", 12, UI.Grey));
            int conn = paired.Count(d => d.Connected);
            btStatus.Text = conn > 0 ? conn + " connected · " + paired.Count + " paired" : paired.Count + " paired";
            if (!scanNearby) { if (btNearby.Children.Count == 0) btNearby.Children.Add(Info("Press Scan to look for devices in pairing mode.", 11, UI.Grey)); return; }
            btNearby.Children.Clear();
            btNearby.Children.Add(Info("Scanning… put your device in pairing mode.", 11, UI.Grey));
            var near = await Bluetooth.Nearby();
            btNearby.Children.Clear();
            foreach (var d in near) btNearby.Children.Add(DeviceRow(d));
            if (near.Count == 0) btNearby.Children.Add(Info("Nothing found. Make sure the device is in pairing mode, then scan again.", 11, UI.Grey));
        }

        FrameworkElement DeviceRow(BtDev d)
        {
            var name = UI.Text(d.Name, 13, UI.White, d.Connected);
            var sub = UI.Text(d.Paired ? (d.Connected ? "Connected" : "Not connected") : "Ready to pair", 10, d.Connected ? UI.Green : UI.Grey);
            var texts = Stack(0, name, sub); texts.VerticalAlignment = VerticalAlignment.Center; texts.Margin = new Thickness(10, 0, 0, 0);
            var icon = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = UI.Br(d.Connected ? UI.Blue : "#3A3A3C"), Child = UI.Icon(Glyph.Bluetooth, UI.White, 14) };
            var msg = UI.Text("", 10, UI.Grey);
            FrameworkElement action = d.Paired
                ? Pill("Remove", async () => { msg.Text = "Removing…"; var e = await Bluetooth.Remove(d); msg.Text = e ?? ""; _ = LoadBt(false); }, 0, null, true)
                : Pill("Pair", async () => { msg.Text = "Pairing…"; var e = await Bluetooth.Pair(d); msg.Text = e ?? "Paired."; _ = LoadBt(false); }, 0, UI.Blue, true);
            action.VerticalAlignment = VerticalAlignment.Center;
            var dp = new DockPanel();
            DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(action, Dock.Right);
            dp.Children.Add(icon); dp.Children.Add(action); dp.Children.Add(texts);
            return new Border { Padding = new Thickness(4, 6, 4, 6), Child = Stack(2, dp, msg) };
        }

        // ================= shared pieces =================
        // ================= Sound page =================
        UIElement BuildSound()
        {
            soundSwitch = new Switch();
            soundSwitch.Changed = on => { Audio.Muted = !on; RefreshTiles(); };
            outList = new StackPanel(); inList = new StackPanel();
            var links = new StackPanel { Orientation = Orientation.Horizontal };
            links.Children.Add(Pill("Volume mixer", () => { Hide(); Run("ms-settings:apps-volume"); }));
            links.Children.Add(Pill("Sound settings", () => { Hide(); Run("ms-settings:sound"); }, 8));
            return Stack(Gap, PageHeader("Sound", soundSwitch), Card(Stack(6, SectionLabel("Output"), ListScroll(outList, 220))), Card(Stack(6, SectionLabel("Input"), ListScroll(inList, 180))), links);
        }

        void LoadSound()
        {
            soundSwitch.Set(!Audio.Muted);
            Fill(outList, 0, Glyph.Speaker); Fill(inList, 1, Glyph.Mic);
            void Fill(StackPanel list, int flow, string glyph)
            {
                list.Children.Clear();
                var devs = AudioDevices.List(flow);
                if (devs.Count == 0) { list.Children.Add(Info(flow == 0 ? "No speakers or headphones found." : "No microphone found.", 11)); return; }
                foreach (var d in devs)
                {
                    var name = UI.Text(d.Name, 12, UI.White, d.Default); name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(10, 0, 0, 0);
                    var ic = UI.Icon(glyph, d.Default ? UI.Blue : UI.Grey, 14); ic.VerticalAlignment = VerticalAlignment.Center;
                    var dp = new DockPanel();
                    DockPanel.SetDock(ic, Dock.Left); dp.Children.Add(ic);
                    if (d.Default) { var ck = UI.Icon(CheckG, UI.Blue, 13); ck.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(ck, Dock.Right); dp.Children.Add(ck); }
                    dp.Children.Add(name);
                    var row = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 9, 10, 9), Margin = new Thickness(0, 1, 0, 1), Background = UI.Br(d.Default ? "#1A0A84FF" : "#00000000"), Cursor = Cursors.Hand, Child = dp };
                    if (!d.Default)
                    {
                        row.MouseEnter += (s, e) => row.Background = UI.Br("#14FFFFFF"); row.MouseLeave += (s, e) => row.Background = UI.Br("#00000000");
                        row.MouseLeftButtonUp += (s, e) => { AudioDevices.SetDefault(d.Id); LoadSound(); RefreshTiles(); };
                    }
                    list.Children.Add(row);
                }
            }
        }

        // ================= Calendar page =================
        UIElement BuildCalendar()
        {
            calTitle = UI.Text("", 15, UI.White, true);
            var prev = UI.RoundButton(Back, UI.Track, UI.White, 28, () => { calMonth = calMonth.AddMonths(-1); FillCalendar(); }, "Previous month");
            var next = UI.RoundButton(Chevron, UI.Track, UI.White, 28, () => { calMonth = calMonth.AddMonths(1); FillCalendar(); }, "Next month");
            next.Margin = new Thickness(6, 0, 0, 0);
            var nav = new StackPanel { Orientation = Orientation.Horizontal }; nav.Children.Add(prev); nav.Children.Add(next);
            var head = new DockPanel { Margin = new Thickness(4, 0, 0, 10) };
            DockPanel.SetDock(nav, Dock.Right); head.Children.Add(nav); head.Children.Add(calTitle);
            var dow = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 4) };
            var fmt = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat;
            for (int i = 0; i < 7; i++)
            {
                var t = UI.Text(fmt.AbbreviatedDayNames[((int)fmt.FirstDayOfWeek + i) % 7].Substring(0, 2), 10, UI.Grey, true);
                t.HorizontalAlignment = HorizontalAlignment.Center; dow.Children.Add(t);
            }
            calGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Rows = 6 };
            var today = Pill("Today", () => { calMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); FillCalendar(); });
            var app = Pill("Open Calendar", () => { Hide(); Run("outlookcal:"); }, 8);
            var links = new StackPanel { Orientation = Orientation.Horizontal }; links.Children.Add(today); links.Children.Add(app);
            return Stack(Gap, PageHeader("Calendar", null), Card(Stack(0, head, dow, calGrid)), links);
        }

        void FillCalendar()
        {
            calMonth = new DateTime(calMonth.Year, calMonth.Month, 1);
            calTitle.Text = calMonth.ToString("MMMM yyyy");
            calGrid.Children.Clear();
            int first = ((int)calMonth.DayOfWeek - (int)System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek + 7) % 7;
            var start = calMonth.AddDays(-first);
            for (int i = 0; i < 42; i++)
            {
                var d = start.AddDays(i);
                bool inMonth = d.Month == calMonth.Month, isToday = d == DateTime.Today;
                var t = UI.Text(d.Day.ToString(), 12, isToday ? "#FFFFFF" : inMonth ? UI.White : "#55FFFFFF", isToday);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                calGrid.Children.Add(new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Margin = new Thickness(1), Background = UI.Br(isToday ? UI.Blue : "#00000000"), Child = t, ToolTip = d.ToLongDateString() });
            }
        }

        // ================= Power page =================
        UIElement BuildPower()
        {
            var rows = Stack(2,
                PowerRow(Glyph.Lock, "Lock", null, () => Native.LockWorkStation()),
                PowerRow(Glyph.Moon, "Sleep", null, QuickSettings.Sleep),
                PowerRow(SignOutG, "Sign out", "Click again to sign out", QuickSettings.SignOut),
                PowerRow(Glyph.Reset, "Restart", "Click again to restart", QuickSettings.Restart),
                PowerRow(PowerG, "Shut down", "Click again to shut down", QuickSettings.ShutDown));
            var note = Info("Restart, shut down and sign out close your apps, so they ask for a second click.", 11);
            return Stack(Gap, PageHeader("Power", null), Card(rows, new Thickness(6)), Card(note));
        }

        FrameworkElement PowerRow(string glyph, string text, string confirm, Action act)
        {
            var circle = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = UI.Br(UI.Track), Child = UI.Icon(glyph, UI.White, 15) };
            var title = UI.Text(text, 13, UI.White, true);
            var sub = UI.Text("", 10, UI.Red); sub.Visibility = Visibility.Collapsed;
            var texts = Stack(0, title, sub); texts.VerticalAlignment = VerticalAlignment.Center; texts.Margin = new Thickness(10, 0, 0, 0);
            var dp = new DockPanel(); DockPanel.SetDock(circle, Dock.Left); dp.Children.Add(circle); dp.Children.Add(texts);
            var row = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(8), Background = UI.Br("#00000000"), Cursor = Cursors.Hand, Child = dp };
            row.MouseEnter += (s, e) => row.Background = UI.Br("#14FFFFFF"); row.MouseLeave += (s, e) => row.Background = UI.Br("#00000000");
            DateTime armed = DateTime.MinValue;
            row.MouseLeftButtonUp += async (s, e) =>
            {
                if (confirm != null && (DateTime.Now - armed).TotalSeconds > 4)
                {
                    var mine = armed = DateTime.Now; sub.Text = confirm; sub.Visibility = Visibility.Visible; circle.Background = UI.Br(UI.Red);
                    await System.Threading.Tasks.Task.Delay(4000);
                    if (armed == mine) { sub.Visibility = Visibility.Collapsed; circle.Background = UI.Br(UI.Track); armed = DateTime.MinValue; }
                    return;
                }
                armed = DateTime.MinValue; sub.Visibility = Visibility.Collapsed; circle.Background = UI.Br(UI.Track);
                Hide(); ShowPage(mainPage); act();
            };
            return row;
        }

        FrameworkElement PageHeader(string title, Switch sw)
        {
            var back = UI.RoundButton(Back, UI.Track, UI.White, 30, () => { ShowPage(mainPage); RefreshTiles(); }, "Back");
            var t = UI.Text(title, 15, UI.White, true); t.Margin = new Thickness(10, 0, 0, 0);
            var dp = new DockPanel();
            DockPanel.SetDock(back, Dock.Left); dp.Children.Add(back);
            if (sw != null) { DockPanel.SetDock(sw, Dock.Right); dp.Children.Add(sw); }
            dp.Children.Add(t);
            return Card(dp, new Thickness(Pad, 10, Pad, 10));
        }

        static Border Card(UIElement child) => Card(child, new Thickness(Pad));
        static Border Card(UIElement child, Thickness pad) => new Border
        {
            Background = UI.Br("#F21C1C20"), BorderBrush = UI.Br("#18FFFFFF"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18), Padding = pad, Child = child
        };

        static StackPanel Stack(double gap, params UIElement[] els)
        {
            var sp = new StackPanel();
            for (int i = 0; i < els.Length; i++)
            {
                if (i > 0 && els[i] is FrameworkElement fe) fe.Margin = new Thickness(fe.Margin.Left, gap, fe.Margin.Right, fe.Margin.Bottom);
                sp.Children.Add(els[i]);
            }
            return sp;
        }

        static ScrollViewer ListScroll(UIElement c, double max = 360) => new ScrollViewer { Content = c, MaxHeight = max, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        static TextBlock Info(string s, double size, string color = UI.Grey) { var t = UI.Text(s, size, color); t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; return t; }

        static TextBlock SectionLabel(string s) { var t = UI.Text(s.ToUpperInvariant(), 10, UI.Grey, true); t.VerticalAlignment = VerticalAlignment.Center; return t; }

        static FrameworkElement Labeled(string text, TextBlock value, FrameworkElement control)
        {
            var dp = new DockPanel { Margin = new Thickness(2, 0, 2, 5) };
            DockPanel.SetDock(value, Dock.Right); dp.Children.Add(value); dp.Children.Add(UI.Text(text, 11, UI.Grey));
            var sp = new StackPanel(); sp.Children.Add(dp); sp.Children.Add(control);
            return sp;
        }

        static FrameworkElement Cell(Ring r, string name)
        {
            var t = UI.Text(name, 10, UI.Grey); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 4, 0, 0);
            var sp = new StackPanel(); sp.Children.Add(r); sp.Children.Add(t);
            return sp;
        }

        static FrameworkElement ActionButton(string glyph, string name, Action act)
        {
            var b = UI.RoundButton(glyph, UI.Track, UI.White, 38, act, name, false, 16);
            var t = UI.Text(name, 10, UI.Grey); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 4, 0, 0);
            var sp = new StackPanel(); sp.Children.Add(b); sp.Children.Add(t);
            return sp;
        }

        static Border Pill(string text, Action click, double leftMargin = 0, string bg = null, bool small = false)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(14), Background = UI.Br(bg ?? UI.Track), Padding = small ? new Thickness(12, 4, 12, 4) : new Thickness(14, 6, 14, 6),
                Margin = new Thickness(leftMargin, 0, 0, 0), Cursor = Cursors.Hand, Child = UI.Text(text, small ? 11 : 12, UI.White, true), HorizontalAlignment = HorizontalAlignment.Left
            };
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            b.MouseEnter += (s, e) => b.Opacity = 0.85; b.MouseLeave += (s, e) => b.Opacity = 1;
            return b;
        }

        static void Run(string f) { try { Process.Start(new ProcessStartInfo(f) { UseShellExecute = true }); } catch { } }

        // ================= show / refresh =================
        /// Open right above the status button, aligned to its right edge.
        public void Toggle(Rect pill)
        {
            if (IsVisible) { AnimateOut(); return; }
            if ((DateTime.Now - hiddenAt).TotalMilliseconds < 300) return;
            anchor = pill;
            ShowPage(mainPage);
            Refresh(true);
            pages.Opacity = 0;
            Show();
            Place();
            AnimateIn();
            Activate();
        }

        public void OpenWifi() { ShowPage(wifiPage); _ = LoadWifi(); }
        public void OpenBt() { ShowPage(btPage); _ = LoadBt(true); }

        void Place()
        {
            if (anchor.Width == 0) return;
            // the top of the screen the dock is on (the dock can move to another monitor)
            Native.GetCursorPos(out var c); var scr = Monitors.At(c.x, c.y);
            double top = Monitors.Count > 1 ? scr.Bounds.Top / scr.Scale : SystemParameters.WorkArea.Top;
            double bottom = Monitors.Count > 1 ? scr.Bounds.Bottom / scr.Scale : SystemParameters.WorkArea.Bottom;
            double left = Monitors.Count > 1 ? scr.Bounds.Left / scr.Scale : SystemParameters.WorkArea.Left, right = Monitors.Count > 1 ? scr.Bounds.Right / scr.Scale : SystemParameters.WorkArea.Right;
            Left = Math.Max(left + 8, Math.Min(right - W - 8, anchor.Right - W));
            if (anchor.Top - top < 360)
            {
                // the dock was dragged near the top of the screen: open below it instead
                MaxHeight = Math.Max(200, bottom - anchor.Bottom - 22);
                Top = anchor.Bottom + 10;
                return;
            }
            MaxHeight = Math.Max(200, anchor.Top - top - 22);
            Top = Math.Max(top + 12, anchor.Top - ActualHeight - 10);
        }

        async void RefreshTiles()
        {
            bool? w = Radios.IsOn(RadioKind.WiFi), b = Radios.IsOn(RadioKind.Bluetooth);
            string ssid = w == true ? await Wifi.CurrentSsid() : null;
            if (ssid == null && w == true && await Wifi.Init()) ssid = await Wifi.CurrentSsid();
            wifiTile.Set(w, w == false ? "Off" : ssid ?? "Not connected");
            btTile.Set(b, b == false ? "Off" : "On");
            bool m = Audio.Muted; muteTile.Set(m, m ? "Sound off" : "Sound on");
            bool d = Theme.IsDark(); darkTile.Set(d, d ? "On" : "Off");
            airTile.Set(QuickSettings.Airplane);
            saverTile.Set(QuickSettings.EnergySaver ?? false);
            nightTile.Set(QuickSettings.NightLight ?? false);
            dndTile.Set(Settings.Current?.DoNotDisturb ?? false);
            hotTile.Set(QuickSettings.Hotspot ?? false);
            var mic = AudioDevices.MicMuted; micTile.Set(mic.HasValue ? !mic.Value : (bool?)null);
            outName.Text = AudioDevices.DefaultName(0) ?? "No output device";
            if (b == true)
            {
                var p = await Bluetooth.Paired();
                int c = p.Count(x => x.Connected);
                btTile.Set(true, c > 0 ? c + " connected" : "On · " + p.Count + " paired");
            }
        }

        async void RefreshTilesSoon() { await System.Threading.Tasks.Task.Delay(1200); RefreshTiles(); }

        public void Refresh(bool full)
        {
            var now = DateTime.Now;
            headDate.Text = now.ToString("ddd d MMM · ", System.Globalization.CultureInfo.CurrentCulture) + UI.Clock(now);
            dayName.Text = now.ToString("dddd").ToUpperInvariant(); dayNum.Text = now.Day.ToString(); month.Text = now.ToString("MMMM yyyy");
            battPct.Text = Power.Percent + "%";
            battStatus.Text = Power.Charging ? "Charging" : Power.OnAc ? "Plugged in" : "On battery";
            RefreshBattery();
            int left = BatteryInfo.Valid && BatteryInfo.SecondsLeft >= 0 ? BatteryInfo.SecondsLeft : Power.SecondsLeft;
            battTime.Text = !Power.OnAc && left > 0 ? BatteryInfo.Duration(left) + " left" : Power.Charging && BatteryInfo.SecondsLeft > 0 ? BatteryInfo.Duration(BatteryInfo.SecondsLeft) + " to full" : "";
            for (int i = 0; i < 4; i++)
            {
                double f = Math.Max(0, Math.Min(1, (Power.Percent - i * 25) / 25.0));
                battCells[i].Height = 24 * f;
                battCells[i].Background = UI.Br(Power.Percent <= 20 && !Power.OnAc ? UI.Red : "#1F8A3B");
            }
            cpu.SetFraction(stats.Cpu); cpu.Label.Text = (stats.Cpu * 100).ToString("0") + "%";
            ram.SetFraction(stats.MemFrac); ram.Label.Text = stats.MemUsedGb.ToString("0.0");
            disk.SetFraction(stats.DiskFrac); disk.Label.Text = (stats.DiskFrac * 100).ToString("0") + "%";
            down.Text = "↓ " + Stats.Rate(stats.DownBps); up.Text = "↑ " + Stats.Rate(stats.UpBps);
            ipText.Text = Wifi.LocalIp() is string ip ? "Local IP " + ip + " · RAM " + stats.MemUsedGb.ToString("0.0") + " of " + stats.MemTotalGb.ToString("0") + " GB" : "Offline";

            mediaCard.Visibility = media.HasSession ? Visibility.Visible : Visibility.Collapsed;
            if (media.HasSession)
            {
                mediaTitle.Text = string.IsNullOrEmpty(media.Title) ? "Unknown track" : media.Title;
                mediaSub.Text = string.Join(" · ", new[] { media.Artist, media.App }.Where(x => !string.IsNullOrEmpty(x)));
                string key = media.Title + media.Art?.GetHashCode();
                if (key != mediaKey) { mediaKey = key; mediaArt.Child = media.Art != null ? new Image { Source = media.Art, Stretch = Stretch.UniformToFill } : UI.Icon(Glyph.Music, "#000", 20); }
                mediaPlay.Child = UI.Icon(media.Playing ? Glyph.Pause : Glyph.Play, "#000", 14, 2, true);
            }
            if (!full) return;
            RefreshTiles(); RefreshTray();
            double v = Audio.Volume; volume.Value = v; volPct.Text = Math.Round(v * 100) + "%";
            int br = Brightness.Get();
            brightRow.Visibility = br < 0 ? Visibility.Collapsed : Visibility.Visible;
            if (br >= 0) { bright.Value = br / 100.0; brightPct.Text = br + "%"; }
        }

        // ================= controls =================
        /// Wide tile: round icon toggles; the rest opens the detail page (if any) or toggles.
        class WideTile : Border
        {
            readonly string glyph, onColor; readonly Border circle; readonly TextBlock sub; readonly bool hasPage;
            bool? on;
            public Action<bool> Toggled; public Action Opened;
            public WideTile(string glyph, string title, string onColor, bool hasPage)
            {
                this.glyph = glyph; this.onColor = onColor; this.hasPage = hasPage;
                Height = 56; CornerRadius = new CornerRadius(16); Background = UI.Br(UI.Track); Cursor = Cursors.Hand; Padding = new Thickness(10, 0, 8, 0);
                circle = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), VerticalAlignment = VerticalAlignment.Center };
                var t = UI.Text(title, 12, UI.White, true);
                sub = UI.Text("", 10, UI.Grey);
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                texts.Children.Add(t); texts.Children.Add(sub);
                var dp = new DockPanel();
                DockPanel.SetDock(circle, Dock.Left); dp.Children.Add(circle);
                if (hasPage) { var ch = UI.Icon(Chevron, UI.Grey, 12); ch.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(ch, Dock.Right); dp.Children.Add(ch); }
                dp.Children.Add(texts);
                Child = dp;
                circle.MouseLeftButtonUp += (s, e) => { e.Handled = true; Flip(); };
                MouseLeftButtonUp += (s, e) => { if (hasPage) Opened?.Invoke(); else Flip(); };
                MouseEnter += (s, e) => Background = UI.Br("#3A3A3C"); MouseLeave += (s, e) => Background = UI.Br(UI.Track);
                Set(null, "");
            }
            void Flip() { if (!on.HasValue) return; on = !on.Value; Paint(); Toggled?.Invoke(on.Value); }
            public void Set(bool? value, string subtitle) { on = value; sub.Text = subtitle; Paint(); }
            void Paint()
            {
                circle.Background = UI.Br(on == true ? onColor : "#48484A");
                circle.Child = UI.Icon(glyph, UI.White, 15);
                Opacity = on.HasValue ? 1 : 0.5;
            }
        }

        /// Small square toggle (icon over a label), or a plain launcher.
        class SmallTile : StackPanel
        {
            readonly string glyph, onColor; readonly Border box; bool? on; readonly bool launcher;
            public Action<bool> Toggled; Action launch;
            public SmallTile(string glyph, string title, string onColor, bool launcher = false)
            {
                this.glyph = glyph; this.onColor = onColor; this.launcher = launcher;
                Margin = new Thickness(2, 0, 2, 8); Cursor = Cursors.Hand; Background = Brushes.Transparent;
                box = new Border { Width = 50, Height = 44, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Center };
                var t = UI.Text(title, 10, UI.Grey); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 5, 0, 0);
                Children.Add(box); Children.Add(t);
                ToolTip = title;
                System.Windows.Automation.AutomationProperties.SetName(this, title);
                MouseLeftButtonUp += (s, e) =>
                {
                    if (this.launcher) { launch?.Invoke(); return; }
                    if (!on.HasValue) return;
                    on = !on.Value; Paint(); Toggled?.Invoke(on.Value);
                };
                MouseEnter += (s, e) => box.Opacity = 0.85; MouseLeave += (s, e) => box.Opacity = 1;
                Set(launcher ? false : (bool?)null);
            }
            public static SmallTile Launcher(string glyph, string title, Action a) => new SmallTile(glyph, title, UI.Track, true) { launch = a };
            public void Set(bool? value) { on = value; Paint(); }
            void Paint()
            {
                box.Background = UI.Br(on == true ? onColor : UI.Track);
                box.Child = UI.Icon(glyph, UI.White, 17);
                Opacity = on.HasValue || launcher ? 1 : 0.45;
            }
        }

        /// iOS-style on/off switch.
        class Switch : Border
        {
            readonly Border knob; bool value;
            public Action<bool> Changed;
            public Switch()
            {
                Width = 44; Height = 26; CornerRadius = new CornerRadius(13); Cursor = Cursors.Hand; VerticalAlignment = VerticalAlignment.Center;
                knob = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2) };
                Child = knob;
                MouseLeftButtonUp += (s, e) => { Set(!value); Changed?.Invoke(value); };
                Set(false);
            }
            public void Set(bool v)
            {
                value = v;
                Background = UI.Br(v ? UI.Green : "#48484A");
                knob.HorizontalAlignment = v ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            }
        }
    }
}
