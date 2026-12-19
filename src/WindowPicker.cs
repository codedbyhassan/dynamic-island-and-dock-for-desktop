using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Island
{
    /// Pops up above a dock icon, like the Windows taskbar's thumbnails: a live preview of each of the app's
    /// windows with its title. Click one to switch to it, or its ✕ to close it. While dragging something,
    /// resting on a preview brings that window up so you can drop into it.
    internal class WindowPicker : Window
    {
        const double CardW = 210, ThumbH = 124;
        readonly StackPanel row = new StackPanel { Orientation = Orientation.Horizontal };
        readonly Border card;
        readonly List<(Border box, IntPtr win, IntPtr thumb)> previews = new List<(Border, IntPtr, IntPtr)>();
        readonly DispatcherTimer leave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        IntPtr hwnd;
        Func<bool> overAnchor = () => false;
        public string ForKey;

        public WindowPicker()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight; Title = "Windows";
            card = new Border
            {
                Background = UI.Br("#F01C1C1E"), BorderBrush = UI.Br("#26FFFFFF"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18), Padding = new Thickness(10), Child = row, Margin = new Thickness(8)
            };
            Content = card;
            SourceInitialized += (s, e) => { hwnd = new WindowInteropHelper(this).Handle; Native.MakeOverlay(hwnd); };
            // Cursor-based (not IsMouseOver), so it also works while something is being dragged over it.
            leave.Tick += (s, e) => { if (!Native.CursorIn(hwnd) && !overAnchor()) Close2(); };
            AllowDrop = true;
            DragOver += (s, e) => { e.Effects = DragDropEffects.None; e.Handled = true; };
            // follow the previews every frame only while they're showing: a frame hook left on makes WPF redraw
            // 60 times a second for as long as the app runs
            IsVisibleChanged += (s, e) => { CompositionTarget.Rendering -= OnFrame; if (IsVisible) CompositionTarget.Rendering += OnFrame; };
            peek.Tick += (s, e) => { peek.Stop(); if (peekWin != IntPtr.Zero) Native.RaiseForDrop(peekWin); };
        }

        void OnFrame(object s, EventArgs e) { if (IsVisible) PlaceThumbs(); }

        // while dragging, resting on a preview brings that window up so the drop can land in it
        readonly DispatcherTimer peek = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        IntPtr peekWin;

        public void Open(string key, string appName, ImageSource icon, List<AppWindow> windows, Point anchorTopCenter, Func<bool> overAnchor)
        {
            this.overAnchor = overAnchor;
            // already showing these exact windows: leave it as it is (no flicker while the mouse wanders)
            if (IsVisible && ForKey == key && previews.Count == windows.Count && windows.TrueForAll(w => previews.Exists(p => p.win == w.Hwnd)))
            { leave.Start(); return; }
            ForKey = key;
            Clear();
            foreach (var w in windows) row.Children.Add(Card(w, appName, icon));
            if (!IsVisible) { Opacity = 0; Show(); }
            UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(this);
            Left = Math.Max(4, Math.Min(SystemParameters.PrimaryScreenWidth - ActualWidth - 4, anchorTopCenter.X - ActualWidth / 2));
            Top = anchorTopCenter.Y - ActualHeight + 4;
            Native.RaiseTopmost(hwnd);
            foreach (var p in previews.ToArray()) { }
            Register();
            leave.Start();
            if (SystemParameters.ClientAreaAnimation)
            {
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
                var t = new TranslateTransform(0, 10); card.RenderTransform = t;
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
            else Opacity = 1;
        }

        FrameworkElement Card(AppWindow w, string appName, ImageSource icon)
        {
            var thumbBox = new Border { Width = CardW, Height = ThumbH, CornerRadius = new CornerRadius(10), Background = UI.Br("#2C2C2E") };
            if (icon != null) thumbBox.Child = new Image { Source = icon, Width = 40, Height = 40, Opacity = 0.6 };
            var title = UI.Text(string.IsNullOrWhiteSpace(w.Title) ? appName : w.Title, 12, UI.White);
            title.MaxWidth = CardW - 34; title.Margin = new Thickness(2, 0, 0, 0); title.VerticalAlignment = VerticalAlignment.Center;
            var close = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = UI.Br("#3A3A3C"), Cursor = Cursors.Hand, Opacity = 0, Child = UI.Icon(Glyph.Close, UI.White, 11, 2.4), ToolTip = UI.Tip("Close this window") };
            close.MouseEnter += (s, e) => close.Background = UI.Br(UI.Red);
            close.MouseLeave += (s, e) => close.Background = UI.Br("#3A3A3C");
            var top = new DockPanel { Height = 26, Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(close, Dock.Right); top.Children.Add(close);
            if (icon != null) { var ic = new Image { Source = icon, Width = 16, Height = 16, Margin = new Thickness(2, 0, 4, 0) }; DockPanel.SetDock(ic, Dock.Left); top.Children.Add(ic); }
            top.Children.Add(title);
            var inner = new StackPanel(); inner.Children.Add(top); inner.Children.Add(thumbBox);
            var cell = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(8), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = inner, Margin = new Thickness(2, 0, 2, 0) };
            cell.MouseEnter += (s, e) => { cell.Background = UI.Br("#14FFFFFF"); close.Opacity = 1; };
            cell.MouseLeave += (s, e) => { cell.Background = Brushes.Transparent; close.Opacity = 0; };
            close.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                Native.PostMessage(w.Hwnd, 0x10, IntPtr.Zero, IntPtr.Zero);   // WM_CLOSE: the app may still ask to save
                Unregister(); row.Children.Remove(cell); previews.RemoveAll(p => p.win == w.Hwnd);
                if (row.Children.Count == 0) Close2(); else { UpdateLayout(); Register(); }
            };
            cell.MouseLeftButtonUp += (s, e) => { Close2(); Native.BringToFront(w.Hwnd); };
            cell.AllowDrop = true;
            cell.DragEnter += (s, e) =>
            {
                cell.Background = UI.Br("#22FFFFFF");
                if (peekWin != w.Hwnd) { peekWin = w.Hwnd; peek.Stop(); peek.Start(); }
            };
            cell.DragOver += (s, e) => { e.Effects = DragDropEffects.None; e.Handled = true; };
            cell.DragLeave += (s, e) =>
            {
                cell.Background = Brushes.Transparent;
                if (peekWin == w.Hwnd) { peek.Stop(); peekWin = IntPtr.Zero; }
            };
            previews.Add((thumbBox, w.Hwnd, IntPtr.Zero));
            return cell;
        }

        void Register()
        {
            Unregister();
            for (int i = 0; i < previews.Count; i++)
            {
                var p = previews[i];
                if (hwnd != IntPtr.Zero && Native.DwmRegisterThumbnail(hwnd, p.win, out var th) == 0) previews[i] = (p.box, p.win, th);
            }
            PlaceThumbs();
        }

        void Unregister()
        {
            for (int i = 0; i < previews.Count; i++)
                if (previews[i].thumb != IntPtr.Zero) { Native.DwmUnregisterThumbnail(previews[i].thumb); previews[i] = (previews[i].box, previews[i].win, IntPtr.Zero); }
        }

        void PlaceThumbs()
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            foreach (var p in previews)
            {
                if (p.thumb == IntPtr.Zero || PresentationSource.FromVisual(p.box) == null) continue;
                Point o; try { o = p.box.TransformToAncestor(this).Transform(new Point(0, 0)); } catch { continue; }
                double bx = o.X * dpi.DpiScaleX, by = o.Y * dpi.DpiScaleY, bw = p.box.ActualWidth * dpi.DpiScaleX, bh = p.box.ActualHeight * dpi.DpiScaleY;
                var props = new Native.DWM_THUMBNAIL_PROPERTIES { dwFlags = 0x1 | 0x4 | 0x8 | 0x10, opacity = (byte)(255 * Math.Max(0, Math.Min(1, Opacity))), fVisible = true, fSourceClientAreaOnly = false };
                if (Native.DwmQueryThumbnailSourceSize(p.thumb, out var sz) == 0 && sz.x > 0 && sz.y > 0)
                {
                    double sc = Math.Min(bw / sz.x, bh / sz.y); double dw = sz.x * sc, dh = sz.y * sc;
                    double dx = bx + (bw - dw) / 2, dy = by + (bh - dh) / 2;
                    props.rcDestination = new Native.RECT { left = (int)dx, top = (int)dy, right = (int)(dx + dw), bottom = (int)(dy + dh) };
                }
                else props.rcDestination = new Native.RECT { left = (int)bx, top = (int)by, right = (int)(bx + bw), bottom = (int)(by + bh) };
                Native.DwmUpdateThumbnailProperties(p.thumb, ref props);
            }
        }

        void Clear() { Unregister(); previews.Clear(); row.Children.Clear(); }

        public void Close2() { leave.Stop(); peek.Stop(); peekWin = IntPtr.Zero; Clear(); ForKey = null; Hide(); }
    }
}
