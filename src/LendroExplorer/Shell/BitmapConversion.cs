using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Shell;

public static class BitmapConversion
{
    public static BitmapSource? FromHBitmap(nint bitmap)
    {
        if (bitmap == 0)
        {
            return null;
        }

        try
        {
            if (NativeMethods.GetObject(bitmap, Marshal.SizeOf<NativeBitmap>(), out var info) == 0 || info.Bits == 0 || info.BitsPixel != 32)
            {
                var fallback = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                fallback.Freeze();
                return fallback;
            }

            var width = info.Width;
            var height = Math.Abs(info.Height);
            var stride = info.WidthBytes;
            var buffer = new byte[stride * height];
            var bottomUp = info.Height > 0;

            for (var row = 0; row < height; row++)
            {
                var sourceRow = bottomUp ? height - 1 - row : row;
                Marshal.Copy(info.Bits + sourceRow * stride, buffer, row * stride, stride);
            }

            var format = HasAlpha(buffer) ? PixelFormats.Pbgra32 : PixelFormats.Bgr32;
            var source = BitmapSource.Create(width, height, 96, 96, format, null, buffer, stride);
            source.Freeze();
            return source;
        }
        finally
        {
            NativeMethods.DeleteObject(bitmap);
        }
    }

    public static BitmapSource? FromHIcon(nint icon)
    {
        if (icon == 0)
        {
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            NativeMethods.DestroyIcon(icon);
        }
    }

    private static bool HasAlpha(byte[] buffer)
    {
        for (var index = 3; index < buffer.Length; index += 4)
        {
            if (buffer[index] != 0)
            {
                return true;
            }
        }

        return false;
    }
}
