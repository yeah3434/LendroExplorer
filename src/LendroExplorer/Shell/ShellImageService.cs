using System.Runtime.InteropServices;
using System.Windows.Media;
using LendroExplorer.Core.Search;
using LendroExplorer.Services;
using LendroExplorer.Shell.Interop;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Shell;

public sealed class ShellImageService : IDisposable
{
    private const int ThumbnailThreshold = 40;
    private static readonly HashSet<string> PerFileIconExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "lnk", "ico", "cur", "ani", "url", "msc", "scr", "cpl", "appref-ms", "website", "dll", "msi", "library-ms", "search-ms"
    };

    private static readonly HashSet<string> ThumbnailExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "pdf", "docx", "xlsx", "pptx", "epub", "ttf", "otf", "3mf", "stl", "glb", "fbx", "obj", "blend", "kra", "afphoto", "xps"
    };

    private readonly StaWorkerPool _pool = new("ShellImage", 3, lifo: true);
    private readonly ImageCache _cache = new(192L * 1024 * 1024);

    public bool ThumbnailsEnabled { get; set; } = true;

    public ImageSource? TryGetCached(FileItem item, int pixelSize)
    {
        return _cache.TryGet(CacheKey(item, pixelSize), out var image) ? image : null;
    }

    public async Task<ImageSource?> GetAsync(FileItem item, int pixelSize, CancellationToken cancellationToken)
    {
        var key = CacheKey(item, pixelSize);
        if (_cache.TryGet(key, out var cached))
        {
            return cached;
        }

        var wantsThumbnail = WantsThumbnail(item, pixelSize);
        try
        {
            var image = await _pool.InvokeAsync(() => Load(item, pixelSize, wantsThumbnail), cancellationToken).ConfigureAwait(false);
            if (image is not null)
            {
                _cache.Set(key, image);
            }

            return image;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException or ArgumentException or InvalidOperationException or System.IO.IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"No se pudo obtener la imagen de {item.Path}", exception);
            return null;
        }
    }

    public Task<ImageSource?> GetForPathAsync(string path, bool isFolder, int pixelSize, bool thumbnail, CancellationToken cancellationToken)
    {
        var key = $"path:{path}:{pixelSize}:{thumbnail}";
        if (_cache.TryGet(key, out var cached))
        {
            return Task.FromResult(cached);
        }

        return LoadForPathAsync(key, path, isFolder, pixelSize, thumbnail, cancellationToken);
    }

    public void ClearCache() => _cache.Clear();

    public void Dispose() => _pool.Dispose();

    private async Task<ImageSource?> LoadForPathAsync(string key, string path, bool isFolder, int pixelSize, bool thumbnail, CancellationToken cancellationToken)
    {
        try
        {
            var flags = thumbnail ? ShellImageFlags.BiggerSizeOk : ShellImageFlags.IconOnly | ShellImageFlags.BiggerSizeOk;
            var image = await _pool.InvokeAsync(() => WithRetry(() => LoadFromShell(path, pixelSize, flags) ?? LoadByAttributes(path, isFolder)), cancellationToken).ConfigureAwait(false);
            if (image is not null)
            {
                _cache.Set(key, image);
            }

            return image;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private bool WantsThumbnail(FileItem item, int pixelSize)
    {
        if (!ThumbnailsEnabled || pixelSize < ThumbnailThreshold || item.Kind != ItemKind.File || item.UsesExtensionIcon)
        {
            return false;
        }

        var kind = FileTypeCatalog.Classify(item.Extension);
        return kind is FileKind.Image or FileKind.Video or FileKind.Audio || ThumbnailExtensions.Contains(item.Extension);
    }

    private string CacheKey(FileItem item, int pixelSize)
    {
        if (item.UsesExtensionIcon)
        {
            return item.IsContainer ? $"folder:{pixelSize}" : $"ext:{item.Extension}:{pixelSize}";
        }

        if (WantsThumbnail(item, pixelSize))
        {
            return $"thumb:{item.Path}:{item.ModifiedFileTime}:{pixelSize}";
        }

        return item.Kind switch
        {
            ItemKind.File when !PerFileIconExtensions.Contains(item.Extension) => $"ext:{item.Extension}:{pixelSize}",
            ItemKind.Folder when !IsCustomizedFolder(item) => $"folder:{pixelSize}",
            _ => $"item:{item.ParsingName ?? item.Path}:{pixelSize}"
        };
    }

    private static bool IsCustomizedFolder(FileItem item)
    {
        return (item.Attributes & (NativeMethods.FileAttributeReadOnly | NativeMethods.FileAttributeSystem | NativeMethods.FileAttributeReparsePoint)) != 0 ||
               SpecialFolderRegistry.IsSpecial(item.Path);
    }

    private static ImageSource? Load(FileItem item, int pixelSize, bool wantsThumbnail)
    {
        return WithRetry(() => LoadOnce(item, pixelSize, wantsThumbnail));
    }

    private static ImageSource? WithRetry(Func<ImageSource?> load)
    {
        for (var attempt = 0; ; attempt++)
        {
            var image = load();
            if (image is not null || attempt == 2)
            {
                return image;
            }

            Thread.Sleep(20 * (attempt + 1));
        }
    }

    private static ImageSource? LoadOnce(FileItem item, int pixelSize, bool wantsThumbnail)
    {
        if (item.UsesExtensionIcon)
        {
            return LoadByAttributes(item.Name, item.IsContainer);
        }

        var path = item.ParsingName ?? item.Path;
        ShellImageFlags flags;
        if (wantsThumbnail)
        {
            flags = item.IsCloudOnly ? ShellImageFlags.InCacheOnly | ShellImageFlags.BiggerSizeOk : ShellImageFlags.BiggerSizeOk;
        }
        else
        {
            flags = ShellImageFlags.IconOnly | ShellImageFlags.BiggerSizeOk;
        }

        return LoadFromShell(path, pixelSize, flags)
               ?? (wantsThumbnail ? LoadFromShell(path, pixelSize, ShellImageFlags.IconOnly | ShellImageFlags.BiggerSizeOk) : null)
               ?? LoadByAttributes(item.Name, item.IsFolder);
    }

    private static ImageSource? LoadFromShell(string path, int pixelSize, ShellImageFlags flags)
    {
        if (path.Length >= 259 && !path.StartsWith("::", StringComparison.Ordinal))
        {
            return null;
        }

        var item = ComHelpers.CreateItem(path);
        if (item is null)
        {
            return null;
        }

        try
        {
            if (item is not IShellItemImageFactory factory)
            {
                return null;
            }

            var hresult = factory.GetImage(new NativeSize(pixelSize, pixelSize), flags, out var bitmap);
            return hresult >= 0 ? BitmapConversion.FromHBitmap(bitmap) : null;
        }
        catch (COMException)
        {
            return null;
        }
        catch (InvalidCastException)
        {
            return null;
        }
        finally
        {
            ComHelpers.Release(item);
        }
    }

    private static ImageSource? LoadByAttributes(string name, bool isFolder)
    {
        var info = new ShFileInfo();
        var attributes = isFolder ? NativeMethods.FileAttributeDirectory : NativeMethods.FileAttributeNormal;
        var result = NativeMethods.SHGetFileInfo(name, attributes, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), NativeMethods.ShgfiIcon | NativeMethods.ShgfiUseFileAttributes);
        return result == 0 ? null : BitmapConversion.FromHIcon(info.Icon);
    }
}
