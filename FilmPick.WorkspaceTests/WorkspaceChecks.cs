using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FilmPick;

// 直接在内存中测量、排版和渲染生产 XAML。没有 Show、桌面输入或对个人目录的读写。
public partial class MainWindow
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--thumbnail-worker"]) return VideoPlayer.RunThumbnailWorker();
        if (args.Length is < 1 or > 2) throw new ArgumentException("用法：输出父目录 [合成视频样本文件夹]");
        var area = Directory.CreateDirectory(Path.Combine(Path.GetFullPath(args[0]), "gallery-" + Guid.NewGuid().ToString("N"))).FullName;
        Console.WriteLine(area);
        var application = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.InitializeComponent();
        var window = new MainWindow(area) { scanningInBenchmark = true };
        window.Content = null;
        window.Layout.Background = window.Background;
        window.Layout.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, window.Foreground);
        window.Layout.SetValue(System.Windows.Documents.TextElement.FontSizeProperty, window.FontSize);
        window.Layout.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, window.FontFamily);
        window.VersionLabel.Text = "媒体选片工作台  /  离屏测试";
        var code = 1;
        window.Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                await window.WorkspaceChecks(args.ElementAtOrDefault(1));
                code = 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); }
            finally
            {
                await window.DrainThumbnails();
                window.OnClosed(window, EventArgs.Empty);
                window.Dispatcher.InvokeShutdown();
            }
        });
        Dispatcher.Run();
        return code;
    }

    private async Task WorkspaceChecks(string? fixtures)
    {
        static void Assert(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }
        var size = new Size(1230, 760);
        void ArrangeWorkspace()
        {
            Layout.Measure(size);
            Layout.Arrange(new Rect(size));
            Layout.UpdateLayout();
        }
        async Task Render(string name)
        {
            ArrangeWorkspace();
            await Dispatcher.InvokeAsync(ArrangeWorkspace, DispatcherPriority.ApplicationIdle);
            var image = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
            image.Render(Layout);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(Path.Combine(appData, name + ".png"));
            encoder.Save(stream);
        }
        var folder = Directory.CreateDirectory(Path.Combine(appData, "合成素材")).FullName;
        for (var i = 0; i < 90; i++)
        {
            var width = i % 5 == 1 ? 240 : 360;
            var height = i % 5 == 1 ? 360 : 240;
            var pixels = new byte[width * height * 3];
            for (int y = 0, p = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                pixels[p++] = (byte)(55 + (i * 43 % 112) + x * 80 / width);
                pixels[p++] = (byte)(36 + (i * 19 % 104) + (height - y) * 100 / height);
                pixels[p++] = (byte)(40 + (i * 61 % 125) + y * 90 / height);
            }
            var frame = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
            var jpeg = new JpegBitmapEncoder();
            jpeg.Frames.Add(BitmapFrame.Create(frame));
            using var file = File.Create(Path.Combine(folder, $"摄影样片_{i:000}.jpg"));
            jpeg.Save(file);
        }
        root = folder;
        FolderLabel.Text = Path.GetFileName(folder);
        catalog = Catalog.Scan(folder, false);
        store = new Store(folder, appData);
        AttachmentsChanged();
        ArrangeWorkspace();
        BuildQueue(Kind.Photo);
        ArrangeWorkspace();
        Assert(SelectionSize == 1 && CurrentIndex == 0, "初始单选");
        Assert(KeyConflict(new()) == null && KeyHint("", WorkAction.SelectAll).Contains("Ctrl+A") &&
               KeyHint("", WorkAction.Deselect).Contains("Ctrl+D"), "快捷键绑定无冲突");
        Queue.SelectedIndex = 3;
        Assert(CurrentIndex == 3 && CurrentRow?.Relative == rows[3].Relative, "原生 ListBox 选中行同步光标");
        Queue.SelectedIndex = 0;
        RunShortcut(WorkAction.Gallery);
        ArrangeWorkspace();
        await Dispatcher.InvokeAsync(ArrangeWorkspace, DispatcherPriority.ApplicationIdle);
        var grid = FindQueueVisual<ThumbnailGrid>(Queue)!;
        Assert(grid is { Gallery: true, Columns: >= 3 } && Queue.Parent == GalleryHost, "独立图库和多列布局");
        SyncThumbnailQueue();
        await thumbnailLoop;
        Assert(rows[0].Thumbnail != null && rows[^1].Thumbnail == null && thumbnailTargets.Count < rows.Count, "仅加载视口及缓冲区");
        ToggleAsset(rows[3]);
        Assert(SelectionSize == 2 && CurrentIndex == 3, "跳选");
        ExtendTo(rows[6], false);
        Assert(SelectionSize == 4 && CurrentIndex == 6 && Queue.SelectedItems.Contains(rows[3]), "范围选择");
        ToggleAsset(rows[1]);
        ExtendTo(rows[2], true);
        Assert(SelectionSize == 6 && CurrentIndex == 2, "追加范围");
        RunShortcut(WorkAction.Pick);
        Assert(selected == 6 && SelectionSize == 6 && CurrentIndex == 2 && GetMark(rows[0].Relative) == Mark.None, "批量旗标不跳片");
        RunShortcut(WorkAction.Stars4);
        Assert(rows.Count(item => item.Rating == 4) == 6, "批量评分");
        await Render("gallery");
        var originalSelection = Queue.SelectedItems.Cast<Row>().Select(row => row.Relative).ToHashSet();
        SetOrder(new(SortField.Rating, true));
        Assert(SelectionSize == 6 && originalSelection.SetEquals(Queue.SelectedItems.Cast<Row>().Select(row => row.Relative)), "排序保留选择");
        Filter = new(Name: "_00");
        RefreshQueue();
        SelectVisible();
        Assert(SelectionSize == 10 && rows.Count == 10, "只全选当前十条结果");
        Filter = new(Stars: 1 << 4);
        RefreshQueue();
        Assert(SelectionSize == 6 && rows.Count == 6, "隐藏项目退出选择");
        SetRating(2);
        Assert(rows.Count == 0 && SelectionSize == 0 && !PickButton.IsEnabled, "批改筛选条件后无意外选择");
        RunShortcut(WorkAction.SelectAll);
        Assert(Empty.Visibility == Visibility.Visible && PreviewTitle.Text.Contains("没有匹配") &&
               SelectionSize == 0 && !SelectAllButton.IsEnabled, "空图库禁用全选且显示筛选提示");
        Filter = new();
        SetOrder(new());
        NameFilter.Text = "_08";
        RunShortcut(WorkAction.SelectAll);
        Assert(SelectionSize == 10 && rows.All(item => item.Name.Contains("_08")), "搜索尚未刷新时全选先更新结果");
        ClearNameSearch(this, new RoutedEventArgs());
        SelectVisible();
        Assert(SelectionSize == 90 && GetMark("摄影样片_089.jpg") == Mark.None, "全选不改变旗标");
        SetMark(Mark.Reject);
        Assert(rejected == 90 && selected == 0, "批量排除");
        UndoMark();
        await WaitUntil(() => !undoingMark, "整批撤销");
        Assert(selected == 6 && rejected == 0 && originalSelection.All(path => GetMark(path) == Mark.Pick), "一次撤销恢复不同的原旗标");
        RunShortcut(WorkAction.Deselect);
        Assert(SelectionSize == 0 && CurrentIndex == -1 && !RatingStrip.IsEnabled && selected == 6, "取消选择不清除分级");
        SelectOnly(rows[4]);
        SelectionKey(new(Key.Down, ModifierKeys.Shift), false);
        Assert(SelectionSize == grid.Columns + 1 && CurrentIndex == grid.Columns + 4, "按网格列数扩展选择");
        var chosenCount = SelectionSize;
        ChangeQueuePresentation(false);
        ArrangeWorkspace();
        Assert(!gallery && SelectionSize == chosenCount && Queue.Parent == QueueLayout, "返回文字列表保留选择");
        await Render("list");
        ChangeQueuePresentation(true);
        ArrangeWorkspace();
        Assert(SelectionSize == chosenCount && !strip && thumbnailView, "缩略图保留选择");
        ChangeQueuePresentation(true, true);
        ArrangeWorkspace();
        Assert(SelectionSize == chosenCount && strip, "胶片带保留选择");
        await Render("strip");
        SetGallery(true);
        GallerySize.Value = 144;
        ArrangeWorkspace();
        grid = FindQueueVisual<ThumbnailGrid>(Queue)!;
        Assert(grid.Columns > 4 && grid.TileWidth == 144 && !strip, "图库尺寸生效");
        grid.SetVerticalOffset(grid.ExtentHeight);
        ArrangeWorkspace();
        Assert(grid.FirstVisible > 0 && Queue.ItemContainerGenerator.ContainerFromIndex(89) != null, "图库可滚动到底部");
        SelectVisible();
        grid.SetVerticalOffset(0);
        ArrangeWorkspace();
        Assert(Queue.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem { IsSelected: true }, "回收后恢复选择外观");
        size = new Size(996, 612);
        SetLibraryVisible(true);
        ArrangeWorkspace();
        SyncThumbnailQueue();
        await thumbnailLoop;
        await Render("compact");
        Assert(SelectionToolbar.TranslatePoint(new Point(SelectionToolbar.DesiredSize.Width, 0), Layout).X <=
               FileToolbar.TranslatePoint(new Point(), Layout).X, "最小窗口工具栏无重叠");
        Assert(Queue.ActualWidth > 400 && OpenPreviewButton.ActualHeight > 0 && BatchCount.ActualWidth > 0, "紧凑布局保留关键控件");
        SetLibraryVisible(false);
        Assert(SelectionKey(new(Key.Escape), false) && SelectionSize == 0 && gallery, "Esc 先取消多选且保留图库");
        SelectOnly(rows[4]);
        Assert(SelectionKey(new(Key.Enter), false) && !gallery && CurrentIndex == 4 && strip, "Enter 预览并恢复原胶片带");
        SetGallery(true);
        ArrangeWorkspace();
        DeselectAssets();
        ToggleMulti(this, new RoutedEventArgs());
        ToggleAsset(rows[0]);
        ToggleAsset(rows[2]);
        ToggleMulti(this, new RoutedEventArgs());
        Assert(SelectionSize == 2 && !additiveSelection, "完成多选后仍可批量操作");
        SetMark(Mark.Reject);
        File.AppendAllText(Path.Combine(folder, rows[2].Relative), "changed");
        UndoMark();
        await WaitUntil(() => !undoingMark, "身份核对");
        Assert(GetMark(rows[0].Relative) == Mark.None && GetMark(rows[2].Relative) == Mark.Reject && StatusLine.Text.Contains("跳过 1"), "仅跳过身份失效的条目");
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "metadata", "exiftool.exe")))
        {
            await DrainThumbnails();
            testingGradeWrites = true;
            var paths = new[] { rows[80].Relative, rows[81].Relative };
            var blocked = new Store(folder, Path.Combine(folder, rows[0].Relative));
            var savedStore = store;
            store = blocked;
            Assert(!QueueGrades(paths.Select(path => (path, new GradeChange(Stars: 5)))) &&
                   gradeOutbox.Entries.Count == 0 && gradeTask.IsCompleted, "无法落盘时整批回退");
            store = savedStore;
            var history = PreviousMarks(paths, Mark.Pick);
            Assert(ApplyMarks(paths.Select(path => (path, Mark.Pick)).ToArray()), "提交两张照片的旗标");
            markHistory.Push(history);
            Assert(QueueGrades(paths.Select(path => (path, new GradeChange(Stars: 5)))), "写入中追加批量星级");
            await gradeTask;
            Assert(gradeOutbox.Entries.Count == 0 && gradeFailures.Count == 0, "分级写入完成 " + string.Join(" | ", gradeFailures.Values));
            var absolute = paths.Select(path => Path.Combine(folder, path)).ToArray();
            using (var reader = new CaptureReader())
            {
                var values = await reader.Read(absolute, CancellationToken.None);
                Assert(absolute.All(file => values[file] is { Rating: 5, Flag: Mark.Pick }), "回读两张 JPEG 的实际星级和旗标");
            }
            UndoMark();
            await WaitUntil(() => !undoingMark, "照片撤销");
            await gradeTask;
            using (var reader = new CaptureReader())
            {
                var values = await reader.Read(absolute, CancellationToken.None);
                Assert(absolute.All(file => values[file] is { Rating: 5, Flag: not Mark.Pick }), "照片整批撤销旗标后保留星级");
            }
            testingGradeWrites = false;
        }
        if (fixtures != null)
        {
            await DrainThumbnails();
            foreach (var name in new[] { "HEVC_00.mov", "HEVC_00.LRF", "H264_00.mp4", "avc-intra.MXF" })
                File.Copy(Path.Combine(fixtures, name), Path.Combine(folder, name));
            catalog = Catalog.Scan(folder, false);
            AttachmentsChanged();
            BuildQueue(Kind.Video);
            size = new Size(1230, 760);
            ArrangeWorkspace();
            Assert(rows.Count == 3 && SelectionSize == 1 && !additiveSelection && gallery, "切换照片视频隔离选择");
            SelectVisible();
            SetRating(5);
            SetMark(Mark.Pick);
            SyncThumbnailQueue();
            await thumbnailLoop;
            await Render("video");
            Assert(rows.All(item => item.Thumbnail != null && item.Rating == 5 && item.Mark == Mark.Pick) && player == null,
                "MOV、MP4、MXF 图库预览与批量编辑，不启动主播放器");
            Assert(new Archive(folder, store).Plan(catalog, session, GetMark).Any(g => g.Members.Length == 2 && g.Main == "HEVC_00.mov"),
                "已选影片保留其 LRF 分组");
            await OpenDrop(new[] { "HEVC_00.LRF", "HEVC_00.mov", "avc-intra.MXF", "摄影样片_001.jpg" }
                .Select(name => Path.Combine(folder, name)).ToArray());
            Assert(SelectionSize == 2 && CurrentRow?.Relative == "HEVC_00.mov" && StatusLine.Text.Contains("另有 1 组"),
                "拖入多个文件，按首项类型勾选并去重代理");
            await OpenDrop([Path.Combine(folder, "HEVC_00.mov")]);
            Assert(SelectionSize == 1 && CurrentRow?.Relative == "HEVC_00.mov", "拖入当前单个文件取消其他选择");
            var other = Directory.CreateDirectory(Path.Combine(appData, "另一目录")).FullName;
            var newNames = new[] { "A.jpg", "B.jpg", "C.jpg" }.Select(name => Path.Combine(other, name)).ToArray();
            foreach (var name in newNames) File.Copy(Path.Combine(folder, "摄影样片_001.jpg"), name);
            await OpenDrop([newNames[1], newNames[0]]);
            await indexTask;
            Assert(CurrentRow?.Relative == "B.jpg" && SelectionSize == 2 && rows.Count == 3 && view == Kind.Photo,
                "跨目录拖入同类素材后保留第一条及其余勾选");
        }
        await DrainThumbnails();
        catalog = new();
        for (var n = 0; n < 10000; n++)
        {
            var file = $"sample_{n:00000}.jpg";
            catalog.Ordered.Add(file);
            catalog.Main[file] = Kind.Photo;
            catalog.Files[file] = new(file, new(1, 0, (ulong)n, 0, 0, 10));
        }
        AttachmentsChanged();
        BuildQueue(Kind.Photo);
        ArrangeWorkspace();
        var watch = Stopwatch.StartNew();
        SelectVisible();
        Assert(SelectionSize == 10000 && Queue.ItemContainerGenerator.ContainerFromIndex(5000) == null,
            $"一万条虚拟数据全选，用时 {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        ToggleAsset(rows[7459]);
        Assert(SelectionSize == 9999 && !Queue.SelectedItems.Contains(rows[7459]),
            $"从一万条中取消一条，用时 {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        SetOrder(new(SortField.Name, true));
        Assert(SelectionSize == 9999, $"逆序并保留选择，用时 {watch.ElapsedMilliseconds} ms");
        RunShortcut(WorkAction.Deselect);
        Assert(SelectionSize == 0, "大目录取消选择");
        Console.WriteLine("PASS: workspace");
    }
}
