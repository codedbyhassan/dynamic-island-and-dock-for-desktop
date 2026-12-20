using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Island
{
    /// Floating dock at the bottom: pinned + open apps, smooth magnification, bounce, open-app dots,
    /// drag to reorder / pin / unpin. Slides away when a window needs the space and comes back when
    /// the mouse reaches the bottom edge of the screen, like an auto-hiding taskbar.
    internal class DockWindow : Window
    {
        public const double Base = 40, MaxScale = 1.45, Range = 120, Gap = 8, Slot = Base + Gap;   // sleeker: smaller icons, tighter spacing

        class Item
        {
            public string Key, Name, Launch, Args, Icon, Glyph, GlyphBg; public PinnedApp Pin;
            public List<AppWindow> Windows = new List<AppWindow>();
            public bool Separator, Special;
            public Border Box; public Ellipse Dot; public TranslateTransform Lift, Shift; public FrameworkElement Cell;
            public double BaseCenter, Scale = 1, Target = 1;
            public bool Fixed => Special || Key == "dl" || Key == "bin";
        }

        readonly Settings settings; readonly Func<bool> keepShown;
        readonly StackPanel icons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Background = Brushes.Transparent };
        readonly Border dock;
        readonly Grid root;
        readonly TranslateTransform slide = new TranslateTransform();
        readonly TextBlock timeText, dateText, battText;
        readonly Border clockPill;
        readonly ContentControl wifiIcon = new ContentControl(), soundIcon = new ContentControl(), boltIcon = new ContentControl();
        string lastStatus = "";
        int netTick; (bool wifi, bool wired, bool internet, int bars) net;
        List<Item> items = new List<Item>();
        string signature = "";
        double totalBase;
        IntPtr hwnd;

        // smooth magnification
        readonly Stopwatch clock = Stopwatch.StartNew();
        bool looping; double lastFrame;

        // drag
        Item press; Point pressAt; bool dragging, removing;
        List<Item> movable; int fromIdx, toIdx, pinnedCount;

        // auto-hide: shows when the mouse reaches the bottom edge or the Windows key is tapped
        bool hidden;
        readonly DispatcherTimer edge = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        DateTime showUntil = DateTime.MinValue, lastWanted = DateTime.Now;

        public event Action ClockClicked;
        public event Action QuitRequested;
        public event Action TaskbarToggleRequested;
        public event Action<bool> ToastsToggled;

        static bool Motion => SystemParameters.ClientAreaAnimation;

        public DockWindow(Settings settings, Func<bool> keepShown)
        {
            this.settings = settings; this.keepShown = keepShown;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            Title = "Dock";
            Width = SystemParameters.PrimaryScreenWidth; Height = 140; Left = 0;
            Top = SystemParameters.PrimaryScreenHeight - Height;

            var dockRow = new StackPanel { Orientation = Orientation.Horizontal };
            dockRow.Children.Add(icons);
            dock = new Border
            {
                Background = UI.Br("#C728282E"), BorderBrush = UI.Br("#1FFFFFFF"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(20), Padding = new Thickness(10, 7, 10, 5), Child = dockRow, VerticalAlignment = VerticalAlignment.Bottom,
                AllowDrop = true
            };
            icons.PreviewMouseLeftButtonDown += OnDown;
            icons.PreviewMouseMove += OnMove;
            icons.PreviewMouseLeftButtonUp += OnUp;
            // middle-click also opens another copy, as on the taskbar
            icons.PreviewMouseUp += (s, e) =>
            {
                if (e.ChangedButton != MouseButton.Middle) return;
                var it = ItemAt(e.OriginalSource as DependencyObject);
                if (it == null || it.Special) return;
                e.Handled = true; if (picker.IsVisible) picker.Close2(); Launch(it);
            };
            icons.LostMouseCapture += (s, e) => { if (dragging) CancelDrag(); press = null; };
            icons.MouseLeave += (s, e) => { if (press == null) Magnify(null); hoverItem = null; hoverTimer.Stop(); };
            dock.ContextMenu = DockMenu();
            dock.Drop += OnDrop;
            dock.DragOver += OnDragOver;
            dock.DragEnter += OnDragOver;
            dock.DragLeave += (s, e) => { if (!CursorOver(dock)) { dragItem = null; dragHold.Stop(); } };
            hoverTimer.Tick += (s, e) => { hoverTimer.Stop(); if (hoverItem != null && press == null && !dragging && CursorOver(hoverItem.Cell)) ShowPreviews(hoverItem); };
            dragHold.Tick += (s, e) => { dragHold.Stop(); if (dragItem != null && dragItem.Windows.Count > 0 && CursorOver(dragItem.Cell)) ShowPreviews(dragItem); };

            // status button at the far right
            timeText = UI.Text("", 14, UI.White, true);
            dateText = UI.Text("", 10, UI.Grey);
            battText = UI.Text("", 12, UI.White, true);
            var clockCol = UI.Col(0, timeText, dateText);
            clockCol.VerticalAlignment = VerticalAlignment.Center; clockCol.Margin = new Thickness(14, 0, 0, 0);
            var status = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            wifiIcon.VerticalAlignment = soundIcon.VerticalAlignment = boltIcon.VerticalAlignment = VerticalAlignment.Center;
            soundIcon.Margin = new Thickness(10, 0, 0, 0); boltIcon.Margin = new Thickness(12, 0, 6, 0);
            status.Children.Add(wifiIcon); status.Children.Add(soundIcon); status.Children.Add(boltIcon); status.Children.Add(battText);
            var inner = new StackPanel { Orientation = Orientation.Horizontal };
            inner.Children.Add(status); inner.Children.Add(clockCol);
            clockPill = new Border
            {
                Height = 44, CornerRadius = new CornerRadius(22), Background = UI.Br("#C728282E"), BorderBrush = UI.Br("#1FFFFFFF"),
                BorderThickness = new Thickness(1), Padding = new Thickness(18, 0, 18, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 12, 14),
                Cursor = Cursors.Hand, Child = inner
            };
            clockPill.MouseLeftButtonDown += (s, e) => Fade(clockPill, 0.75, 80);
            clockPill.MouseLeftButtonUp += (s, e) => { Fade(clockPill, 1, 160); ClockClicked?.Invoke(); };
            clockPill.MouseLeave += (s, e) => Fade(clockPill, 1, 160);
            clockPill.ToolTip = UI.Tip("Control Centre · right-click for options");
            clockPill.ContextMenu = PillMenu();

            bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6) };
            bar.Children.Add(dock);
            root = new Grid { RenderTransform = slide };
            root.Children.Add(bar); root.Children.Add(clockPill);
            DragToMove();

            Content = root;
            edge.Tick += (s, e) => Prof.Time("dock.AutoHide (25/s)", AutoHide);
            WinKey.Tapped += () => { if (hidden) { showUntil = DateTime.Now.AddSeconds(4); Reveal(); } else { showUntil = DateTime.MinValue; lastWanted = DateTime.MinValue; SetHidden(true); } };

            SourceInitialized += (s, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Native.MakeOverlay(hwnd);
                Taskbar.Release(); // no reserved strip: maximised and full-screen windows get the whole screen
                SetHidden(true, instant: true);
                if (Floating) { ApplyFloating(true); PlaceFloating(); SetHidden(false, instant: true); }
                WinKey.Start();
                edge.Start();
                // apps asking for attention (the taskbar would flash them orange): listen to the shell's window messages
                shellMsg = RegisterWindowMessage("SHELLHOOK");
                if (RegisterShellHookWindow(hwnd)) HwndSource.FromHwnd(hwnd)?.AddHook(ShellHook);
            };
        }

        // ---------- attention ----------
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string s);
        [DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr h);
        int shellMsg;
        readonly HashSet<IntPtr> attention = new HashSet<IntPtr>();

        IntPtr ShellHook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (msg != shellMsg || shellMsg == 0) return IntPtr.Zero;
            int code = wp.ToInt32();
            if (code == 0x8006)   // HSHELL_FLASH
            {
                if (lp == Native.GetForegroundWindow() || !attention.Add(lp)) return IntPtr.Zero;
                var it = items.FirstOrDefault(i => i.Windows.Any(w => w.Hwnd == lp));
                if (it != null) { Bounce(it); if (hidden) { showUntil = DateTime.Now.AddSeconds(3); Reveal(); } }
                PaintAttention();
            }
            else if (code == 4 || code == 0x8004 || code == 2)   // activated / destroyed
            {
                if (attention.Remove(lp)) PaintAttention();
            }
            return IntPtr.Zero;
        }

        void PaintAttention()
        {
            foreach (var it in items)
            {
                if (it.Dot == null) continue;
                bool want = it.Windows.Any(w => attention.Contains(w.Hwnd));
                it.Dot.Fill = UI.Br(want ? UI.Orange : "#BFFFFFFF");
                it.Dot.Width = want ? 8 : 4;
            }
        }

        /// Win+1…9: the n-th app in the dock, like the Windows taskbar.
        public bool ActivateNumber(int n)
        {
            var apps = items.Where(i => !i.Special && !i.Separator && !i.Fixed).ToList();
            if (n < 1 || n > apps.Count) return false;
            Click(apps[n - 1]);
            return true;
        }

        static void Fade(UIElement e, double to, int ms) =>
            e.BeginAnimation(OpacityProperty, Motion ? new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase() } : null);

        public Rect PillScreenRect()
        {
            var p = clockPill.TransformToAncestor(this).Transform(new Point(0, 0));
            return new Rect(Left + p.X, Top + p.Y - slide.Y, clockPill.ActualWidth, clockPill.ActualHeight);
        }

        // ---------- auto-hide, like the Windows taskbar's ----------
        void AutoHide()
        {
            if (Floating) { if (hidden) Reveal(); return; }   // dragged somewhere: it stays where you put it
            Native.GetCursorPos(out var pt);
            // several monitors: pushing the mouse to the bottom of another screen brings the dock (and the island) there
            if (screen.Handle == IntPtr.Zero) screen = Monitors.Primary;
            bool onScreen = pt.x >= screen.Bounds.Left && pt.x < screen.Bounds.Right && pt.y >= screen.Bounds.Top && pt.y < screen.Bounds.Bottom;
            if (!onScreen && Monitors.Count > 1 && press == null && !dragging)
            {
                var other = Monitors.At(pt.x, pt.y);
                if (other.Handle != screen.Handle && pt.y >= other.Bounds.Bottom - 2) MoveToScreen(other);
            }
            int screenH = screen.Bounds.Bottom;
            double scale = PresentationSource.FromVisual(this)?.CompositionTarget.TransformToDevice.M22 ?? 1;
            bool atEdge = onScreen && pt.y >= screenH - 2;
            bool near = onScreen && !hidden && pt.y >= screenH - 96 * scale;            // over the dock's strip while it's up
            bool busy = press != null || dragging || keepShown() || (clockPill.ContextMenu?.IsOpen ?? false) || AnyMenuOpen
                        || (DateTime.Now - lastDragOver).TotalMilliseconds < 700;   // something is being dragged over the dock
            bool want = atEdge || near || busy || DateTime.Now < showUntil || !settings.DockAutoHide;   // "Keep dock on screen"
            if (want) { lastWanted = DateTime.Now; if (hidden) Reveal(); }
            else if (!hidden && (DateTime.Now - lastWanted).TotalMilliseconds > 450) { Magnify(null); SetHidden(true); }
        }

        Monitors.Screen screen;
        /// The dock moved to another monitor (its pixel bounds and scale), so the island can follow.
        public event Action<Monitors.Screen> ScreenChanged;

        void MoveToScreen(Monitors.Screen s)
        {
            if (hwnd == IntPtr.Zero) return;
            if (Floating) return;
            screen = s;
            int h = (int)Math.Round(Height * s.Scale);
            Monitors.Place(hwnd, s.Bounds.Left, s.Bounds.Bottom - h, s.Bounds.Width, h);
            // after a DPI change WPF resizes the window by itself; place it again once that's settled
            Dispatcher.BeginInvoke(new Action(() =>
            {
                int h2 = (int)Math.Round(Height * s.Scale);
                Monitors.Place(hwnd, s.Bounds.Left, s.Bounds.Bottom - h2, s.Bounds.Width, h2);
                showUntil = DateTime.Now.AddSeconds(2); Reveal();
            }), System.Windows.Threading.DispatcherPriority.Background);
            ScreenChanged?.Invoke(s);
        }

        // ---------- drag the dock anywhere (by its background, between or around the icons) ----------
        StackPanel bar;
        bool Floating => settings.DockX.HasValue && settings.DockY.HasValue;
        bool movingDock, pressingDock;
        Native.POINT moveStart; double moveL, moveT;

        void DragToMove()
        {
            dock.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (ItemAt(e.OriginalSource as DependencyObject) != null) return;   // icons keep their own clicks and reordering
                Native.GetCursorPos(out moveStart); moveL = Left; moveT = Top;
                pressingDock = true; movingDock = false;
                dock.CaptureMouse(); e.Handled = true;
            };
            dock.PreviewMouseMove += (s, e) =>
            {
                if (!pressingDock) return;
                if (e.LeftButton != MouseButtonState.Pressed) { EndMove(); return; }
                Native.GetCursorPos(out var p);
                double scale = PresentationSource.FromVisual(this)?.CompositionTarget.TransformToDevice.M11 ?? 1;
                double dx = (p.x - moveStart.x) / scale, dy = (p.y - moveStart.y) / scale;
                if (!movingDock)
                {
                    if (Math.Abs(dx) < 6 && Math.Abs(dy) < 6) return;
                    movingDock = true;
                    Magnify(null);
                    if (!Floating)
                    {
                        // switch to the compact window (dock + clock side by side), keeping the dock where it is on screen
                        var at = bar.PointToScreen(new Point(0, 0));
                        ApplyFloating(true); UpdateLayout();
                        moveL = at.X / scale - bar.Margin.Left; moveT = Top;
                    }
                }
                Left = moveL + dx; Top = moveT + dy;
                e.Handled = true;
            };
            dock.PreviewMouseLeftButtonUp += (s, e) => { if (pressingDock) { e.Handled = movingDock; EndMove(); } };
            dock.LostMouseCapture += (s, e) => { if (pressingDock) EndMove(); };
        }

        void EndMove()
        {
            bool moved = movingDock;
            pressingDock = movingDock = false;
            if (dock.IsMouseCaptured) dock.ReleaseMouseCapture();
            if (!moved) return;
            Clamp();
            settings.DockX = Left; settings.DockY = Top; settings.Save();
        }

        void Clamp()
        {
            double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop, vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
            double w = ActualWidth > 0 ? ActualWidth : 400;
            Left = Math.Max(vl - w + 120, Math.Min(vl + vw - 120, Left));
            Top = Math.Max(vt - Height + 70, Math.Min(vt + vh - Height + 10, Top));
        }

        /// Dragged: a window just big enough for the dock with the clock beside it. Back home: full width at the bottom.
        void ApplyFloating(bool on)
        {
            if (on)
            {
                if (clockPill.Parent == root) { root.Children.Remove(clockPill); bar.Children.Add(clockPill); }
                clockPill.HorizontalAlignment = HorizontalAlignment.Left; clockPill.VerticalAlignment = VerticalAlignment.Center; clockPill.Margin = new Thickness(10, 0, 0, 0);
                bar.HorizontalAlignment = HorizontalAlignment.Left; bar.Margin = new Thickness(8, 0, 8, 8);
                SizeToContent = SizeToContent.Width;
            }
            else
            {
                if (clockPill.Parent == bar) { bar.Children.Remove(clockPill); root.Children.Add(clockPill); }
                clockPill.HorizontalAlignment = HorizontalAlignment.Right; clockPill.VerticalAlignment = VerticalAlignment.Bottom; clockPill.Margin = new Thickness(0, 0, 12, 14);
                bar.HorizontalAlignment = HorizontalAlignment.Center; bar.Margin = new Thickness(0, 0, 0, 6);
                SizeToContent = SizeToContent.Manual;
            }
        }

        void PlaceFloating() { Left = settings.DockX ?? Left; Top = settings.DockY ?? Top; Dispatcher.BeginInvoke(new Action(Clamp), DispatcherPriority.Loaded); }

        /// "Put the dock back": the bottom of the main screen, as before.
        public void PutBack()
        {
            settings.DockX = settings.DockY = null; settings.Save();
            ApplyFloating(false);
            Width = SystemParameters.PrimaryScreenWidth; Left = 0; Top = SystemParameters.PrimaryScreenHeight - Height;
            screen = default; MoveToScreen(Monitors.Primary);
            showUntil = DateTime.Now.AddSeconds(3); Reveal();
        }

        MenuItem PutBackItem(ContextMenu m)
        {
            var it = new MenuItem { Header = "Put the dock back" };
            it.Click += (s, e) => PutBack();
            m.Opened += (s, e) => it.Visibility = Floating ? Visibility.Visible : Visibility.Collapsed;
            return it;
        }

        bool AnyMenuOpen => openMenus > 0 || picker.IsVisible;
        readonly WindowPicker picker = new WindowPicker();
        int openMenus;

        void Reveal()
        {
            if (hwnd != IntPtr.Zero) Native.RaiseTopmost(hwnd);
            SetHidden(false);
        }

        /// Stay above everything, full-screen apps included, while it is up.
        public void KeepOnTop()
        {
            if (!hidden && hwnd != IntPtr.Zero && press == null && !dragging) Native.RaiseTopmost(hwnd);
        }

        void SetHidden(bool hide, bool instant = false)
        {
            if (hide == hidden && !instant) return;
            hidden = hide;
            double to = hide ? 140 : 0;
            if (!Motion || instant)
            {
                slide.BeginAnimation(TranslateTransform.YProperty, null); slide.Y = to;
                root.BeginAnimation(OpacityProperty, null); root.Opacity = hide ? 0 : 1;
                root.IsHitTestVisible = !hide;
                return;
            }
            root.IsHitTestVisible = !hide;
            var dur = TimeSpan.FromMilliseconds(hide ? 240 : 320);
            IEasingFunction ease = hide ? new CubicEase { EasingMode = EasingMode.EaseIn } : new BackEase { Amplitude = 0.22, EasingMode = EasingMode.EaseOut };
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(to, dur) { EasingFunction = ease });
            root.BeginAnimation(OpacityProperty, new DoubleAnimation(hide ? 0 : 1, TimeSpan.FromMilliseconds(hide ? 200 : 180)));
        }

        /// "Keep dock on screen": when ticked the dock stays up instead of sliding away (settings.DockAutoHide = false).
        MenuItem KeepOnScreenItem(ContextMenu m)
        {
            var keep = new MenuItem { Header = "Keep dock on screen", IsCheckable = true };
            keep.Click += (s, e) =>
            {
                settings.DockAutoHide = !keep.IsChecked; settings.Save();
                if (!settings.DockAutoHide) Reveal(); else lastWanted = DateTime.Now;   // auto-hide resumes once the mouse leaves
            };
            m.Opened += (s, e) => keep.IsChecked = !settings.DockAutoHide;
            return keep;
        }

        /// "Use Island icons in Windows": the app's folder-style icons on File Explorer's folders, drives and desktop items.
        MenuItem WindowsIconsItem(ContextMenu m)
        {
            var item = new MenuItem { Header = "Use Island icons in Windows", IsCheckable = true };
            m.Opened += (s, e) => item.IsChecked = settings.WindowsIcons;
            item.Click += async (s, e) =>
            {
                bool on = item.IsChecked;
                item.IsEnabled = false;
                try
                {
                    if (on) WindowsIcons.ApplyUser(); else WindowsIcons.RestoreUser();      // your folders and desktop items
                    // plain folders and drives are PC-wide: one admin prompt (cancelling just skips that part)
                    if (on || WindowsIcons.AdminApplied)
                        await System.Threading.Tasks.Task.Run(() => WindowsIcons.RunElevated(on ? "apply" : "restore"));
                    settings.WindowsIcons = on; settings.Save();
                }
                catch { item.IsChecked = !on; }
                finally { item.IsEnabled = true; }
            };
            return item;
        }

        /// "Open folders in Files": the dock's File Explorer, Downloads and every folder opened in Windows use the Files window.
        MenuItem FilesItem(ContextMenu m)
        {
            var item = new MenuItem { Header = "Open folders in Files", IsCheckable = true };
            m.Opened += (s, e) => item.IsChecked = settings.FilesReplaceExplorer;
            item.Click += (s, e) =>
            {
                settings.FilesReplaceExplorer = settings.FilesOpenFolders = item.IsChecked; settings.Save();
                FilesIntegration.Apply(item.IsChecked);
            };
            return item;
        }

        /// Right-click on an empty part of the dock.
        ContextMenu DockMenu()
        {
            var m = new ContextMenu(); m.Opened += (s, e) => openMenus++; m.Closed += (s, e) => openMenus = Math.Max(0, openMenus - 1);
            m.Items.Add(KeepOnScreenItem(m));
            m.Items.Add(WindowsIconsItem(m));
            m.Items.Add(FilesItem(m));
            m.Items.Add(PutBackItem(m));
            var edit = new MenuItem { Header = "Settings…" };
            edit.Click += (s, e) => SettingsWindow.Open();
            m.Items.Add(edit);
            return m;
        }

        ContextMenu PillMenu()
        {
            var m = new ContextMenu(); m.Opened += (s, e) => openMenus++; m.Closed += (s, e) => openMenus = Math.Max(0, openMenus - 1);
            m.Items.Add(KeepOnScreenItem(m));
            m.Items.Add(WindowsIconsItem(m));
            m.Items.Add(FilesItem(m));
            m.Items.Add(PutBackItem(m));
            var toastsItem = new MenuItem { Header = "Show notifications in the island", IsCheckable = true };
            toastsItem.Click += (s, e) => { settings.IslandToasts = toastsItem.IsChecked; settings.Save(); ToastsToggled?.Invoke(settings.IslandToasts); };
            m.Opened += (s, e) => toastsItem.IsChecked = settings.IslandToasts;
            m.Items.Add(toastsItem);
            var flyouts = new MenuItem { Header = "Use the island for volume, media keys, Win+A and Win+N", IsCheckable = true };
            flyouts.Click += (s, e) => { settings.ReplaceWindowsFlyouts = flyouts.IsChecked; settings.Save(); };
            m.Opened += (s, e) => flyouts.IsChecked = settings.ReplaceWindowsFlyouts;
            m.Items.Add(flyouts);
            var startup = new MenuItem { Header = "Start with Windows", IsCheckable = true };
            startup.Click += (s, e) => { settings.StartWithWindows = startup.IsChecked; settings.Save(); Settings.ApplyStartup(settings.StartWithWindows); };
            var tb = new MenuItem { Header = "Show Windows taskbar" };
            tb.Click += (s, e) => TaskbarToggleRequested?.Invoke();
            var edit = new MenuItem { Header = "Settings…" };
            edit.Click += (s, e) => SettingsWindow.Open();
            var quit = new MenuItem { Header = "Quit (brings the Windows taskbar back)" };
            quit.Click += (s, e) => QuitRequested?.Invoke();
            m.Opened += (s, e) =>
            {
                startup.IsChecked = settings.StartWithWindows;
                tb.Header = Taskbar.Hidden ? "Show Windows taskbar" : "Hide Windows taskbar";
            };
            m.Items.Add(startup); m.Items.Add(tb); m.Items.Add(edit); m.Items.Add(new Separator()); m.Items.Add(quit);
            return m;
        }

        // ---------- refresh ----------
        public void Tick()
        {
            var now = DateTime.Now;
            timeText.Text = UI.Clock(now); dateText.Text = now.ToString("ddd d MMM");
            battText.Text = Power.Percent + "%";
            if (++netTick % 3 == 1) net = Net.Status();
            bool muted = Audio.Muted;
            string st = net + "|" + muted + "|" + Power.OnAc + "|" + Power.Charging + "|" + Power.Percent;
            if (st != lastStatus)
            {
                lastStatus = st;
                bool connected = net.wifi || net.wired;
                wifiIcon.Content = net.wired ? NetIcon.Ethernet(net.internet ? UI.White : UI.Grey, 18)
                                 : NetIcon.Wifi(net.bars, net.wifi, net.internet || !net.wifi ? UI.White : UI.Yellow, 19);
                wifiIcon.ToolTip = UI.Tip(net.wired ? (net.internet ? "Ethernet" : "Ethernet · no internet")
                                 : net.wifi ? (net.internet ? "Wi-Fi connected" : "Wi-Fi · no internet") : "Not connected");
                soundIcon.Content = UI.Icon(muted ? Glyph.Mute : Glyph.Speaker, UI.White, 17);
                boltIcon.Content = UI.Battery(Power.Percent, Power.Charging, Power.OnAc, 30);
                boltIcon.ToolTip = UI.Tip(Power.Charging ? "Charging" : Power.OnAc ? "Plugged in" : "On battery");
            }
            if (press != null || dragging) return; // never rebuild under the user's finger

            var wins = WindowTracker.List();
            var list = new List<Item>();
            list.Add(new Item { Key = "start", Name = "Start", Special = true, Glyph = Glyph.Windows, GlyphBg = UI.Blue });
            var used = new HashSet<IntPtr>();
            foreach (var p in settings.Pinned)
            {
                var it = new Item { Key = "pin:" + p.Name + "|" + p.Launch, Name = p.Name, Launch = p.Launch, Args = p.Args, Icon = p.Icon, Pin = p };
                foreach (var w in wins) if (!used.Contains(w.Hwnd) && Matches(p, w)) { it.Windows.Add(w); used.Add(w.Hwnd); }
                list.Add(it);
            }
            foreach (var grp in wins.Where(w => !used.Contains(w.Hwnd)).GroupBy(w => w.Path, StringComparer.OrdinalIgnoreCase))
            {
                string path = grp.Key;
                list.Add(new Item { Key = "run:" + path, Name = FriendlyName(path, grp.First().Title), Launch = path, Icon = path, Windows = grp.ToList() });
            }
            list.Add(new Item { Key = "sep", Separator = true });
            list.Add(new Item { Key = "dl", Name = "Downloads", Launch = "explorer.exe", Args = "shell:Downloads", Icon = "shell:Downloads" });
            list.Add(new Item { Key = "bin", Name = "Recycle Bin", Launch = "explorer.exe", Args = "shell:RecycleBinFolder", Icon = "::{645FF040-5081-101B-9F08-00AA002F954E}" });

            if (netTick % 5 == 1) binFull = RecycleBinHasItems();
            string sig = (binFull ? "full|" : "") + string.Join("|", list.Select(i => i.Key + ":" + (i.Windows.Count > 0 ? "1" : "0")));
            if (sig != signature) { signature = sig; Build(list); }
            else for (int i = 0; i < list.Count; i++) items[i].Windows = list[i].Windows;
            if (attention.Count > 0) { attention.RemoveWhere(h => !Native.IsWindow(h)); PaintAttention(); }
        }

        void Rebuild() { signature = ""; Tick(); }

        // ---------- the app's own icons for Windows' basic items ----------
        bool binFull;

        /// Which IconArt icon replaces this item's normal icon (Windows' own items only; other apps keep theirs).
        string ArtFor(Item it)
        {
            if (it.Key == "start") return "start";
            if (it.Key == "dl") return "downloads";
            if (it.Key == "bin") return binFull ? "recycle-full" : "recycle-empty";
            string launch = (it.Launch ?? "").Trim();
            string file = System.IO.Path.GetFileName(launch).ToLowerInvariant();
            string match = (it.Pin?.Match ?? "").ToLowerInvariant();
            if (file == "explorer.exe" && string.IsNullOrEmpty(it.Args)) return "explorer";
            if (launch.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) || file == "systemsettings.exe" || match == "systemsettings.exe") return "settings";
            if (file is "wt.exe" or "windowsterminal.exe" or "powershell.exe" or "pwsh.exe" or "cmd.exe" || match is "windowsterminal.exe" or "powershell.exe") return "terminal";
            if (file == "control.exe") return "controlpanel";
            return null;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);
        static bool RecycleBinHasItems()
        {
            try { var i = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() }; return SHQueryRecycleBin(null, ref i) == 0 && i.i64NumItems > 0; }
            catch { return false; }
        }

        static bool Matches(PinnedApp p, AppWindow w)
        {
            if (string.IsNullOrEmpty(p.Match) || string.IsNullOrEmpty(w.Path)) return false;
            return string.Equals(System.IO.Path.GetFileName(w.Path), p.Match, StringComparison.OrdinalIgnoreCase);
        }

        static string FriendlyName(string path, string title)
        {
            try
            {
                var d = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(d)) return d.Trim();
            }
            catch { }
            return string.IsNullOrEmpty(path) ? title : System.IO.Path.GetFileNameWithoutExtension(path);
        }

        void Build(List<Item> list)
        {
            var oldKeys = new HashSet<string>(items.Select(i => i.Key));
            bool first = items.Count == 0;
            items = list;
            icons.Children.Clear();
            double x = 0; bool afterSep = true;
            foreach (var it in items)
            {
                if (it.Separator)
                {
                    var sep = new Border { Width = 1, Height = 34, Background = UI.Br("#2EFFFFFF"), Margin = new Thickness(5, 0, 5, 9), VerticalAlignment = VerticalAlignment.Bottom };
                    icons.Children.Add(sep);
                    it.BaseCenter = x + 5.5; x += 11; afterSep = true;
                    continue;
                }
                double gapBefore = afterSep ? 0 : Gap; afterSep = false;
                x += gapBefore;
                it.BaseCenter = x + Base / 2; x += Base;

                it.Lift = new TranslateTransform();
                it.Box = new Border { Width = Base, Height = Base, RenderTransform = it.Lift, Background = Brushes.Transparent };
                string art = ArtFor(it);
                if (art != null)
                {
                    it.Box.Child = new Image { Source = IconArt.Get(art, 128), Stretch = Stretch.Uniform };
                    RenderOptions.SetBitmapScalingMode(it.Box, BitmapScalingMode.HighQuality);
                }
                else if (it.Special)
                    it.Box.Child = new Border { CornerRadius = new CornerRadius(10), Background = UI.Br(it.GlyphBg), Child = UI.Icon(it.Glyph, UI.White, 18, 2, true) };
                else
                {
                    var src = Icons.Get(it.Icon);
                    it.Box.Child = src != null
                        ? new Image { Source = src, Stretch = Stretch.Uniform }
                        : new Border { CornerRadius = new CornerRadius(10), Background = UI.Br("#3A3A3F"), Child = Letter(it.Name) };
                    RenderOptions.SetBitmapScalingMode(it.Box, BitmapScalingMode.HighQuality);
                }
                it.Dot = new Ellipse { Width = 4, Height = 4, Fill = UI.Br("#BFFFFFFF"), Margin = new Thickness(0, 3, 0, 0), Opacity = it.Windows.Count > 0 ? 1 : 0 };
                it.Shift = new TranslateTransform();
                var cell = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(gapBefore, 0, 0, 0), RenderTransform = it.Shift, Background = Brushes.Transparent };
                cell.Children.Add(it.Box); cell.Children.Add(it.Dot);
                if (it.Windows.Count == 0 || it.Special) cell.ToolTip = UI.Tip(it.Name);   // open apps show window previews instead
                ToolTipService.SetPlacement(cell, System.Windows.Controls.Primitives.PlacementMode.Top);
                ToolTipService.SetInitialShowDelay(cell, 400);
                it.Cell = cell;
                var captured = it;
                cell.MouseUp += (s, e) => { if (e.ChangedButton == MouseButton.Middle) Launch(captured); };
                if (!it.Special) cell.ContextMenu = ItemMenu(captured);
                icons.Children.Add(cell);

                // a newly opened app grows into place instead of popping in
                if (!first && !oldKeys.Contains(it.Key) && Motion)
                {
                    it.Scale = 0.01; it.Box.Width = it.Box.Height = 0.5;
                    it.Target = 1;
                }
            }
            totalBase = x;
            StartLoop();
        }

        static TextBlock Letter(string name)
        {
            var t = UI.Text(string.IsNullOrEmpty(name) ? "?" : name.Substring(0, 1), 18, UI.White, true);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            return t;
        }

        // ---------- smooth magnification (eased every frame) ----------
        void Magnify(double? mouseX)
        {
            foreach (var it in items)
            {
                if (it.Box == null) continue;
                double sc = 1;
                if (mouseX.HasValue)
                {
                    double d = Math.Abs(mouseX.Value - (it.BaseCenter - totalBase / 2));
                    double t = Math.Max(0, 1 - d / Range);
                    sc = 1 + (MaxScale - 1) * (t * t * (3 - 2 * t));
                }
                it.Target = sc;
            }
            StartLoop();
        }

        void StartLoop()
        {
            if (!Motion)
            {
                foreach (var it in items) if (it.Box != null) { it.Scale = it.Target; it.Box.Width = it.Box.Height = Math.Round(Base * it.Scale); }
                return;
            }
            if (looping) return;
            looping = true; lastFrame = clock.Elapsed.TotalSeconds;
            CompositionTarget.Rendering += Frame;
        }

        void Frame(object sender, EventArgs e)
        {
            double now = clock.Elapsed.TotalSeconds, dt = Math.Min(0.05, now - lastFrame); lastFrame = now;
            double k = 1 - Math.Exp(-dt * 20); // ~90% of the way in 115 ms, no overshoot
            bool moving = false;
            foreach (var it in items)
            {
                if (it.Box == null) continue;
                double d = it.Target - it.Scale;
                if (Math.Abs(d) > 0.002) { it.Scale += d * k; moving = true; } else it.Scale = it.Target;
                double size = Base * it.Scale;
                it.Box.Width = size; it.Box.Height = size;
            }
            if (!moving) { CompositionTarget.Rendering -= Frame; looping = false; }
        }

        // ---------- click, drag to reorder, drag up to remove, drag an open app in to keep it ----------
        Item ItemAt(DependencyObject d)
        {
            while (d != null && d != icons)
            {
                foreach (var it in items) if (it.Cell == d) return it;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }

        void OnDown(object sender, MouseButtonEventArgs e)
        {
            var it = ItemAt(e.OriginalSource as DependencyObject);
            if (it == null) return;
            press = it; pressAt = e.GetPosition(icons); dragging = false; hoverTimer.Stop();
            Fade(it.Box, 0.7, 70);
            icons.CaptureMouse();
            e.Handled = true;
        }

        // ---------- window previews: on hover, and when something is dragged onto an icon and held ----------
        readonly DispatcherTimer hoverTimer = new DispatcherTimer();
        readonly DispatcherTimer dragHold = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        Item hoverItem, dragItem;
        DateTime lastDragOver = DateTime.MinValue;

        /// Like the taskbar: rest on an open app's icon and its windows' previews appear;
        /// once they're up, moving to another open app switches straight away.
        void Hover(Item it)
        {
            if (it == hoverItem) return;
            hoverItem = it; hoverTimer.Stop();
            if (it == null) return;
            if (it.Windows.Count == 0 || it.Special)
            {
                if (picker.IsVisible) picker.Close2();          // moved onto an app with nothing open
                return;
            }
            hoverTimer.Interval = TimeSpan.FromMilliseconds(picker.IsVisible ? 90 : 420);
            hoverTimer.Start();
        }

        void ShowPreviews(Item it)
        {
            if (it?.Box == null || it.Windows.Count == 0 || PresentationSource.FromVisual(it.Box) == null) return;
            var p = it.Box.TransformToAncestor(this).Transform(new Point(it.Box.ActualWidth / 2, 0));
            ImageSource icon = null; try { if (!string.IsNullOrEmpty(it.Icon)) icon = Icons.Get(it.Icon); } catch { }
            var cell = it.Cell;
            picker.Open(it.Key, it.Name, icon, it.Windows, new Point(Left + p.X, Top + p.Y - slide.Y - 6), () => CursorOver(cell));
        }

        /// Cursor-based hit test that also works mid drag-and-drop (WPF's IsMouseOver doesn't update then).
        bool CursorOver(FrameworkElement el)
        {
            if (el == null || PresentationSource.FromVisual(el) == null || !Native.GetCursorPos(out var c)) return false;
            try
            {
                var a = el.PointToScreen(new Point(0, 0)); var b = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
                return c.x >= a.X && c.x < b.X && c.y >= a.Y - 12 && c.y < b.Y;   // a little slack towards the previews above
            }
            catch { return false; }
        }

        /// Something (a file, text, an image…) is dragged over the dock from another app.
        /// Hold it on an open app's icon for 3 s and its window previews open; rest on a preview and that
        /// window comes up so you can drop into it, just like the Windows taskbar.
        void OnDragOver(object sender, DragEventArgs e)
        {
            lastDragOver = DateTime.Now;
            bool pinnable = false;
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
                pinnable = files.Any(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase));
            e.Effects = pinnable ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;

            var it = ItemAt(e.OriginalSource as DependencyObject);
            if (it == dragItem) return;
            dragItem = it; dragHold.Stop();
            if (it == null || it.Windows.Count == 0 || it.Special) return;
            // previews already up for another app: switch quickly; otherwise wait the full hold
            dragHold.Interval = picker.IsVisible ? TimeSpan.FromMilliseconds(500) : TimeSpan.FromSeconds(3);
            dragHold.Start();
        }

        void OnMove(object sender, MouseEventArgs e)
        {
            var p = e.GetPosition(icons);
            if (press == null) { if (!dragging) { Magnify(p.X - icons.ActualWidth / 2); Hover(ItemAt(e.OriginalSource as DependencyObject)); } return; }
            if (e.LeftButton != MouseButtonState.Pressed) return;
            if (!dragging)
            {
                if (press.Fixed || (Math.Abs(p.X - pressAt.X) < 6 && Math.Abs(p.Y - pressAt.Y) < 6)) return;
                BeginDrag();
            }
            UpdateDrag(p);
        }

        void OnUp(object sender, MouseButtonEventArgs e)
        {
            var it = press;
            if (it == null) return;
            e.Handled = true;
            bool wasDragging = dragging;
            if (dragging) EndDrag();
            press = null;
            if (icons.IsMouseCaptured) icons.ReleaseMouseCapture();
            Fade(it.Box, 1, 160);
            if (!wasDragging) Click(it);
        }

        void BeginDrag()
        {
            dragging = true; removing = false;
            movable = items.Where(i => !i.Fixed && !i.Separator).ToList();
            pinnedCount = movable.Count(i => i.Pin != null);
            fromIdx = toIdx = movable.IndexOf(press);
            // settle to resting size so the slots line up under the cursor
            foreach (var it in items) if (it.Box != null) { it.Target = it.Scale = 1; it.Box.Width = it.Box.Height = Base; }
            foreach (var it in items) if (it.Cell != null) ToolTipService.SetIsEnabled(it.Cell, false);
            press.Shift.BeginAnimation(TranslateTransform.XProperty, null);
            press.Shift.BeginAnimation(TranslateTransform.YProperty, null);
            Panel.SetZIndex(press.Cell, 10);
            press.Box.BeginAnimation(OpacityProperty, null); press.Box.Opacity = 1;
        }

        void UpdateDrag(Point p)
        {
            double off = p.X - press.BaseCenter, dy = p.Y - pressAt.Y;
            press.Shift.X = off;
            press.Shift.Y = Math.Max(-90, Math.Min(0, dy));
            bool rem = press.Pin != null && dy < -55;
            if (rem != removing) { removing = rem; Fade(press.Cell, rem ? 0.35 : 1, 140); }

            int to = removing ? fromIdx : Math.Max(0, Math.Min(movable.Count - 1, fromIdx + (int)Math.Round(off / Slot)));
            if (to == toIdx) return;
            toIdx = to;
            for (int k = 0; k < movable.Count; k++)
            {
                if (k == fromIdx) continue;
                double sh = 0;
                if (fromIdx < toIdx && k > fromIdx && k <= toIdx) sh = -Slot;
                else if (toIdx < fromIdx && k >= toIdx && k < fromIdx) sh = Slot;
                SlideTo(movable[k].Shift, TranslateTransform.XProperty, sh, 170);
            }
        }

        static void SlideTo(TranslateTransform t, DependencyProperty prop, double to, int ms, double? from = null)
        {
            if (!Motion) { t.BeginAnimation(prop, null); t.SetValue(prop, to); return; }
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } };
            if (from.HasValue) a.From = from;
            t.BeginAnimation(prop, a);
        }

        void EndDrag()
        {
            dragging = false;
            var it = press;
            double oldCenter = it.BaseCenter + it.Shift.X, oldY = it.Shift.Y;
            bool changed = false;

            if (removing)
            {
                settings.Pinned.Remove(it.Pin); changed = true;           // dragged up and out of the dock
            }
            else if (toIdx != fromIdx)
            {
                if (it.Pin != null)
                {
                    int to = Math.Min(toIdx, pinnedCount - 1);
                    settings.Pinned.Remove(it.Pin); settings.Pinned.Insert(to, it.Pin); changed = true;
                }
                else if (toIdx <= pinnedCount && !string.IsNullOrEmpty(it.Launch))
                {
                    settings.Pinned.Insert(toIdx, new PinnedApp { Name = it.Name, Launch = it.Launch, Icon = it.Icon, Match = System.IO.Path.GetFileName(it.Launch) });
                    changed = true;                                           // open app dropped among the pinned ones
                }
            }

            foreach (var i in items) if (i.Cell != null) ToolTipService.SetIsEnabled(i.Cell, true);
            if (!changed)
            {
                foreach (var m in movable) { SlideTo(m.Shift, TranslateTransform.XProperty, 0, 220); SlideTo(m.Shift, TranslateTransform.YProperty, 0, 220); }
                Fade(it.Cell, 1, 160);
                return;
            }
            settings.Save();
            press = null;
            Rebuild();
            if (removing) return;
            // glide the dropped icon from where it was let go into its new place
            var n = items.FirstOrDefault(i => !i.Fixed && !i.Separator && string.Equals(i.Launch, it.Launch, StringComparison.OrdinalIgnoreCase));
            if (n?.Shift != null)
            {
                SlideTo(n.Shift, TranslateTransform.XProperty, 0, 260, oldCenter - n.BaseCenter);
                SlideTo(n.Shift, TranslateTransform.YProperty, 0, 260, oldY);
            }
        }

        void CancelDrag()
        {
            dragging = false;
            if (movable != null) foreach (var m in movable) { SlideTo(m.Shift, TranslateTransform.XProperty, 0, 220); SlideTo(m.Shift, TranslateTransform.YProperty, 0, 220); m.Cell.BeginAnimation(OpacityProperty, null); m.Cell.Opacity = 1; }
            foreach (var i in items) if (i.Cell != null) ToolTipService.SetIsEnabled(i.Cell, true);
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            foreach (var path in (string[])e.Data.GetData(DataFormats.FileDrop))
            {
                string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if (ext != ".exe" && ext != ".lnk") continue;
                string target = ext == ".lnk" ? ShortcutTarget(path) ?? path : path;
                settings.Pinned.Add(new PinnedApp { Name = System.IO.Path.GetFileNameWithoutExtension(path), Launch = path, Icon = path, Match = System.IO.Path.GetFileName(target) });
            }
            settings.Save(); Rebuild();
        }

        static string ShortcutTarget(string lnk)
        {
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                dynamic sh = Activator.CreateInstance(t);
                string target = sh.CreateShortcut(lnk).TargetPath;
                return string.IsNullOrEmpty(target) ? null : target;
            }
            catch { return null; }
        }

        ContextMenu ItemMenu(Item it)
        {
            var m = new ContextMenu(); m.Opened += (s, e) => openMenus++; m.Closed += (s, e) => openMenus = Math.Max(0, openMenus - 1);
            var open = new MenuItem { Header = "Open new window" }; open.Click += (s, e) => Launch(it);
            var close = new MenuItem { Header = "Close all windows" };
            close.Click += (s, e) => { foreach (var w in it.Windows) Native.PostMessage(w.Hwnd, 0x10, IntPtr.Zero, IntPtr.Zero); };
            var pin = new MenuItem();
            pin.Click += (s, e) =>
            {
                if (it.Pin != null) settings.Pinned.Remove(it.Pin);
                else if (!string.IsNullOrEmpty(it.Launch))
                    settings.Pinned.Add(new PinnedApp { Name = it.Name, Launch = it.Launch, Icon = it.Icon, Match = System.IO.Path.GetFileName(it.Launch) });
                settings.Save(); Rebuild();
            };
            var left = new MenuItem { Header = "Move left" }; left.Click += (s, e) => Move(it, -1);
            var right = new MenuItem { Header = "Move right" }; right.Click += (s, e) => Move(it, +1);
            m.Opened += (s, e) =>
            {
                close.IsEnabled = it.Windows.Count > 0;
                pin.Header = it.Pin != null ? "Remove from dock" : "Keep in dock";
                pin.Visibility = it.Fixed ? Visibility.Collapsed : Visibility.Visible;
                int i = it.Pin != null ? settings.Pinned.IndexOf(it.Pin) : -1;
                left.Visibility = right.Visibility = i >= 0 ? Visibility.Visible : Visibility.Collapsed;
                left.IsEnabled = i > 0; right.IsEnabled = i >= 0 && i < settings.Pinned.Count - 1;
            };
            // jump list: recent files (or folders, for File Explorer) and the app's own tasks, filled in when the menu opens
            var jump = new List<object>();
            m.Opened += (s, e) =>
            {
                foreach (var o in jump) m.Items.Remove(o);
                jump.Clear();
                string exe = System.IO.Path.GetFileName(it.Launch ?? "");
                if (string.IsNullOrEmpty(exe) || it.Special) return;
                int at = 0;
                void Add(object o) { m.Items.Insert(at++, o); jump.Add(o); }
                var recent = JumpList.For(exe);
                if (recent.Count > 0)
                {
                    Add(new MenuItem { Header = recent[0].Folder ? "Recent folders" : "Recent", IsEnabled = false });
                    foreach (var r in recent)
                    {
                        var path = r.Path;
                        var mi = new MenuItem { Header = r.Name.Replace("_", "__"), ToolTip = path };
                        try { var ic = Icons.Get(path, 32); if (ic != null) mi.Icon = new Image { Source = ic, Width = 16, Height = 16 }; } catch { }
                        mi.Click += (s2, e2) =>
                        {
                            if (r.Folder && settings.FilesOpenFolders) FilesWindow.Open(path);
                            else Open(path, null);
                        };
                        Add(mi);
                    }
                    Add(new Separator());
                }
                string priv = exe.ToLowerInvariant() switch { "chrome.exe" => "--incognito", "msedge.exe" => "--inprivate", "firefox.exe" => "-private-window", "brave.exe" => "--incognito", _ => null };
                if (priv != null)
                {
                    var p = new MenuItem { Header = "New private window" };
                    p.Click += (s2, e2) => { Bounce(it); Open(it.Launch, priv); };
                    Add(p); Add(new Separator());
                }
            };
            m.Items.Add(open); m.Items.Add(close); m.Items.Add(new Separator()); m.Items.Add(pin); m.Items.Add(left); m.Items.Add(right);
            m.Items.Add(new Separator()); m.Items.Add(KeepOnScreenItem(m));
            return m;
        }

        void Move(Item it, int dir)
        {
            int i = settings.Pinned.IndexOf(it.Pin), j = i + dir;
            if (i < 0 || j < 0 || j >= settings.Pinned.Count) return;
            (settings.Pinned[i], settings.Pinned[j]) = (settings.Pinned[j], settings.Pinned[i]);
            settings.Save(); Rebuild();
        }

        // ---------- behaviour ----------
        void Click(Item it)
        {
            if (it.Special) { Native.SendKeys(0x5B); return; }
            // Shift+click opens another copy of the app, like the Windows taskbar
            if (it.Windows.Count == 0 || Native.ShiftDown) { if (picker.IsVisible) picker.Close2(); Launch(it); return; }
            hoverTimer.Stop();
            if (it.Windows.Count > 1)
            {
                // several windows: show them all (hovering may already have) and let the user pick or close one
                ShowPreviews(it);
                return;
            }
            if (picker.IsVisible) picker.Close2();
            var fg = Native.GetForegroundWindow();
            int idx = it.Windows.FindIndex(w => w.Hwnd == fg);
            if (idx >= 0)
            {
                if (it.Windows.Count == 1) Native.ShowWindow(fg, 6);
                else Native.BringToFront(it.Windows[(idx + 1) % it.Windows.Count].Hwnd);
            }
            else Native.BringToFront(it.Windows[0].Hwnd);
        }

        void Launch(Item it)
        {
            if (string.IsNullOrEmpty(it.Launch)) return;
            Bounce(it);
            // File Explorer and Downloads open in the Files window (unless turned off)
            if (settings.FilesReplaceExplorer && System.IO.Path.GetFileName(it.Launch).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(it.Args) || it.Key == "dl" || it.Key == "bin"))
            { FilesWindow.Open(it.Key == "dl" ? "shell:Downloads" : it.Key == "bin" ? "bin" : "home"); return; }
            Open(it.Launch, it.Args);
        }

        static void Open(string file, string args)
        {
            try { Process.Start(new ProcessStartInfo(file, args ?? "") { UseShellExecute = true }); } catch { }
        }

        void Bounce(Item it)
        {
            if (!Motion || it.Lift == null) return;
            var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(760) };
            a.KeyFrames.Add(new EasingDoubleKeyFrame(-18, KeyTime.FromPercent(0.22), new CubicEase { EasingMode = EasingMode.EaseOut }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(0.46), new CubicEase { EasingMode = EasingMode.EaseIn }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(-8, KeyTime.FromPercent(0.66), new CubicEase { EasingMode = EasingMode.EaseOut }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(0.86), new CubicEase { EasingMode = EasingMode.EaseIn }));
            it.Lift.BeginAnimation(TranslateTransform.YProperty, a);
        }
    }
}
