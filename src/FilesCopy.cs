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

            var card = ProgressCard(job, $"{(move ? "Moving" : "Copying")} {Count(items.Count)} to {NameOf(target)}");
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

        /// The progress card: title, bar, "45% · 120 MB of 260 MB · 35 MB/s · 4s left", Pause and Cancel. Returns its remover.
        Action ProgressCard(CopyJob job, string title)
        {
            var bar = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Br(P.Line), Margin = new Thickness(0, 10, 0, 8) };
            var fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Br(P.Accent), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            bar.Child = fill;
            var head = Txt(title, 12.5, P.Text, true);
            var line = Txt("Getting ready…", 11.5, P.Sub);
            var file = Txt("", 11, P.Sub);
            var pause = PillBtn("Pause", () => { });
            var cancel = PillBtn("Cancel", () => { job.Cancel = true; job.Running.Set(); });
            pause.Click += (s, e) =>
            {
                if (job.Running.IsSet) { job.Running.Reset(); ((TextBlock)pause.Content).Text = "Resume"; }
                else { job.Running.Set(); ((TextBlock)pause.Content).Text = "Pause"; }
            };
            var btns = Row(8, pause, cancel); btns.Margin = new Thickness(0, 10, 0, 0); btns.HorizontalAlignment = HorizontalAlignment.Right;
            var card = new Border
            {
                Tag = "busy", Width = 330, Background = Br(P.Menu), BorderBrush = Br(P.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(P.Radius + 4),
                Padding = new Thickness(16, 12, 16, 12), Effect = Shadow(P.Dark ? 0.5 : 0.18, 22), Child = Col(head, bar, line, file, btns),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 20, 44), Opacity = 0
            };
            var sw = Stopwatch.StartNew(); long lastDone = 0; double speed = 0; var lastT = TimeSpan.Zero; bool shown = false;
            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            tick.Tick += (s, e) =>
            {
                if (!shown && sw.ElapsedMilliseconds > 350) { shown = true; toastLayer?.Children.Add(card); Fade(card, 1, 160); }
                double frac = job.Total > 0 ? Math.Min(1, (double)job.Done / job.Total) : job.Files > 0 ? (double)job.FilesDone / job.Files : 0;
                fill.Width = Math.Max(0, (card.Width - 34) * frac);
                var dt = (sw.Elapsed - lastT).TotalSeconds;
                if (dt >= 0.5 && job.Running.IsSet)
                {
                    double inst = (job.Done - lastDone) / dt;
                    speed = speed <= 0 ? inst : speed * 0.7 + inst * 0.3;   // smoothed
                    lastDone = job.Done; lastT = sw.Elapsed;
                }
                string eta = speed > 1 && job.Total > job.Done ? " · " + BatteryInfo.Duration((int)((job.Total - job.Done) / speed)) + " left" : "";
                line.Text = !job.Running.IsSet ? $"Paused at {(int)(frac * 100)}%"
                          : $"{(int)(frac * 100)}% · {Downloads.Size(job.Done)} of {Downloads.Size(job.Total)}" + (speed > 1 ? $" · {Downloads.Size((long)speed)}/s" : "") + eta;
                file.Text = job.Current ?? "";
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
