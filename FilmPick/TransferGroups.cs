using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace FilmPick;

public partial class MainWindow
{
    private static string SizeText(long bytes) => bytes >= 1000_000_000 ?
        $"{bytes / 1e9:0.00} GB" : $"{bytes / 1e6:0.0} MB";

    private async Task TransferGroups(CopyGroup[] groups)
    {
        if (archive is not { } job || !SaveSession()) return;
        SetBusy(true, "正在复制归档…");
        try
        {
            await StopVideo();
            while (groups.Length > 0)
            {
                var panel = new StackPanel { Margin = new Thickness(24) };
                var title = new TextBlock { FontSize = 18, Text = "准备复制", TextTrimming = TextTrimming.CharacterEllipsis };
                var bar = new ProgressBar { Height = 7, Margin = new Thickness(0,18,0,12), Foreground = (Brush)FindResource("Accent") };
                var detail = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 48 };
                var stop = new Button { Content = "安全停止", HorizontalAlignment = HorizontalAlignment.Right };
                panel.Children.Add(title); panel.Children.Add(bar); panel.Children.Add(detail); panel.Children.Add(stop);
                var window = new Window { Owner = this, Content = panel, Title = "FilmPick · 复制归档", Width = 560,
                    SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Background = (Brush)FindResource("Surface"), Foreground = (Brush)FindResource("Ink") };
                int requested = 0;
                bool done = false;
                stop.Click += (_, _) => { Interlocked.Exchange(ref requested, 1); stop.IsEnabled = false; stop.Content = "完成本组后停止…"; };
                window.Closing += (_, e) => { if (!done) { e.Cancel = true; stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); } };
                var elapsed = Stopwatch.StartNew();
                long copied = 0, previous = 0, last = -150;
                long total = groups.Sum(g => g.Members.Sum(x => x.SourceStamp.Length));
                var starts = new long[groups.Length + 1];
                for (int i = 0; i < groups.Length; i++)
                    starts[i + 1] = starts[i] + groups[i].Members.Sum(x => x.SourceStamp.Length);
                var fractions = new Dictionary<string, double>(Paths.Comparer);
                double processedBytes = 0;
                job.StopRequested = () => Volatile.Read(ref requested) != 0;
                job.Report = (file, phase, n, length) =>
                {
                    if (phase == "复制") { copied += Math.Max(0, n - previous); previous = n; }
                    var index = job.Processed;
                    var part = length == 0 ? 0 : n / (double)length;
                    if (phase == "检查")
                    {
                        fractions.Clear();
                        processedBytes = starts[index - 1];
                    }
                    var fraction = phase switch
                    {
                        "校验" or "比较副本" => .5 + part / 2,
                        "复制" or "比较原片" => part / 2,
                        _ => 0
                    };
                    var previousPart = fractions.GetValueOrDefault(file);
                    if (fraction > previousPart)
                    {
                        processedBytes += (fraction - previousPart) * length;
                        fractions[file] = fraction;
                    }
                    var percent = Math.Min(99.9, processedBytes * 100 / Math.Max(1, total));
                    if (elapsed.ElapsedMilliseconds - last < 100) return;
                    last = elapsed.ElapsedMilliseconds;
                    var speed = copied / Math.Max(.1, elapsed.Elapsed.TotalSeconds);
                    var eta = percent > 0 && elapsed.Elapsed.TotalSeconds > 1 ? $"约 {elapsed.Elapsed.TotalSeconds * (100 - percent) / percent:0} 秒" : "估算中";
                    var value = percent;
                    var text = $"第 {index} / {groups.Length} 组    ·    {phase} {part:P0}    ·    预计剩余 {eta}\n已复制 {SizeText(copied)}    ·    清单 {SizeText(total)}    ·    平均 {SizeText((long)speed)}/s";
                    Dispatcher.BeginInvoke(() => { title.Text = phase + "   " + file; bar.Value = value; detail.Text = text; });
                };
                ArchiveResult result;
                try
                {
                    window.Show();
                    IsEnabled = false;
                    result = await Task.Run(() => job.Run(groups));
                }
                finally
                {
                    job.Report = null; job.StopRequested = null;
                    done = true; IsEnabled = true; window.Close(); ReloadJournal();
                }
                var summary = $"成功 {result.Completed} · 已存在 {result.Unchanged} · 冲突 {result.Conflicts} · 失败 {job.Failed.Count} · 未处理 {groups.Length-job.Processed}";
                Status(summary);
                if (result.Issues.Count > 0) DetailDialog.Show(this, "归档报告", summary, result.Issues);
                if (result.RecoveryNeeded || requested != 0 || job.Failed.Count == 0 ||
                    MessageBox.Show(this, "仅重试失败项？", "归档报告", MessageBoxButton.YesNo) != MessageBoxResult.Yes) break;
                groups = job.Failed.ToArray();
            }
        }
        catch (Exception error) { Fail("归档中止", error); }
        finally { SetBusy(false); ShowCurrent(); }
    }
}