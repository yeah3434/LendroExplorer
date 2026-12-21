using System.Windows;
using System.Windows.Controls;

namespace LendroExplorer.Views.Controls;

public sealed class TabStripPanel : Panel
{
    public static readonly DependencyProperty MaxTabWidthProperty = DependencyProperty.Register(
        nameof(MaxTabWidth), typeof(double), typeof(TabStripPanel), new FrameworkPropertyMetadata(240d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MinTabWidthProperty = DependencyProperty.Register(
        nameof(MinTabWidth), typeof(double), typeof(TabStripPanel), new FrameworkPropertyMetadata(72d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private double _tabWidth;

    public double MaxTabWidth
    {
        get => (double)GetValue(MaxTabWidthProperty);
        set => SetValue(MaxTabWidthProperty, value);
    }

    public double MinTabWidth
    {
        get => (double)GetValue(MinTabWidthProperty);
        set => SetValue(MinTabWidthProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = InternalChildren.Count;
        if (count == 0)
        {
            _tabWidth = 0;
            return new Size(0, 0);
        }

        var available = double.IsInfinity(availableSize.Width) ? MaxTabWidth * count : availableSize.Width;
        _tabWidth = Math.Floor(Math.Clamp(available / count, MinTabWidth, MaxTabWidth));
        var height = 0d;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(_tabWidth, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(Math.Min(_tabWidth * count, double.IsInfinity(availableSize.Width) ? _tabWidth * count : availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0d;
        foreach (UIElement child in InternalChildren)
        {
            child.Arrange(new Rect(x, 0, _tabWidth, finalSize.Height));
            x += _tabWidth;
        }

        return finalSize;
    }
}
