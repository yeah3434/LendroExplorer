using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LendroExplorer.Shell;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views.Controls;

public static class ShellImage
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.RegisterAttached(
        "Item", typeof(FileItem), typeof(ShellImage), new PropertyMetadata(null, OnItemChanged));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.RegisterAttached(
        "Size", typeof(double), typeof(ShellImage), new PropertyMetadata(16d, OnSizeChanged));

    private static readonly DependencyProperty RequestProperty = DependencyProperty.RegisterAttached(
        "Request", typeof(CancellationTokenSource), typeof(ShellImage), new PropertyMetadata(null));

    public static ShellImageService? Service { get; set; }

    public static FileItem? GetItem(DependencyObject element) => (FileItem?)element.GetValue(ItemProperty);

    public static void SetItem(DependencyObject element, FileItem? value) => element.SetValue(ItemProperty, value);

    public static double GetSize(DependencyObject element) => (double)element.GetValue(SizeProperty);

    public static void SetSize(DependencyObject element, double value) => element.SetValue(SizeProperty, value);

    private static void OnItemChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not Image image)
        {
            return;
        }

        if (args.OldValue is null && args.NewValue is not null)
        {
            image.Loaded -= OnImageLoaded;
            image.Loaded += OnImageLoaded;
        }

        Request(image);
    }

    private static void OnImageLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Image { Source: null } image && GetItem(image) is not null && image.GetValue(RequestProperty) is null)
        {
            Request(image);
        }
    }

    private static void OnSizeChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is Image image && GetItem(image) is not null)
        {
            Request(image);
        }
    }

    private static void Request(Image image)
    {
        if (image.GetValue(RequestProperty) is CancellationTokenSource previous)
        {
            previous.Cancel();
            previous.Dispose();
            image.ClearValue(RequestProperty);
        }

        var item = GetItem(image);
        var service = Service;
        if (item is null || service is null)
        {
            image.Source = null;
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(image).DpiScaleX;
        var pixelSize = (int)Math.Ceiling(GetSize(image) * Math.Max(1, dpi));
        var cached = service.TryGetCached(item, pixelSize);
        if (cached is not null)
        {
            image.Source = cached;
            return;
        }

        image.Source = null;
        var cancellation = new CancellationTokenSource();
        image.SetValue(RequestProperty, cancellation);
        _ = LoadAsync(image, item, pixelSize, service, cancellation);
    }

    private static async Task LoadAsync(Image image, FileItem item, int pixelSize, ShellImageService service, CancellationTokenSource cancellation)
    {
        var source = await service.GetAsync(item, pixelSize, cancellation.Token).ConfigureAwait(true);
        if (!ReferenceEquals(image.GetValue(RequestProperty), cancellation))
        {
            return;
        }

        image.ClearValue(RequestProperty);
        var cancelled = cancellation.IsCancellationRequested;
        cancellation.Dispose();
        if (!cancelled && ReferenceEquals(GetItem(image), item))
        {
            image.Source = source;
        }
    }
}
