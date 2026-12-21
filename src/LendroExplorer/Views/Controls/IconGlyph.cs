using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace LendroExplorer.Views.Controls;

public sealed class IconGlyph : FrameworkElement
{
    private const double GridSize = 24;

    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(Geometry), typeof(IconGlyph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(IconGlyph),
        new FrameworkPropertyMetadata(SystemColors.ControlTextBrush, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(IconGlyph),
        new FrameworkPropertyMetadata(1.5, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FilledProperty = DependencyProperty.Register(
        nameof(Filled), typeof(bool), typeof(IconGlyph),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    static IconGlyph()
    {
        WidthProperty.OverrideMetadata(typeof(IconGlyph), new FrameworkPropertyMetadata(16d));
        HeightProperty.OverrideMetadata(typeof(IconGlyph), new FrameworkPropertyMetadata(16d));
        SnapsToDevicePixelsProperty.OverrideMetadata(typeof(IconGlyph), new FrameworkPropertyMetadata(true));
    }

    public Geometry? Data
    {
        get => (Geometry?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public Brush? Foreground
    {
        get => (Brush?)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public bool Filled
    {
        get => (bool)GetValue(FilledProperty);
        set => SetValue(FilledProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        return new Size(double.IsNaN(Width) ? 16 : Width, double.IsNaN(Height) ? 16 : Height);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var data = Data;
        var brush = Foreground;
        if (data is null || brush is null || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var scale = Math.Min(ActualWidth, ActualHeight) / GridSize;
        var offsetX = (ActualWidth - GridSize * scale) / 2;
        var offsetY = (ActualHeight - GridSize * scale) / 2;
        var transform = new TransformGroup();
        transform.Children.Add(new ScaleTransform(scale, scale));
        transform.Children.Add(new TranslateTransform(offsetX, offsetY));

        var geometry = new GeometryGroup { Transform = transform };
        geometry.Children.Add(data);

        var pen = new Pen(brush, StrokeThickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };

        drawingContext.DrawGeometry(Filled ? brush : null, pen, geometry);
    }
}
