using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views.Controls;

public sealed class VirtualizingWrapPanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty ItemWidthProperty = DependencyProperty.Register(
        nameof(ItemWidth), typeof(double), typeof(VirtualizingWrapPanel),
        new FrameworkPropertyMetadata(120d, FrameworkPropertyMetadataOptions.AffectsMeasure, OnLayoutPropertyChanged));

    public static readonly DependencyProperty ItemHeightProperty = DependencyProperty.Register(
        nameof(ItemHeight), typeof(double), typeof(VirtualizingWrapPanel),
        new FrameworkPropertyMetadata(120d, FrameworkPropertyMetadataOptions.AffectsMeasure, OnLayoutPropertyChanged));

    public static readonly DependencyProperty HeaderHeightProperty = DependencyProperty.Register(
        nameof(HeaderHeight), typeof(double), typeof(VirtualizingWrapPanel),
        new FrameworkPropertyMetadata(40d, FrameworkPropertyMetadataOptions.AffectsMeasure, OnLayoutPropertyChanged));

    private readonly List<RowInfo> _rows = [];
    private bool _layoutDirty = true;
    private int _columns = 1;
    private double _layoutWidth = -1;
    private double _totalHeight;
    private Size _extent;
    private Size _viewport;
    private Point _offset;

    public double ItemWidth
    {
        get => (double)GetValue(ItemWidthProperty);
        set => SetValue(ItemWidthProperty, value);
    }

    public double ItemHeight
    {
        get => (double)GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    public double HeaderHeight
    {
        get => (double)GetValue(HeaderHeightProperty);
        set => SetValue(HeaderHeightProperty, value);
    }

    public bool CanHorizontallyScroll { get; set; }

    public bool CanVerticallyScroll { get; set; }

    public double ExtentWidth => _extent.Width;

    public double ExtentHeight => _extent.Height;

    public double ViewportWidth => _viewport.Width;

    public double ViewportHeight => _viewport.Height;

    public double HorizontalOffset => _offset.X;

    public double VerticalOffset => _offset.Y;

    public ScrollViewer? ScrollOwner { get; set; }

    public int Columns => _columns;

    private ItemCollection? Items => ItemsControl.GetItemsOwner(this)?.Items;

    private double WheelStep => Math.Max(48, Math.Min(ItemHeight, 160));

    public int Navigate(int index, Key key)
    {
        var items = Items;
        if (items is null || items.Count == 0)
        {
            return -1;
        }

        EnsureLayout(_viewport.Width > 0 ? _viewport.Width : ActualWidth);
        if (index < 0 || index >= items.Count)
        {
            return FirstSelectable(items, 0, 1);
        }

        var rowIndex = FindRow(index);
        var row = _rows[rowIndex];
        var column = row.IsHeader ? 0 : index - row.Start;

        switch (key)
        {
            case Key.Left:
                return FirstSelectable(items, index - 1, -1, index);
            case Key.Right:
                return FirstSelectable(items, index + 1, 1, index);
            case Key.Home:
                return FirstSelectable(items, 0, 1, index);
            case Key.End:
                return FirstSelectable(items, items.Count - 1, -1, index);
            case Key.Up:
                return VerticalTarget(rowIndex, column, -1, 1, index);
            case Key.Down:
                return VerticalTarget(rowIndex, column, 1, 1, index);
            case Key.PageUp:
                return VerticalTarget(rowIndex, column, -1, RowsPerPage(), index);
            case Key.PageDown:
                return VerticalTarget(rowIndex, column, 1, RowsPerPage(), index);
            default:
                return index;
        }
    }

    public void ScrollIndexIntoView(int index)
    {
        BringIndexIntoView(index);
    }

    public void LineUp() => SetVerticalOffset(VerticalOffset - 16);

    public void LineDown() => SetVerticalOffset(VerticalOffset + 16);

    public void LineLeft() => SetHorizontalOffset(HorizontalOffset - 16);

    public void LineRight() => SetHorizontalOffset(HorizontalOffset + 16);

    public void PageUp() => SetVerticalOffset(VerticalOffset - ViewportHeight);

    public void PageDown() => SetVerticalOffset(VerticalOffset + ViewportHeight);

    public void PageLeft() => SetHorizontalOffset(HorizontalOffset - ViewportWidth);

    public void PageRight() => SetHorizontalOffset(HorizontalOffset + ViewportWidth);

    public void MouseWheelUp() => SetVerticalOffset(VerticalOffset - WheelStep);

    public void MouseWheelDown() => SetVerticalOffset(VerticalOffset + WheelStep);

    public void MouseWheelLeft() => SetHorizontalOffset(HorizontalOffset - WheelStep);

    public void MouseWheelRight() => SetHorizontalOffset(HorizontalOffset + WheelStep);

    public void SetHorizontalOffset(double offset)
    {
        _offset.X = 0;
    }

    public void SetVerticalOffset(double offset)
    {
        var clamped = Math.Max(0, Math.Min(offset, _extent.Height - _viewport.Height));
        if (double.IsNaN(clamped) || Math.Abs(clamped - _offset.Y) < 0.1)
        {
            return;
        }

        _offset.Y = clamped;
        ScrollOwner?.InvalidateScrollInfo();
        InvalidateMeasure();
    }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        var childIndex = -1;
        DependencyObject? current = visual;
        while (current is not null && !ReferenceEquals(current, this))
        {
            if (current is UIElement element)
            {
                childIndex = InternalChildren.IndexOf(element);
                if (childIndex >= 0)
                {
                    break;
                }
            }

            current = VisualTreeHelper.GetParent(current);
        }

        if (childIndex < 0)
        {
            return rectangle;
        }

        var itemIndex = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(childIndex, 0));
        if (itemIndex < 0)
        {
            return rectangle;
        }

        var bounds = GetItemBounds(itemIndex, _viewport.Width);
        ScrollBoundsIntoView(bounds);
        return new Rect(bounds.X - _offset.X, bounds.Y - _offset.Y, bounds.Width, bounds.Height);
    }

    protected override void BringIndexIntoView(int index)
    {
        var items = Items;
        if (items is null || index < 0 || index >= items.Count)
        {
            return;
        }

        EnsureLayout(_viewport.Width > 0 ? _viewport.Width : ActualWidth);
        ScrollBoundsIntoView(GetItemBounds(index, _viewport.Width));
        UpdateLayout();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? ItemWidth * 4 : availableSize.Width;
        var height = double.IsInfinity(availableSize.Height) ? ItemHeight * 4 : availableSize.Height;
        EnsureLayout(width);
        UpdateScrollInfo(new Size(width, height), new Size(width, _totalHeight));

        _ = InternalChildren;
        var items = Items;
        if (items is null || items.Count == 0 || _rows.Count == 0)
        {
            CleanUp(-1, -1);
            return new Size(width, height);
        }

        var cache = Math.Max(height / 2, ItemHeight);
        var top = Math.Max(0, _offset.Y - cache);
        var bottom = _offset.Y + height + cache;
        var firstRow = FindRowAt(top);
        var lastRow = FindRowAt(bottom);
        var firstIndex = _rows[firstRow].Start;
        var lastIndex = Math.Min(items.Count - 1, _rows[lastRow].Start + _rows[lastRow].Count - 1);

        Realize(firstIndex, lastIndex, width);
        CleanUp(firstIndex, lastIndex);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var generator = ItemContainerGenerator;
        if (generator is null)
        {
            return finalSize;
        }

        for (var childIndex = 0; childIndex < InternalChildren.Count; childIndex++)
        {
            var child = InternalChildren[childIndex];
            var itemIndex = generator.IndexFromGeneratorPosition(new GeneratorPosition(childIndex, 0));
            if (itemIndex < 0)
            {
                continue;
            }

            var bounds = GetItemBounds(itemIndex, finalSize.Width);
            bounds.Offset(-_offset.X, -_offset.Y);
            child.Arrange(bounds);
        }

        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Remove:
            case NotifyCollectionChangedAction.Replace:
            case NotifyCollectionChangedAction.Move:
                if (args.ItemUICount > 0)
                {
                    RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
                }

                break;
            case NotifyCollectionChangedAction.Reset:
                _offset = new Point(0, _offset.Y);
                break;
        }

        _layoutDirty = true;
        InvalidateMeasure();
        base.OnItemsChanged(sender, args);
    }

    protected override void OnClearChildren()
    {
        base.OnClearChildren();
        _layoutDirty = true;
    }

    private static void OnLayoutPropertyChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is VirtualizingWrapPanel panel)
        {
            panel._layoutDirty = true;
        }
    }

    private void EnsureLayout(double width)
    {
        if (width <= 0 || double.IsNaN(width))
        {
            width = ItemWidth;
        }

        var columns = Math.Max(1, (int)Math.Floor((width + 0.5) / Math.Max(1, ItemWidth)));
        if (!_layoutDirty && columns == _columns && Math.Abs(width - _layoutWidth) < 0.5)
        {
            return;
        }

        _columns = columns;
        _layoutWidth = width;
        _rows.Clear();

        var items = Items;
        var count = items?.Count ?? 0;
        var top = 0d;
        var index = 0;
        while (index < count)
        {
            if (items![index] is GroupHeader)
            {
                _rows.Add(new RowInfo(index, 1, top, HeaderHeight, true));
                top += HeaderHeight;
                index++;
                continue;
            }

            var start = index;
            var taken = 0;
            while (index < count && taken < columns && items[index] is not GroupHeader)
            {
                index++;
                taken++;
            }

            _rows.Add(new RowInfo(start, taken, top, ItemHeight, false));
            top += ItemHeight;
        }

        _totalHeight = top;
        _layoutDirty = false;
    }

    private void UpdateScrollInfo(Size viewport, Size extent)
    {
        var changed = viewport != _viewport || extent != _extent;
        _viewport = viewport;
        _extent = extent;

        var maxOffset = Math.Max(0, _extent.Height - _viewport.Height);
        if (_offset.Y > maxOffset)
        {
            _offset.Y = maxOffset;
            changed = true;
        }

        if (changed)
        {
            ScrollOwner?.InvalidateScrollInfo();
        }
    }

    private void Realize(int firstIndex, int lastIndex, double width)
    {
        var generator = ItemContainerGenerator;
        var startPosition = generator.GeneratorPositionFromIndex(firstIndex);
        var childIndex = startPosition.Offset == 0 ? startPosition.Index : startPosition.Index + 1;

        using (generator.StartAt(startPosition, GeneratorDirection.Forward, true))
        {
            for (var itemIndex = firstIndex; itemIndex <= lastIndex; itemIndex++, childIndex++)
            {
                if (generator.GenerateNext(out var newlyRealized) is not UIElement child)
                {
                    continue;
                }

                if (newlyRealized)
                {
                    if (childIndex >= InternalChildren.Count)
                    {
                        AddInternalChild(child);
                    }
                    else
                    {
                        InsertInternalChild(childIndex, child);
                    }

                    generator.PrepareItemContainer(child);
                }

                var bounds = GetItemBounds(itemIndex, width);
                child.Measure(bounds.Size);
            }
        }
    }

    private void CleanUp(int firstIndex, int lastIndex)
    {
        var generator = ItemContainerGenerator;
        if (generator is null)
        {
            return;
        }

        for (var childIndex = InternalChildren.Count - 1; childIndex >= 0; childIndex--)
        {
            var position = new GeneratorPosition(childIndex, 0);
            var itemIndex = generator.IndexFromGeneratorPosition(position);
            if (itemIndex >= firstIndex && itemIndex <= lastIndex && firstIndex >= 0)
            {
                continue;
            }

            if (InternalChildren[childIndex] is UIElement child && child.IsKeyboardFocusWithin)
            {
                continue;
            }

            generator.Remove(position, 1);
            RemoveInternalChildRange(childIndex, 1);
        }
    }

    private Rect GetItemBounds(int index, double width)
    {
        if (_rows.Count == 0)
        {
            return new Rect(0, 0, ItemWidth, ItemHeight);
        }

        var row = _rows[FindRow(index)];
        if (row.IsHeader)
        {
            return new Rect(0, row.Top, Math.Max(ItemWidth, width), row.Height);
        }

        var column = index - row.Start;
        return new Rect(column * ItemWidth, row.Top, ItemWidth, row.Height);
    }

    private void ScrollBoundsIntoView(Rect bounds)
    {
        if (bounds.Top < _offset.Y)
        {
            SetVerticalOffset(bounds.Top);
        }
        else if (bounds.Bottom > _offset.Y + _viewport.Height)
        {
            SetVerticalOffset(bounds.Bottom - _viewport.Height);
        }
    }

    private int FindRow(int index)
    {
        var low = 0;
        var high = _rows.Count - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (_rows[middle].Start <= index)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return Math.Max(0, low);
    }

    private int FindRowAt(double y)
    {
        var low = 0;
        var high = _rows.Count - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (_rows[middle].Top <= y)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return Math.Max(0, low);
    }

    private int RowsPerPage()
    {
        return Math.Max(1, (int)Math.Floor(_viewport.Height / Math.Max(1, ItemHeight)) - 1);
    }

    private int VerticalTarget(int rowIndex, int column, int direction, int steps, int fallback)
    {
        var current = rowIndex;
        var moved = 0;
        var candidate = rowIndex;
        while (moved < steps)
        {
            current += direction;
            if (current < 0 || current >= _rows.Count)
            {
                break;
            }

            if (_rows[current].IsHeader)
            {
                continue;
            }

            candidate = current;
            moved++;
        }

        if (candidate == rowIndex)
        {
            return fallback;
        }

        var row = _rows[candidate];
        return row.Start + Math.Min(column, row.Count - 1);
    }

    private static int FirstSelectable(ItemCollection items, int start, int direction, int fallback = -1)
    {
        for (var index = start; index >= 0 && index < items.Count; index += direction)
        {
            if (items[index] is not GroupHeader)
            {
                return index;
            }
        }

        return fallback;
    }

    private readonly record struct RowInfo(int Start, int Count, double Top, double Height, bool IsHeader);
}
