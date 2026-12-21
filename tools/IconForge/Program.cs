using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IconForge;

public static class Program
{
    private const int SmallArtworkThreshold = 24;
    private static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("IconForge <logo.xaml> <output.ico> [png-folder]");
            return 2;
        }

        var source = Path.GetFullPath(args[0]);
        var output = Path.GetFullPath(args[1]);
        var pngFolder = args.Length > 2 ? Path.GetFullPath(args[2]) : null;

        if (!File.Exists(source))
        {
            Console.Error.WriteLine($"No existe el archivo de origen: {source}");
            return 3;
        }

        try
        {
            var dictionary = LoadDictionary(source);
            var large = RequireDrawing(dictionary, "LogoImage");
            var small = dictionary.Contains("LogoImageSmall") ? RequireDrawing(dictionary, "LogoImageSmall") : large;

            var frames = Sizes
                .Select(size => (Size: size, Png: Render(size <= SmallArtworkThreshold ? small : large, size)))
                .ToList();

            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            WriteIcon(output, frames);

            if (pngFolder is not null)
            {
                Directory.CreateDirectory(pngFolder);
                foreach (var frame in frames)
                {
                    File.WriteAllBytes(Path.Combine(pngFolder, $"LendroExplorer-{frame.Size}.png"), frame.Png);
                }
            }

            Console.WriteLine($"IconForge: {frames.Count} resoluciones -> {output} ({new FileInfo(output).Length:N0} bytes)");
            return 0;
        }
        catch (Exception exception) when (exception is IOException or XamlParseException or InvalidOperationException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"IconForge: {exception.Message}");
            return 1;
        }
    }

    private static ResourceDictionary LoadDictionary(string path)
    {
        using var stream = File.OpenRead(path);
        if (XamlReader.Load(stream) is not ResourceDictionary dictionary)
        {
            throw new InvalidOperationException("El logo debe ser un ResourceDictionary.");
        }

        return dictionary;
    }

    private static Drawing RequireDrawing(ResourceDictionary dictionary, string key)
    {
        if (dictionary[key] is DrawingImage image)
        {
            return image.Drawing;
        }

        throw new InvalidOperationException($"Falta el recurso DrawingImage '{key}'.");
    }

    private static byte[] Render(Drawing drawing, int size)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetEdgeMode(visual, EdgeMode.Unspecified);
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);

        using (var context = visual.RenderOpen())
        {
            var bounds = drawing.Bounds;
            var scale = size / Math.Max(bounds.Width, bounds.Height);
            context.PushTransform(new ScaleTransform(scale, scale));
            context.PushTransform(new TranslateTransform(-bounds.X, -bounds.Y));
            context.DrawDrawing(drawing);
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var memory = new MemoryStream();
        encoder.Save(memory);
        return memory.ToArray();
    }

    private static void WriteIcon(string path, IReadOnlyList<(int Size, byte[] Png)> frames)
    {
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);

        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)frames.Count);

        var offset = 6 + 16 * frames.Count;
        foreach (var (size, png) in frames)
        {
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(png.Length);
            writer.Write(offset);
            offset += png.Length;
        }

        foreach (var (_, png) in frames)
        {
            writer.Write(png);
        }
    }
}
