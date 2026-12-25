using System.IO;

namespace FilmPick;

public partial class MainWindow
{
    private sealed record MarkEdit(string Relative, Task<Mark?> Previous, Mark Applied, Stamp Original)
    {
        public Stamp Identity { get; set; } = Original;
    }
    private readonly Stack<MarkEdit[]> markHistory = new();

    private readonly Dictionary<string, Task<Mark?>> markBaselines = new(Paths.Comparer);
    private bool undoingMark;

    private MarkEdit[] PreviousMarks(string[] targets, Mark applied)
    {
        var edits = new List<MarkEdit>();
        var missing = new Dictionary<string, (CaptureAsset Asset, Mark Displayed, TaskCompletionSource<Mark?> Source)>(Paths.Comparer);
        foreach (var path in targets)
        {
            var displayed = GetMark(path);
            Task<Mark?> previous;
            if (!UsesStandardGrades(path) || PendingFor(path)?.Change.Flag != null ||
                publishedGrades.GetValueOrDefault(path)?.Flag != null ||
                capture.GetValueOrDefault(path)?.Metadata is { Failed: false })
            {
                if (displayed == applied) continue;
                previous = Task.FromResult<Mark?>(displayed);
            }
            else if (markBaselines.TryGetValue(path, out var baseline)) previous = baseline;
            else
            {
                var source = new TaskCompletionSource<Mark?>(TaskCreationOptions.RunContinuationsAsynchronously);
                missing[path] = (CaptureAssetFor(root!, catalog, catalog.Files, attached, path), displayed, source);
                previous = markBaselines[path] = source.Task;
            }
            edits.Add(new(path, previous, applied, catalog.Files[path].Stamp));
        }
        // 索引尚未完成时共用一个读取进程，避免全选数千张照片时逐张启动工具。
        if (missing.Count != 0)
            _ = Task.Run(async () =>
            {
                try
                {
                    await new CaptureIndex().Read(missing.Values.Select(item => item.Asset).ToArray(), batch =>
                    {
                        foreach (var (path, capture) in batch)
                        {
                            var item = missing[path];
                            item.Source.TrySetResult(capture.Metadata.Failed ? null : capture.Metadata.Flag ?? item.Displayed);
                        }
                    }, CancellationToken.None);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException) { }
                finally { foreach (var item in missing.Values) item.Source.TrySetResult(null); }
            });
        return edits.ToArray();
    }

    private async void UndoMark()
    {
        if (busy || undoingMark || root == null) return;
        var current = catalog;
        undoingMark = true;
        try
        {
            while (markHistory.TryPeek(out var batch))
            {
                var directory = root;
                await Task.WhenAll(batch.Select(entry => entry.Previous));
                if (batch.Any(entry => PendingFor(entry.Relative) != null)) await gradeTask;
                if (busy || current != catalog || !markHistory.TryPeek(out var latest) || latest != batch) return;
                var verified = await Task.Run(() =>
                {
                    var found = new Dictionary<string, Stamp?>(Paths.Comparer);
                    foreach (var entry in batch)
                    {
                        try { found[entry.Relative] = NativeFiles.Inspect(Paths.Below(directory, entry.Relative), current.Volume); }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                        { found[entry.Relative] = null; }
                    }
                    return found;
                });
                if (busy || current != catalog || !markHistory.TryPeek(out latest) || latest != batch) return;
                var restore = new List<(string Path, Mark Value)>();
                var skipped = 0;
                foreach (var entry in batch)
                {
                    if (entry.Previous.Result is not { } previous || !current.Main.ContainsKey(entry.Relative) ||
                        current.Files[entry.Relative].Stamp != entry.Identity || verified[entry.Relative] != entry.Identity)
                    {
                        skipped++;
                        continue;
                    }
                    if (previous != entry.Applied) restore.Add((entry.Relative, previous));
                }
                if (restore.Count > 0 && !ApplyMarks(restore.ToArray())) return;
                markHistory.Pop();
                if (restore.Count == 0 && skipped == 0) continue;
                if (restore.Count != 0) RefreshQueue(restore: batch.Length == 1 ? restore[0].Path : null);
                Status(skipped > 0 ? $"已撤销 {restore.Count} 项旗标，跳过 {skipped} 项已变化或无法核对的素材。" :
                    batch.Length == 1 ? "已撤销旗标 · " + Path.GetFileName(batch[0].Relative) : $"已撤销 {restore.Count} 项旗标");
                return;
            }
            Status("没有可撤销的旗标操作。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Status("无法撤销旗标：" + error.Message);
        }
        finally { undoingMark = false; }
    }

    private string GradeStorageLabel(string path)
    {
        if (catalog.Main[path] == Kind.Video) return "仅 FilmPick";
        if (catalog.RawCompanions.TryGetValue(path, out var raw))
            return Path.GetExtension(raw).Equals(".dng", StringComparison.OrdinalIgnoreCase) ? "写回两份原片" : "照片＋XMP";
        return Catalog.IsRaw(path) && !Path.GetExtension(path).Equals(".dng", StringComparison.OrdinalIgnoreCase) ? "写入 XMP" : "写回照片";
    }
}
