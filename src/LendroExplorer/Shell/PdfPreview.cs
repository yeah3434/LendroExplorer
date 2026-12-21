using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace LendroExplorer.Shell;

public sealed record PdfFirstPage(BitmapSource Image, uint PageCount);

public static class PdfPreview
{
    public static async Task<PdfFirstPage?> RenderFirstPageAsync(string path, uint width, CancellationToken cancellationToken)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancellationToken).ConfigureAwait(false);
            var document = await PdfDocument.LoadFromFileAsync(file).AsTask(cancellationToken).ConfigureAwait(false);
            if (document.PageCount == 0)
            {
                return null;
            }

            using var page = document.GetPage(0);
            using var stream = new InMemoryRandomAccessStream();
            var options = new PdfPageRenderOptions { DestinationWidth = width };
            await page.RenderToStreamAsync(stream, options).AsTask(cancellationToken).ConfigureAwait(false);
            stream.Seek(0);

            using var managed = stream.AsStream();
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = managed;
            bitmap.EndInit();
            bitmap.Freeze();
            return new PdfFirstPage(bitmap, document.PageCount);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or COMException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
