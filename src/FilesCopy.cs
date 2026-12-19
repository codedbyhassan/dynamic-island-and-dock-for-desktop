using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Island
{
    /// Files window: our own copy engine, so copies show real progress (percent, speed, time left) with Pause and Cancel.
    internal partial class FilesWindow
    {
        delegate int CopyProgress(long total, long done, long streamSize, long streamDone, int streamNo, int reason, IntPtr src, IntPtr dst, IntPtr data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CopyFileEx(string from, string to, CopyProgress progress, IntPtr data, ref int cancel, int flags);

        enum CopyResult { Done, Cancelled, Failed }

        sealed class CopyJob
        {
            public long Total, Done; public int Files, FilesDone; public string Current;
            public volatile bool Cancel; public readonly ManualResetEventSlim Running = new ManualResetEventSlim(true);
            public readonly List<string> Remaining = new List<string>();   // top-level items not finished, for the fallback
            public string Error;
        }

        /// Copies (or moves, by copy + delete) the items into target with progress. Failed: Remaining lists what's left.
        async Task<(CopyResult result, CopyJob job)> CopyWithProgress(List<string> items, string target, bool move)
        {
            var job = new CopyJob();
            // the plan: every file under every item, with its size
            var plan = await Task.Run(() =>
            {
                var l = new List<(string top, string src, string dst, long size, bool dir)>();
                foreach (var it in items)
                {
                    var dst = System.IO.Path.Combine(target, Leaf(it));
                    if (Directory.Exists(it))
                    {
                        l.Add((it, it, dst, 0, true));
                        try
                        {
                            foreach (var d in Directory.EnumerateDirectories(it, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }))
                                l.Add((it, d, System.IO.Path.Combine(dst, System.IO.Path.GetRelativePath(it, d)), 0, true));
                            foreach (var f in Directory.EnumerateFiles(it, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }))
                            {
                                long sz = 0; try { sz = new FileInfo(f).Length; } catch { }
                                l.Add((it, f, System.IO.Path.Combine(dst, System.IO.Path.GetRelativePath(it, f)), sz, false));
                            }
                        }
                        catch { }
                    }
                    else { long sz = 0; try { sz = new FileInfo(it).Length; } catch { } l.Add((it, it, dst, sz, false)); }
                }
                return l;
            });
            job.Total = plan.Sum(p => p.size); job.Files = plan.Count(p => !p.dir);

            var card = ProgressCard(job, $"{(move ? "Moving" : "Copying")} to {NameOf(target)}", target);
            CopyResult result = CopyResult.Done;
            try
            {
                result = await Task.Run(() =>
                {
                    long before = 0;
                    var finishedTops = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var grp in plan.GroupBy(p => p.top))
                    {
                        foreach (var p in grp)
                        {
                            if (job.Cancel) return CopyResult.Cancelled;
                            job.Running.Wait();
                            if (p.dir) { try { Directory.CreateDirectory(p.dst); } catch (Exception ex) { job.Error = ex.Message; return Fail(grp.Key); } continue; }
                            job.Current = System.IO.Path.GetFileName(p.src);
                            int cancel = 0; long fileStart = before;
                            CopyProgress cb = (total, done, ss, sd, sn, reason, s, d, data) =>
                            {
                                job.Done = fileStart + done;
                                if (job.Cancel) return 1;            // PROGRESS_CANCEL: Windows removes the half-copied file
                                if (!job.Running.IsSet) job.Running.Wait();   // pausing just holds the copy here
                                return job.Cancel ? 1 : 0;
                            };
                            if (!CopyFileEx(p.src, p.dst, cb, IntPtr.Zero, ref cancel, 0))
                            {
                                int err = Marshal.GetLastWin32Error();
                                if (job.Cancel || err == 1235) return CopyResult.Cancelled;   // ERROR_REQUEST_ABORTED
                                job.Error = new System.ComponentModel.Win32Exception(err).Message;
                                return Fail(grp.Key);
                            }
                            GC.KeepAlive(cb);
                            before += p.size; job.Done = before; job.FilesDone++;
                        }
                        // a move is a copy that then removes the original, item by item once it's safely there
                        if (move) { try { if (Directory.Exists(grp.Key)) Directory.Delete(grp.Key, true); else File.Delete(grp.Key); } catch { } }
                        finishedTops.Add(grp.Key);
                    }
                    return CopyResult.Done;

                    CopyResult Fail(string top)
                    {
                        job.Remaining.AddRange(items.Where(i => !finishedTops.Contains(i)));
                        return CopyResult.Failed;
                    }
                });
            }
            finally { card(); }
            return (result, job);
        }

        /// The transfer card: folder + title with a ⋯ menu (Pause / Cancel), a big "68% completed", a segmented bar,
        /// "32 of 47 files" with the speed on the right, and a footer with the current file and time left.
        Action ProgressCard(CopyJob job, string title, string target)
        {
            const int Ticks = 46;
            const string Orange = "#F7931E", Green = "#22C55E";
            string track = P.Dark ? "#2E2E36" : "#E7E7EA";

            // header: folder icon, title, ⋯ button
            var folder = Ico(G.Folder, P.Sub, 17, 1.7); folder.Margin = new Thickness(0, 0, 9, 0);
            var head = Txt(title, 14, P.Sub);
            var more = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(9), Background = Br(P.Dark ? "#26FFFFFF" : "#F7F7F8"), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Child = Ico("M6 12h.01M12 12h.01M18 12h.01", P.Text, 16, 2.6), ToolTip = Tip("Pause or cancel") };
            var headRow = new DockPanel();
            DockPanel.SetDock(more, Dock.Right); DockPanel.SetDock(folder, Dock.Left);
            headRow.Children.Add(more); headRow.Children.Add(folder); headRow.Children.Add(head);

            // big percentage
            var pct = new TextBlock { FontFamily = UI.Font, FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = Br(P.Text), Text = "0%", VerticalAlignment = VerticalAlignment.Bottom };
            var word = Txt("completed", 14, P.Text); word.VerticalAlignment = VerticalAlignment.Bottom; word.Margin = new Thickness(8, 0, 0, 5);
            var pctRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 8) };
            pctRow.Children.Add(pct); pctRow.Children.Add(word);

            // segmented bar
            var segs = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = Ticks };
            var ticks = new Border[Ticks];
            for (int i = 0; i < Ticks; i++) { ticks[i] = new Border { CornerRadius = new CornerRadius(2), Margin = new Thickness(1.2, 0, 1.2, 0), Background = Brushes.Transparent }; segs.Children.Add(ticks[i]); }
            var bar = new Border { Height = 34, CornerRadius = new CornerRadius(8), Background = Br(track), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), Padding = new Thickness(3, 4, 3, 4), Child = segs };

            // counts and speed
            var count = Txt("", 14, P.Text);
            var speedText = Txt("", 14, Green);
            var countRow = new DockPanel { Margin = new Thickness(0, 10, 0, 14) };
            DockPanel.SetDock(speedText, Dock.Right); countRow.Children.Add(speedText); countRow.Children.Add(count);

            var top = Col(headRow, pctRow, bar, countRow);
            top.Margin = new Thickness(18, 16, 18, 0);
            var foot = Txt("Getting ready…", 13, P.Dark ? "#8A8A96" : "#9A9AA3");
            var footer = new Border { BorderBrush = Br(P.Line), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(18, 12, 18, 14), Child = foot };

            var card = new Border
            {
                Tag = "busy", Width = 380, Background = Br(P.Menu), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
                Effect = Shadow(P.Dark ? 0.5 : 0.12, 26), Child = Col(top, footer),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 20, 44), Opacity = 0
            };

            // ⋯ menu: Pause / Resume, Cancel
            more.MouseLeftButtonUp += (s, e) =>
            {
                var m = new ContextMenu { PlacementTarget = more, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                bool running = job.Running.IsSet;
                m.Items.Add(MI(running ? "Pause" : "Resume", () => { if (running) job.Running.Reset(); else job.Running.Set(); }, null, running ? "M6 5h4v14H6zM14 5h4v14h-4z" : Glyph.Play));
                m.Items.Add(MI("Cancel", () => { job.Cancel = true; job.Running.Set(); }, null, G.Close, Danger));
                m.Items.Add(new Separator());
                m.Items.Add(MI("Open " + NameOf(target), () => Navigate(target, true), null, G.Folder));
                m.IsOpen = true;
            };

            var sw = Stopwatch.StartNew(); long lastDone = 0; double speed = 0; var lastT = TimeSpan.Zero; bool shown = false; int lastLit = -1; bool lastPaused = false;
            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            tick.Tick += (s, e) =>
            {
                if (!shown && sw.ElapsedMilliseconds > 350) { shown = true; toastLayer?.Children.Add(card); Fade(card, 1, 160); }
                double frac = job.Total > 0 ? Math.Min(1, (double)job.Done / job.Total) : job.Files > 0 ? (double)job.FilesDone / job.Files : 0;
                bool paused = !job.Running.IsSet;
                int lit = (int)Math.Round(frac * Ticks);
                if (lit != lastLit || paused != lastPaused)
                {
                    var on = Br(paused ? (P.Dark ? "#6B6B75" : "#B5B5BD") : Orange);
                    for (int i = 0; i < Ticks; i++) ticks[i].Background = i < lit ? on : Brushes.Transparent;
                    lastLit = lit; lastPaused = paused;
                }
                pct.Text = (int)(frac * 100) + "%";
                word.Text = paused ? "paused" : "completed";
                var dt = (sw.Elapsed - lastT).TotalSeconds;
                if (dt >= 0.5 && !paused)
                {
                    double inst = (job.Done - lastDone) / dt;
                    speed = speed <= 0 ? inst : speed * 0.7 + inst * 0.3;   // smoothed
                    lastDone = job.Done; lastT = sw.Elapsed;
                }
                count.Text = job.Files > 1 ? $"{job.FilesDone} of {job.Files} files" : $"{Downloads.Size(job.Done)} of {Downloads.Size(job.Total)}";
                speedText.Text = paused ? "" : speed > 1 ? Downloads.Size((long)speed) + "/s" : "";
                string eta = !paused && speed > 1 && job.Total > job.Done ? BatteryInfo.Duration((int)((job.Total - job.Done) / speed)) + " left" : "";
                foot.Text = string.Join(" · ", new[] { job.Current, eta, job.Files > 1 ? $"{Downloads.Size(job.Done)} of {Downloads.Size(job.Total)}" : null }.Where(x => !string.IsNullOrEmpty(x)));
            };
            tick.Start();
            return () => { tick.Stop(); toastLayer?.Children.Remove(card); };
        }

        static bool SameVolume(string a, string b)
        {
            try { return string.Equals(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(a)), System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }
    }
}
