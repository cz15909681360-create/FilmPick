using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FilmPick;

// 一次更新原生多选集合，避免逐项触发预览和滚动。虚拟化回收卡片时选择仍在 ListBox 中。
public sealed class AssetList : ListBox
{
    public static readonly DependencyProperty GalleryWidthProperty = DependencyProperty.Register(
        nameof(GalleryWidth), typeof(double), typeof(AssetList), new PropertyMetadata(200d));
    public double GalleryWidth
    {
        get => (double)GetValue(GalleryWidthProperty);
        set => SetValue(GalleryWidthProperty, value);
    }

    internal void ReplaceSelection(IEnumerable items) => SetSelectedItems(items);
}

public partial class MainWindow
{
    // Extended 模式的 SelectedItem 通常是最先选中的项目，预览和范围终点则跟随当前光标。
    private Row? cursor, rangeAnchor;
    private Row? CurrentRow
    {
        get => cursor;
        set
        {
            if (cursor == value) return;
            if (cursor != null) cursor.IsCurrent = false;
            cursor = value;
            if (cursor != null) cursor.IsCurrent = true;
        }
    }
    private int CurrentIndex => CurrentRow?.Index ?? -1;
    private bool additiveSelection;
    private int SelectionSize => Queue.SelectedItems.Count;
    private bool MultiSelecting => additiveSelection || SelectionSize > 1;

    private void SelectRow(object sender, SelectionChangedEventArgs args)
    {
        if (building || busy || args.OriginalSource != Queue) return;
        var active = args.AddedItems.OfType<Row>().LastOrDefault() ?? Queue.SelectedItems.OfType<Row>().LastOrDefault();
        rangeAnchor = active;
        ActivateSelection(active, true);
    }

    private void ActivateSelection(Row? active, bool navigate)
    {
        if (active != CurrentRow)
        {
            CurrentRow = active;
            ShowCurrent(navigate && !MultiSelecting);
        }
        UpdateControls();
    }

    private void SelectAssets(IReadOnlyList<Row> items, Row? active, bool navigate = false)
    {
        building = true;
        try
        {
            ReplaceSelection(items);
        }
        finally { building = false; }
        ActivateSelection(active, navigate);
    }

    private void ReplaceSelection(IReadOnlyList<Row> items)
    {
        if (items.Count == 0) Queue.UnselectAll();
        else if (items.Count == rows.Count) Queue.SelectAll();
        else if (items.Count > 512 && rows.Count - items.Count <= 8)
        {
            // 全选后仅排除个别条目时，避免 WPF 按每个已选对象重新查找下标。
            var retained = items.ToHashSet();
            Queue.SelectAll();
            foreach (var row in rows)
                if (!retained.Contains(row)) Queue.SelectedItems.Remove(row);
        }
        else Queue.ReplaceSelection(items);
    }

    private void SelectOnly(Row row, bool navigate = true)
    {
        rangeAnchor = row;
        SelectAssets([row], row, navigate);
    }

    private void ToggleMulti(object sender, RoutedEventArgs args)
    {
        if (busy || rows.Count == 0) return;
        additiveSelection = !additiveSelection;
        if (additiveSelection && SelectionSize <= 1)
        {
            rangeAnchor = null;
            SelectAssets([], null);
        }
        else UpdateControls();
        Queue.Focus();
    }

    private void SelectAllVisible(object sender, RoutedEventArgs args) => SelectVisible();
    private void SelectVisible()
    {
        if (busy || root == null) return;
        if (searchTimer.IsEnabled) { searchTimer.Stop(); RefreshQueue(); }
        if (rows.Count == 0) return;
        rangeAnchor = CurrentRow ?? rows[0];
        SelectAssets(rows, rangeAnchor);
        Queue.Focus();
    }

    private void ClearSelectionClick(object sender, RoutedEventArgs args) => DeselectAssets();
    private void DeselectAssets()
    {
        if (busy) return;
        rangeAnchor = null;
        additiveSelection = false;
        SelectAssets([], null);
        Queue.Focus();
    }

    private void QueuePointerDown(object sender, MouseButtonEventArgs args)
    {
        if (busy || args.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(Queue, source) is not ListBoxItem { DataContext: Row row } container) return;
        var check = false;
        for (var item = source; item != null && item != container && item is Visual; item = VisualTreeHelper.GetParent(item))
            if (item is FrameworkElement { Tag: "SelectTile" }) { check = true; break; }
        var modifiers = Keyboard.Modifiers;
        var extend = modifiers.HasFlag(ModifierKeys.Shift);
        var toggle = modifiers.HasFlag(ModifierKeys.Control) || check || additiveSelection;
        if (gallery && args.ClickCount == 2 && !check && modifiers == ModifierKeys.None)
        {
            args.Handled = true;
            SelectOnly(row, false);
            SetGallery(false, true);
            return;
        }
        // 普通点选继续走系统 ListBox，保留焦点、触控和辅助功能。
        if (!extend && !toggle) { rangeAnchor = row; return; }
        args.Handled = true;
        Queue.Focus();
        if (extend) ExtendTo(row, modifiers.HasFlag(ModifierKeys.Control));
        else ToggleAsset(row);
    }

    private void ToggleAsset(Row row)
    {
        rangeAnchor = row;
        var chosen = Queue.SelectedItems;
        var index = chosen.IndexOf(row);
        building = true;
        try
        {
            if (index >= 0) chosen.RemoveAt(index);
            else chosen.Add(row);
        }
        finally { building = false; }
        var active = index < 0 ? row : CurrentRow;
        if (index >= 0 && active == row) active = chosen.Count == 0 ? null : (Row)chosen[^1]!;
        ActivateSelection(active, false);
    }

    private void ExtendTo(Row row, bool keep)
    {
        rangeAnchor ??= CurrentRow ?? rows[0];
        var first = Math.Min(rangeAnchor.Index, row.Index);
        var count = Math.Abs(rangeAnchor.Index - row.Index) + 1;
        var range = rows.GetRange(first, count);
        if (keep) range = Queue.SelectedItems.Cast<Row>().Union(range).ToList();
        SelectAssets(range, row);
    }

    private bool SelectionKey(WorkKey key, bool repeat)
    {
        if (key.Modifiers == ModifierKeys.None && key.Key == Key.Escape)
        {
            if (repeat) return true;
            if (MultiSelecting) DeselectAssets();
            else if (gallery) SetGallery(false);
            else return false;
            return true;
        }
        if (gallery && key.Modifiers == ModifierKeys.None && key.Key == Key.Enter &&
            Keyboard.FocusedElement is not System.Windows.Controls.Primitives.ButtonBase && CurrentRow != null)
        {
            if (!repeat) SetGallery(false, true);
            return true;
        }

        var shift = key.Modifiers.HasFlag(ModifierKeys.Shift);
        if (rows.Count == 0 || (!gallery && (!shift || key.Key is not (Key.Up or Key.Down))) ||
            key.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift or (ModifierKeys.Shift | ModifierKeys.Control)))
            return false;
        var columns = gallery ? FindQueueVisual<ThumbnailGrid>(Queue)?.Columns ?? 1 : 1;
        var target = key.Key switch
        {
            Key.Left => CurrentIndex - 1,
            Key.Right => CurrentIndex + 1,
            Key.Up => CurrentIndex - columns,
            Key.Down => CurrentIndex + columns,
            Key.Home => 0,
            Key.End => rows.Count - 1,
            _ => (int?)null
        };
        if (target == null) return false;
        var next = rows[Math.Clamp(CurrentIndex < 0 && key.Key != Key.End ? 0 : target.Value, 0, rows.Count - 1)];
        if (shift) ExtendTo(next, key.Modifiers.HasFlag(ModifierKeys.Control));
        else SelectOnly(next);
        Queue.ScrollIntoView(next);
        return true;
    }

    private void UpdateSelectionTools()
    {
        var count = SelectionSize;
        var enabled = !busy && rows.Count != 0;
        MultiButton.IsEnabled = enabled;
        MultiButton.Content = additiveSelection ? "完成" : "多选";
        MultiButton.Background = (Brush)FindResource(additiveSelection ? "Selected" : "Chrome");
        SelectAllButton.IsEnabled = enabled && count < rows.Count;
        ClearSelectionButton.IsEnabled = !busy && (count != 0 || additiveSelection);
        SelectionCount.Text = enabled && (count != 1 || additiveSelection) ? $"已勾选 {count} 项" : "";
        BatchCount.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        BatchCount.Text = $"批量 · {count} 项";
        AttachmentButton.Visibility = count > 1 ? Visibility.Collapsed : Visibility.Visible;
        AutoBox.IsEnabled = !busy && root != null && !MultiSelecting;
        GalleryButton.IsEnabled = !busy;
        OpenPreviewButton.IsEnabled = enabled && CurrentRow != null;
        if (gallery && rows.Count > 0)
        {
            MediaName.Text = view == Kind.Photo ? "照片图库" : "视频图库";
            MediaName.ToolTip = null;
            MediaInfo.Text = CurrentRow?.Relative ?? "点选素材，双击打开预览";
            MediaInfo.ToolTip = CurrentRow?.Relative;
        }
    }

    private string[] EditTargets(string action)
    {
        if (busy || undoingMark || SelectionSize == 0 || CurrentRow == null) return [];
        if (searchTimer.IsEnabled)
        {
            searchTimer.Stop();
            RefreshQueue();
            Status("搜索结果已更新，请核对选择后再操作。");
            return [];
        }
        // 在刷新评分、排序或筛选之前固定本次范围。列表外的旗标只参与原有的归档流程。
        var paths = Queue.SelectedItems.Cast<Row>().Select(row => row.Relative).ToArray();
        if (paths.Length < 2 || !UsesStandardGrades(paths[0])) return paths;
        var heading = $"为选中的 {paths.Length} 组照片{action}？";
        if (MessageBox.Show(this, heading + "\n\n将按照片格式写入原片元数据或同名 XMP。配对的 RAW 和 JPG 会一起处理。",
                "批量修改照片分级", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return [];
        if (paths.Length == SelectionSize && paths.ToHashSet(Paths.Comparer)
                .SetEquals(Queue.SelectedItems.Cast<Row>().Select(item => item.Relative))) return paths;
        Status("筛选结果已更新，请重新核对本次选择。");
        return [];
    }
}
