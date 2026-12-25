using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FilmPick;

public partial class MainWindow
{
    private readonly ThumbnailVideoClient thumbnailVideo = new();
    private readonly ThumbnailCache thumbnailBases = new();
    private readonly ThumbnailCache thumbnailLooks = new();
    private readonly Dictionary<ThumbnailKey, Row> thumbnailTargets = new();
    private readonly HashSet<ThumbnailKey> finishedThumbnails = new();
    private DispatcherTimer thumbnailTimer = null!;
    private DataTemplate? queueTextTemplate;
    private ItemsPanelTemplate? queueTextPanel;
    private bool thumbnailView;
    private Lut? thumbnailLook;
    private ThumbnailKey? thumbnailWorking;
    private bool gradingThumbnail;
    private CancellationTokenSource? thumbnailCancel;
    private Task thumbnailLoop = Task.CompletedTask;

    private readonly record struct ThumbnailKey(Kind Kind, PhotoFile Main, PhotoFile? Companion);

    private void InitializeThumbnailQueue()
    {
        queueTextTemplate = Queue.ItemTemplate;
        queueTextPanel = Queue.ItemsPanel;
        thumbnailTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(55) };
        thumbnailTimer.Tick += (_, _) =>
        {
            thumbnailTimer.Stop();
            SyncThumbnailQueue();
        };
        Queue.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => ScheduleThumbnails()));
        Queue.SizeChanged += (_, _) => ScheduleThumbnails();
        ApplyQueuePresentation();
    }

    private void ShowTextQueue(object sender, RoutedEventArgs args) => ChangeQueuePresentation(false);
    private void ShowThumbnailQueue(object sender, RoutedEventArgs args) => ChangeQueuePresentation(true);

    private bool strip, gallery, galleryWidthChanged;
    private (Catalog Source, string Path, double Position, bool Proxy, VideoDecodeMode? Decode)? galleryPlayback;

    private void ToggleGallery(object sender, RoutedEventArgs args) => SetGallery(!gallery);

    private void OpenFromGallery(object sender, RoutedEventArgs args)
    {
        if (gallery && CurrentRow != null) SetGallery(false, true);
    }

    private void GallerySizeChanged(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (GallerySizeLabel == null) return;
        GallerySizeLabel.Text = $"{args.NewValue:0} px";
        galleryWidthChanged = true;
        ui = ui with { GalleryWidth = args.NewValue };
    }

    private void SetGallery(bool show, bool open = false)
    {
        if (busy || gallery == show) return;
        if (show && view == Kind.Video && CurrentRow != null && videoReady)
            galleryPlayback = (catalog, CurrentRow.Relative, position, usingProxy, videoLoad?.Decode);
        gallery = show;
        if (show)
        {
            lutApplying = false;
            _ = player?.Stop();
        }
        ApplyQueuePresentation();
        ShowCurrent(open && !MultiSelecting);
        if (!show) galleryPlayback = null;
        UpdateControls();
        var item = CurrentRow;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (show != gallery || CurrentRow != item) return;
            if (item != null) Queue.ScrollIntoView(item);
            Queue.Focus();
            ScheduleThumbnails();
        });
    }

    private void ScrollStrip(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (!strip || FindQueueVisual<ThumbnailGrid>(Queue) is not { Strip: true } grid) return;
        grid.SetHorizontalOffset(grid.HorizontalOffset - grid.RowShift(0, 1) * e.Delta / 120d);
        e.Handled = true;
    }

    private void ShowStrip(object sender, RoutedEventArgs args) => ChangeQueuePresentation(true, true);

    private void ApplyStripLayout()
    {
        Grid.SetRow(QueueShell, strip ? 2 : 0);
        Grid.SetColumnSpan(QueueShell, strip ? 5 : 1);
        Grid.SetColumnSpan(Queue, strip ? 4 : 1);
        QueueHeading.Visibility = QueueSplitter.Visibility = strip ? Visibility.Collapsed : Visibility.Visible;
        StripSplitter.Visibility = strip ? Visibility.Visible : Visibility.Collapsed;
        void Move(FrameworkElement element, int col, int row)
        {
            Grid.SetColumn(element, strip ? col : 0);
            Grid.SetRow(element, strip ? 0 : row);
        }
        Move(ModePanel, 1, 1);
        Move(FilterPanel, 2, 2);
        Move(FlagPanel, 3, 4);
        var widths = QueueLayout.ColumnDefinitions;
        widths[0].Width = strip ? new GridLength(136) : new GridLength(1, GridUnitType.Star);
        widths[1].Width = new(strip ? 122 : 0);
        widths[2].Width = strip ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        widths[3].Width = new(strip ? 168 : 0);
        ModePanel.Margin = strip ? new Thickness(0,5,8,7) : new Thickness(0,13,0,8);
        FlagPanel.Margin = new Thickness(0,strip ? 1 : 10,0,0);
        FilterPanel.Orientation = strip ? Orientation.Horizontal : Orientation.Vertical;
        FilterPanel.VerticalAlignment = VerticalAlignment.Center;
        FilterPanel.Margin = new Thickness(0,0,0,strip ? 0 : 8);
        SearchPanel.Width = strip ? 128 : double.NaN;
        SortPanel.Width = strip ? 187 : double.NaN;
        ViewPanel.Width = strip ? 180 : double.NaN;
        SortPanel.Margin = ViewPanel.Margin = strip ? new Thickness(6,0,0,0) : new Thickness(0,6,0,0);
        Totals.MaxWidth = strip ? Math.Max(0, Workspace.ActualWidth - 985) : double.PositiveInfinity;
        Totals.TextTrimming = TextTrimming.CharacterEllipsis;
        Totals.TextWrapping = strip ? TextWrapping.NoWrap : TextWrapping.Wrap;
        ApplyWorkspaceWidths();
        UpdateBottomLayout();
    }

    private void ChangeQueuePresentation(bool images, bool film = false)
    {
        if (busy || (!gallery && thumbnailView == images && strip == film)) return;
        var grid = FindQueueVisual<ThumbnailGrid>(Queue);
        var scroll = FindQueueVisual<ScrollViewer>(Queue);
        var first = grid?.FirstVisible ?? (int)(scroll?.VerticalOffset ?? 0);
        var selectedIndex = CurrentIndex;
        var anchor = selectedIndex >= 0 ? selectedIndex : first;
        var item = rows.ElementAtOrDefault(anchor);
        if (item == null) item = CurrentRow;
        ui = view == Kind.Photo ? ui with { PhotoThumbnails = images, PhotoStrip = film } : ui with { VideoThumbnails = images, VideoStrip = film };
        if (gallery) { SetGallery(false); SaveUi(); return; }
        ApplyQueuePresentation();
        SaveUi();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (gallery || thumbnailView != images || strip != film || CurrentIndex != selectedIndex) return;
            if (item != null && visibleRows.GetValueOrDefault(item.Relative) is { } current) Queue.ScrollIntoView(current);
            Queue.Focus();
            ScheduleThumbnails();
        });
    }

    private void ApplyQueuePresentation()
    {
        var images = view == Kind.Photo ? ui.PhotoThumbnails : ui.VideoThumbnails;
        var oldStrip = strip;
        strip = !gallery && (view == Kind.Photo ? ui.PhotoStrip : ui.VideoStrip);
        images |= strip || gallery;
        var moveQueue = gallery != (Queue.Parent == GalleryHost);
        if (moveQueue)
        {
            // 四种视图共用同一个选择集合、缩略图调度和滚动面板。
            ((Grid)Queue.Parent).Children.Remove(Queue);
            (gallery ? GalleryHost : QueueLayout).Children.Add(Queue);
        }
        GalleryHost.Visibility = GalleryTools.Visibility = gallery ? Visibility.Visible : Visibility.Collapsed;
        CaptureButton.Visibility = gallery ? Visibility.Collapsed : Visibility.Visible;
        QueueHeading.Text = gallery ? "图库浏览" : "素材队列";
        GalleryLabel.Text = gallery ? "返回预览" : "图库";
        GalleryButton.ToolTip = KeyHint(gallery ? "返回预览" : "打开图库", WorkAction.Gallery);
        AutomationProperties.SetName(GalleryButton, GalleryLabel.Text);
        AutomationProperties.SetName(Queue, gallery ? "素材图库" : "素材列表");
        ApplyStripLayout();
        foreach (var choice in new[] { QueueTextButton, QueueGridButton, StripButton, GalleryButton })
        {
            bool selected = choice == (gallery ? GalleryButton : strip ? StripButton : images ? QueueGridButton : QueueTextButton);
            choice.Foreground = (Brush)FindResource(selected ? "Accent" : "Ink");
            choice.Background = (Brush)FindResource(selected ? "Selected" : "Panel");
            choice.BorderBrush = (Brush)FindResource(selected ? "Accent" : "Panel");
            AutomationProperties.SetHelpText(choice, selected ? "当前视图" : "");
        }
        Queue.Tag = view == Kind.Photo ? 2d / 3 : 9d / 16;
        if (!moveQueue && thumbnailView == images && strip == oldStrip) return;
        thumbnailView = images;
        var wasBuilding = building;
        building = true;
        try
        {
            Queue.ItemTemplate = images ? (DataTemplate)Queue.Resources[gallery ? "GalleryCard" : strip ? "StripCard" : "ThumbnailCard"] : queueTextTemplate;
            Queue.ItemsPanel = images ? (ItemsPanelTemplate)Queue.Resources[gallery ? "GalleryItems" : strip ? "StripItems" : "ThumbnailGridItems"] : queueTextPanel;
            Queue.ItemContainerStyle = images ? (Style)Queue.Resources[gallery ? "GalleryItem" : "ThumbnailItem"] : null;
            Queue.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty,
                strip ? ScrollBarVisibility.Disabled : images ? ScrollBarVisibility.Visible : ScrollBarVisibility.Auto);
            Queue.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, strip ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled);
        }
        finally { building = wasBuilding; }

        if (images) ScheduleThumbnails();
        else
        {
            PauseThumbnails();
            thumbnailVideo.Stop();
        }
    }

    private static T? FindQueueVisual<T>(DependencyObject element) where T : DependencyObject
    {
        if (element is T match) return match;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
            if (FindQueueVisual<T>(VisualTreeHelper.GetChild(element, index)) is { } child) return child;
        return null;
    }

    private void ScheduleThumbnails()
    {
        if (!thumbnailView || busy || root == null || thumbnailTimer == null || thumbnailTimer.IsEnabled) return;
        thumbnailTimer.Start();
    }

    private void PauseThumbnails()
    {
        thumbnailTimer?.Stop();
        thumbnailCancel?.Cancel();
        foreach (var row in thumbnailTargets.Values) row.Thumbnail = null;
        thumbnailTargets.Clear();
        finishedThumbnails.Clear();
    }

    private async Task DrainThumbnails()
    {
        PauseThumbnails();
        await thumbnailLoop;
        thumbnailVideo.Stop();
    }

    private void RefreshThumbnailLook()
    {
        var look = lutOn ? lut : null;
        if (ReferenceEquals(look, thumbnailLook)) return;
        thumbnailLook = look;
        thumbnailLooks.Clear();
        finishedThumbnails.Clear();
        if (gradingThumbnail) thumbnailCancel?.Cancel();
        foreach (var (key, row) in thumbnailTargets)
            row.Thumbnail = thumbnailBases.TryGet(key, out var image) ? image : null;
        ScheduleThumbnails();
    }

    private void SyncThumbnailQueue()
    {
        if (!thumbnailView || busy || root == null || rows.Count == 0) { PauseThumbnails(); return; }
        if (FindQueueVisual<ThumbnailGrid>(Queue) is not { ViewportHeight: > 0 } grid) { ScheduleThumbnails(); return; }
        var next = new Dictionary<ThumbnailKey, Row>();
        void Add(int index)
        {
            var row = rows[index];
            if (!catalog.Files.TryGetValue(row.Relative, out var media)) return;
            string? companion;
            if (view == Kind.Photo)
                companion = catalog.RawCompanions.GetValueOrDefault(row.Relative);
            else
            {
                var proxies = attached[row.Relative].Where(file => Path.GetExtension(file).Equals(".lrf", StringComparison.OrdinalIgnoreCase))
                    .Take(2).ToArray();
                companion = proxies.Length == 1 ? proxies[0] : null;
            }
            var key = new ThumbnailKey(view, new(Paths.Below(root, row.Relative), media.Stamp),
                companion != null && catalog.Files.TryGetValue(companion, out var related)
                    ? new PhotoFile(Paths.Below(root, companion), related.Stamp) : null);
            next.TryAdd(key, row);
        }

        if (CurrentIndex >= grid.FirstVisible && CurrentIndex < grid.VisibleEnd) Add(CurrentIndex);
        for (var index = Math.Max(0, grid.FirstVisible); index < Math.Min(rows.Count, grid.BufferedEnd); index++) Add(index);
        foreach (var (key, row) in thumbnailTargets)
            if (!ReferenceEquals(next.GetValueOrDefault(key), row))
            {
                row.Thumbnail = null;
                finishedThumbnails.Remove(key);
            }
        thumbnailTargets.Clear();
        foreach (var (key, row) in next)
        {
            thumbnailTargets.Add(key, row);
            if (finishedThumbnails.Contains(key)) continue;
            if (thumbnailLook != null && thumbnailLooks.TryGet(key, out var graded))
            {
                row.Thumbnail = graded;
                finishedThumbnails.Add(key);
            }
            else if (thumbnailBases.TryGet(key, out var original))
            {
                row.Thumbnail = original;
                if (original == null || thumbnailLook == null) finishedThumbnails.Add(key);
            }
        }
        if (thumbnailWorking is { } active && !thumbnailTargets.ContainsKey(active) &&
            (active.Kind != Kind.Video || view != Kind.Video || gradingThumbnail)) thumbnailCancel?.Cancel();
        if (thumbnailLoop.IsCompleted) thumbnailLoop = WorkThumbnails();
    }

    private async Task WorkThumbnails()
    {
        while (TryNextThumbnail(out var key, out var source))
        {
            using var request = new CancellationTokenSource();
            thumbnailCancel = request;
            thumbnailWorking = key;
            var token = request.Token;
            var look = thumbnailLook;
            gradingThumbnail = source != null;
            try
            {
                if (source != null && look != null)
                {
                    var graded = await Task.Run(() => look.Transform(source, token, parallelism: 1), token);
                    if (token.IsCancellationRequested || !ReferenceEquals(look, thumbnailLook)) continue;
                    thumbnailLooks.Set(key, graded);
                    if (thumbnailTargets.TryGetValue(key, out var row))
                    {
                        row.Thumbnail = graded;
                        finishedThumbnails.Add(key);
                    }
                }
                else
                {
                    var original = await ReadThumbnail(key, token);
                    for (int retry = 0; original == null && retry < 2 && thumbnailTargets.ContainsKey(key); retry++)
                    {
                        await Task.Delay(150 * (retry + 1), token);
                        if (!thumbnailTargets.ContainsKey(key)) break;
                        original = await ReadThumbnail(key, token);
                    }
                    if (token.IsCancellationRequested) continue;
                    thumbnailBases.Set(key, original);
                    if (thumbnailTargets.TryGetValue(key, out var row))
                    {
                        row.Thumbnail = original;
                        if (original == null || thumbnailLook == null) finishedThumbnails.Add(key);
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) when (IsThumbnailError(error))
            {
                if (!token.IsCancellationRequested)
                {
                    if (source != null && ReferenceEquals(look, thumbnailLook)) thumbnailLooks.Set(key, source);
                    else if (source == null) thumbnailBases.Set(key, null);
                    if (thumbnailTargets.ContainsKey(key)) finishedThumbnails.Add(key);
                }
            }
            finally
            {
                thumbnailCancel = null;
                thumbnailWorking = null;
                gradingThumbnail = false;
            }
        }
    }

    private bool TryNextThumbnail(out ThumbnailKey next, out BitmapSource? original)
    {
        foreach (var key in thumbnailTargets.Keys)
            if (!finishedThumbnails.Contains(key) &&
                (!thumbnailBases.TryGet(key, out original) ||
                 (original != null && thumbnailLook != null && !thumbnailLooks.TryGet(key, out _))))
            {
                next = key;
                return true;
            }
        next = default;
        original = null;
        return false;
    }

    private Task<BitmapSource?> ReadThumbnail(ThumbnailKey key, CancellationToken token)
    {
        if (key.Kind == Kind.Video)
            return thumbnailVideo.Read(new(key.Main.Path, key.Companion?.Path), token);
        return Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            var box = new PreviewBox(ThumbnailVideoClient.Edge, ThumbnailVideoClient.Edge);
            if (Catalog.IsRaw(key.Main.Path)) return RawPreview.ReadEmbedded(key.Main.Path, box, token)?.Image;
            try { return Photos.ReadPhoto(key.Main.Path, box).Image; }
            catch (Exception error) when (IsThumbnailError(error) && key.Companion is { } raw)
            {
                return RawPreview.ReadEmbedded(raw.Path, box, token)?.Image;
            }
        }, token);
    }

    private static bool IsThumbnailError(Exception error) =>
        error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException
            or System.Runtime.InteropServices.ExternalException;

    private sealed class ThumbnailCache
    {
        private const long ByteLimit = 32L * 1024 * 1024;
        private readonly Dictionary<ThumbnailKey, (BitmapSource? Image, long Cost, long Used)> entries = new();
        private long bytes, clock;

        public bool TryGet(ThumbnailKey key, out BitmapSource? image)
        {
            if (entries.TryGetValue(key, out var entry))
            {
                image = entry.Image;
                entries[key] = (entry.Image, entry.Cost, ++clock);
                return true;
            }
            image = null;
            return false;
        }

        public void Set(ThumbnailKey key, BitmapSource? image)
        {
            if (entries.Remove(key, out var removed)) bytes -= removed.Cost;
            var cost = image == null ? 0 : (long)image.PixelHeight * image.PixelWidth * Math.Max(4, (image.Format.BitsPerPixel + 7) / 8);
            entries[key] = (image, cost, ++clock);
            bytes += cost;
            while (bytes > ByteLimit || entries.Count > 256)
            {
                var oldest = entries.MinBy(pair => pair.Value.Used);
                entries.Remove(oldest.Key);
                bytes -= oldest.Value.Cost;
            }
        }

        public void Clear() { entries.Clear(); bytes = 0; }
    }
}
