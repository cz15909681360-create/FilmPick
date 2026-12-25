using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace FilmPick;

public sealed class ThumbnailGrid : VirtualizingPanel, IScrollInfo
{
    private const double Gap = 6;
    private const double RowGap = 3;
    private const double MinCardWidth = 178;
    private const double CaptionHeight = 8;
    public static readonly DependencyProperty ImageHeightRatioProperty = DependencyProperty.Register(
        nameof(ImageHeightRatio), typeof(double), typeof(ThumbnailGrid),
        new FrameworkPropertyMetadata(2d / 3, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double ImageHeightRatio
    {
        get => (double)GetValue(ImageHeightRatioProperty);
        set => SetValue(ImageHeightRatioProperty, value);
    }
    public bool Strip { get; set; }
    public bool Gallery { get; set; }
    public static readonly DependencyProperty TileWidthProperty = DependencyProperty.Register(
        nameof(TileWidth), typeof(double), typeof(ThumbnailGrid),
        new FrameworkPropertyMetadata(200d, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public double TileWidth
    {
        get => (double)GetValue(TileWidthProperty);
        set => SetValue(TileWidthProperty, value);
    }
    public int Columns => columns;
    private double Length => Strip ? viewport.Width : viewport.Height;
    private Rect Card(int index) => Strip
        ? new Rect(index * rowHeight - offset, 0, cardWidth, viewport.Height)
        : new Rect(index % columns * (cardWidth + Gap), index / columns * rowHeight - offset, cardWidth, rowHeight - RowGap);
    private int columns = 1;
    private double cardWidth;
    private double rowHeight = 220;
    private Size viewport;
    private double extentHeight, offset;
    private int realizedStart = -1, realizedEnd = -1;

    public void Follow(int from, int to)
    {
        if (from >= FirstVisible && from < VisibleEnd) SetOffset(offset + RowShift(from, to));
        else SetOffset(to / columns * rowHeight);
        BringIndexIntoView(to);
    }

    public double RowShift(int from, int to) => (to / columns - from / columns) * rowHeight;
    public int FirstVisible => (int)((offset + .00001) / rowHeight) * columns;
    public int VisibleEnd => (int)Math.Ceiling((offset + Length) / rowHeight) * columns;
    public int BufferedEnd => (int)Math.Ceiling((offset + 2 * Length) / rowHeight) * columns;

    protected override Size MeasureOverride(Size available)
    {
        if (ItemsControl.GetItemsOwner(this) is not ItemsControl owner) return new();
        var count = owner.Items.Count;
        var width = double.IsFinite(available.Width) ? available.Width : Math.Max(MinCardWidth, owner.ActualWidth);
        var height = double.IsFinite(available.Height) ? available.Height : owner.ActualHeight;
        width = Math.Max(0, width);
        height = Math.Max(0, height);
        var anchor = FirstVisible;
        var minimum = Gallery ? Math.Clamp(TileWidth, 128, 320) : MinCardWidth;
        var nextColumns = Math.Max(1, (int)((width + Gap) / (minimum + Gap)));
        var nextWidth = Math.Max(0, (width - Gap * (nextColumns - 1)) / nextColumns);
        var nextHeight = Math.Max(49, (nextWidth - 10) * .4 * ImageHeightRatio) + CaptionHeight + RowGap;
        if (Gallery)
        {
            // 小目录也保持正常卡片尺寸，避免只剩一列时把缩略图拉到整屏宽。
            nextWidth = Math.Min(nextWidth, minimum * 1.35);
            nextHeight = Math.Max(66, (nextWidth - 14) * ImageHeightRatio) + 44 + RowGap;
        }
        if (Strip)
        {
            nextColumns = 1;
            nextWidth = Math.Clamp((height - 32) / ImageHeightRatio, 120, 320);
            nextHeight = nextWidth + Gap;
        }
        if (nextColumns != columns || Math.Abs(nextHeight - rowHeight) > .01)
        {
            offset = anchor / nextColumns * nextHeight;
            columns = nextColumns;
            rowHeight = nextHeight;
        }
        cardWidth = nextWidth;
        var total = Math.Ceiling((double)count / columns) * rowHeight;
        var nextViewport = new Size(width, height);
        var nextOffset = Math.Clamp(offset, 0, Math.Max(0, total - (Strip ? width : height)));
        var scrollChanged = nextViewport != viewport || total != extentHeight || nextOffset != offset;
        viewport = nextViewport;
        extentHeight = total;
        offset = nextOffset;
        if (scrollChanged) ScrollOwner?.InvalidateScrollInfo();

        var first = Math.Min(count, FirstVisible);
        var end = Math.Min(count, Math.Max(first, BufferedEnd));
        var children = InternalChildren;
        var generator = ItemContainerGenerator;
        if (first != realizedStart || end != realizedEnd || children.Count != end - first)
        {
            // Keep a contiguous viewport window. A new window clears both the generator
            // and its visuals before realization, including after an ItemsSource reset.
            generator.RemoveAll();
            if (children.Count > 0) RemoveInternalChildRange(0, children.Count);
            realizedStart = first;
            realizedEnd = end;
            if (first < end)
                using (generator.StartAt(generator.GeneratorPositionFromIndex(first), GeneratorDirection.Forward, true))
                    for (var index = first; index < end; index++)
                    {
                        var child = (UIElement)generator.GenerateNext();
                        AddInternalChild(child);
                        generator.PrepareItemContainer(child);
                    }
        }
        foreach (UIElement child in children) child.Measure(Card(0).Size);
        return viewport;
    }

    protected override Size ArrangeOverride(Size size)
    {
        for (var child = 0; child < InternalChildren.Count; child++)
        {
            var index = realizedStart + child;
            if (index >= 0)
                InternalChildren[child].Arrange(Card(index));
        }
        return size;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        base.OnItemsChanged(sender, args);
        realizedStart = realizedEnd = -1;
        InvalidateMeasure();
    }

    protected override void BringIndexIntoView(int index)
    {
        if (index < 0) return;
        var top = index / columns * rowHeight;
        if (top < offset) SetOffset(top);
        else if (top + rowHeight > offset + Length)
            SetOffset(Length < rowHeight ? top : top + rowHeight - Length);
    }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        if (ItemsControl.GetItemsOwner(this) is not ItemsControl owner || visual is not DependencyObject element ||
            ItemsControl.ContainerFromElement(owner, element) is not UIElement container) return Rect.Empty;
        var index = owner.ItemContainerGenerator.IndexFromContainer(container);
        if (index < 0) return Rect.Empty;
        BringIndexIntoView(index);
        var result = Card(index);
        result.Intersect(new Rect(viewport));
        return result;
    }

    public bool CanVerticallyScroll { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public double ExtentWidth => Strip ? extentHeight : viewport.Width;
    public double ExtentHeight => Strip ? viewport.Height : extentHeight;
    public double ViewportWidth => viewport.Width;
    public double ViewportHeight => viewport.Height;
    public double HorizontalOffset => Strip ? offset : 0;
    public double VerticalOffset => Strip ? 0 : offset;
    public ScrollViewer? ScrollOwner { get; set; }
    public void SetHorizontalOffset(double value) { if (Strip) SetOffset(value); }
    public void SetVerticalOffset(double value) { if (!Strip) SetOffset(value); }

    public void SetOffset(double value)
    {
        var next = Math.Clamp(value, 0, Math.Max(0, extentHeight - Length));
        if (next == offset) return;
        offset = next;
        InvalidateMeasure();
        ScrollOwner?.InvalidateScrollInfo();
    }

    public void LineDown() => SetOffset(offset + 24);
    public void LineUp() => SetOffset(offset - 24);
    public void MouseWheelDown() => SetOffset(offset + 72);
    public void MouseWheelUp() => SetOffset(offset - 72);
    public void PageDown() => SetOffset(offset + Length);
    public void PageUp() => SetOffset(offset - viewport.Height);
    public void LineLeft() => SetOffset(offset - rowHeight);
    public void LineRight() => SetOffset(offset + rowHeight);
    public void MouseWheelLeft() => LineLeft();
    public void MouseWheelRight() => LineRight();
    public void PageLeft() => SetOffset(offset - Length);
    public void PageRight() => SetOffset(offset + Length);
}
