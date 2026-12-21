using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using LendroExplorer.Core.Formatting;
using LendroExplorer.Core.Paths;
using LendroExplorer.Core.Search;
using LendroExplorer.Localization;
using LendroExplorer.Services;
using LendroExplorer.Shell;

namespace LendroExplorer.ViewModels;

public enum PreviewKind
{
    Empty,
    Image,
    Text,
    Info
}

public sealed record PreviewProperty(string Label, string Value);

public sealed partial class PreviewViewModel : ObservableObject, IDisposable
{
    private const int TextPreviewBytes = 256 * 1024;
    private const int TextPreviewLines = 3000;
    private const long ImagePreviewMaxBytes = 200L * 1024 * 1024;
    private static readonly HashSet<string> DecodableImages = new(StringComparer.OrdinalIgnoreCase) { "png", "jpg", "jpeg", "jfif", "bmp", "gif", "tif", "tiff", "ico", "webp", "heic", "heif", "jxr", "wdp", "dds" };

    private readonly AppServices _services;
    private readonly StaWorkerPool _pool = new("Preview", 1, lifo: true);
    private readonly DebouncedAction _debounce;
    private TabViewModel? _tab;
    private CancellationTokenSource? _cancellation;
    private FileItem? _current;

    public PreviewViewModel(AppServices services)
    {
        _services = services;
        _debounce = new DebouncedAction(TimeSpan.FromMilliseconds(140), () => System.Windows.Application.Current?.Dispatcher.InvokeAsync(Load));
        Message = Loc.Get("Preview_NoSelection");
    }

    public ObservableCollection<PreviewProperty> Properties { get; } = [];

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    public partial PreviewKind Kind { get; private set; }

    [ObservableProperty]
    public partial string? Title { get; private set; }

    [ObservableProperty]
    public partial string? Subtitle { get; private set; }

    [ObservableProperty]
    public partial ImageSource? Image { get; private set; }

    [ObservableProperty]
    public partial string? Text { get; private set; }

    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial string? Footnote { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    public void Track(TabViewModel? tab)
    {
        if (_tab is not null)
        {
            _tab.SelectionChanged -= OnSelectionChanged;
        }

        _tab = tab;
        if (_tab is not null)
        {
            _tab.SelectionChanged += OnSelectionChanged;
        }

        _debounce.Trigger();
    }

    public void Dispose()
    {
        if (_tab is not null)
        {
            _tab.SelectionChanged -= OnSelectionChanged;
        }

        _cancellation?.Cancel();
        _cancellation?.Dispose();
        _debounce.Dispose();
        _pool.Dispose();
    }

    partial void OnIsActiveChanged(bool value)
    {
        if (value)
        {
            _current = null;
            _debounce.Trigger();
        }
        else
        {
            _cancellation?.Cancel();
        }
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (IsActive)
        {
            _debounce.Trigger();
        }
    }

    private void Load()
    {
        if (!IsActive)
        {
            return;
        }

        var selection = _tab?.Selection ?? [];
        if (selection.Count == 1 && ReferenceEquals(selection[0], _current))
        {
            return;
        }

        _cancellation?.Cancel();
        _cancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;

        Properties.Clear();
        Image = null;
        Text = null;
        Footnote = null;
        IsLoading = false;

        if (selection.Count == 0)
        {
            _current = null;
            Kind = PreviewKind.Empty;
            Title = null;
            Subtitle = null;
            Message = Loc.Get("Preview_NoSelection");
            return;
        }

        if (selection.Count > 1)
        {
            _current = null;
            Kind = PreviewKind.Info;
            Title = Loc.Format("Preview_Multiple", selection.Count.ToString("N0", CultureInfo.CurrentCulture));
            Subtitle = null;
            Message = null;
            var bytes = selection.Where(item => item.Kind == ItemKind.File).Sum(item => item.Size);
            if (bytes > 0)
            {
                Properties.Add(new PreviewProperty(Loc.Get("Preview_Size"), ByteSizeFormatter.Format(bytes, CultureInfo.CurrentCulture)));
            }

            return;
        }

        var item = selection[0];
        _current = item;
        Title = item.DisplayName;
        Subtitle = item.TypeName;
        Message = null;
        Kind = PreviewKind.Info;
        _ = LoadItemAsync(item, cancellation.Token);
    }

    private async Task LoadItemAsync(FileItem item, CancellationToken cancellationToken)
    {
        IsLoading = true;
        try
        {
            AddCommonProperties(item);
            var thumbnail = await _services.Images.GetAsync(item, 256, cancellationToken).ConfigureAwait(true);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            Image = thumbnail;

            if (item.Kind == ItemKind.Drive)
            {
                AddDriveProperties(item);
                return;
            }

            if (item.IsCloudOnly)
            {
                Footnote = Loc.Get("Preview_CloudOnly");
                return;
            }

            if (item.Kind == ItemKind.Folder)
            {
                await LoadFolderStatsAsync(item, cancellationToken).ConfigureAwait(true);
                return;
            }

            if (item.Kind != ItemKind.File)
            {
                return;
            }

            var extension = item.Extension;
            if (DecodableImages.Contains(extension) && item.Size <= ImagePreviewMaxBytes)
            {
                var decoded = await Task.Run(() => DecodeImage(item.Path), cancellationToken).ConfigureAwait(true);
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (decoded is not null)
                {
                    Image = decoded;
                    Kind = PreviewKind.Image;
                    Properties.Add(new PreviewProperty(Loc.Get("Preview_Dimensions"), string.Create(CultureInfo.CurrentCulture, $"{decoded.PixelWidth} × {decoded.PixelHeight}")));
                }

                return;
            }

            if (string.Equals(extension, "pdf", StringComparison.OrdinalIgnoreCase))
            {
                var page = await PdfPreview.RenderFirstPageAsync(item.Path, 720, cancellationToken).ConfigureAwait(true);
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (page is not null)
                {
                    Image = page.Image;
                    Kind = PreviewKind.Image;
                    Footnote = Loc.Format("Preview_PageCount", page.PageCount.ToString("N0", CultureInfo.CurrentCulture));
                }

                return;
            }

            if (FileTypeCatalog.IsTextPreviewable(extension) || (extension.Length == 0 && item.Size < TextPreviewBytes))
            {
                var (text, truncated) = await Task.Run(() => ReadText(item.Path), cancellationToken).ConfigureAwait(true);
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (text is not null)
                {
                    Text = text;
                    Kind = PreviewKind.Text;
                    if (truncated)
                    {
                        Footnote = Loc.Format("Preview_Truncated", ByteSizeFormatter.Format(TextPreviewBytes, CultureInfo.CurrentCulture));
                    }
                }

                return;
            }

            var kind = FileTypeCatalog.Classify(extension);
            if (kind is FileKind.Audio or FileKind.Video or FileKind.Image)
            {
                var media = await _pool.InvokeAsync(() => ShellPropertyReader.Read(item.Path), cancellationToken).ConfigureAwait(true);
                if (!cancellationToken.IsCancellationRequested && media is not null)
                {
                    AddMediaProperties(media);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                IsLoading = false;
            }
        }
    }

    private void AddCommonProperties(FileItem item)
    {
        if (item.Kind == ItemKind.File)
        {
            Properties.Add(new PreviewProperty(Loc.Get("Preview_Size"), item.FriendlySizeText));
        }

        if (item.Modified != DateTime.MinValue)
        {
            Properties.Add(new PreviewProperty(Loc.Get("Preview_Modified"), item.ModifiedText));
        }

        if (item.Created != DateTime.MinValue)
        {
            Properties.Add(new PreviewProperty(Loc.Get("Preview_Created"), item.CreatedText));
        }

        if (item.IsFileSystem && item.Kind != ItemKind.Drive)
        {
            Properties.Add(new PreviewProperty(Loc.Get("Preview_Location"), PathText.GetParent(item.Path) ?? item.Path));
        }
    }

    private void AddDriveProperties(FileItem item)
    {
        if (item.TotalBytes <= 0)
        {
            return;
        }

        Properties.Add(new PreviewProperty(Loc.Get("Preview_Free"), ByteSizeFormatter.Format(item.FreeBytes, CultureInfo.CurrentCulture)));
        Properties.Add(new PreviewProperty(Loc.Get("Preview_Total"), ByteSizeFormatter.Format(item.TotalBytes, CultureInfo.CurrentCulture)));
    }

    private void AddMediaProperties(MediaProperties media)
    {
        if (media.Duration is { } duration && duration > TimeSpan.Zero)
        {
            var format = duration.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss";
            Properties.Add(new PreviewProperty(Loc.Get("Preview_Duration"), duration.ToString(format, CultureInfo.CurrentCulture)));
        }

        Add("Preview_Title", media.Title);
        Add("Preview_Artist", media.Artist);
        Add("Preview_Album", media.Album);
        if (media.Year is { } year && year > 0)
        {
            Add("Preview_Year", year.ToString(CultureInfo.CurrentCulture));
        }

        if (media.Width is { } width && media.Height is { } height && width > 0 && height > 0)
        {
            Add("Preview_Dimensions", string.Create(CultureInfo.CurrentCulture, $"{width} × {height}"));
        }
        else
        {
            Add("Preview_Dimensions", media.Dimensions);
        }

        if (media.Bitrate is { } bitrate && bitrate > 0)
        {
            Add("Preview_Bitrate", string.Create(CultureInfo.CurrentCulture, $"{bitrate / 1000:N0} kbps"));
        }

        if (media.FrameRate is { } rate && rate > 0)
        {
            Add("Preview_FrameRate", string.Create(CultureInfo.CurrentCulture, $"{rate:0.##} fps"));
        }

        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                Properties.Add(new PreviewProperty(Loc.Get(key), value));
            }
        }
    }

    private async Task LoadFolderStatsAsync(FileItem item, CancellationToken cancellationToken)
    {
        var counting = new PreviewProperty(Loc.Get("Preview_Contents"), Loc.Get("Preview_Counting"));
        Properties.Add(counting);
        var (files, folders, bytes, complete) = await Task.Run(() => CountFolder(item.Path, cancellationToken), cancellationToken).ConfigureAwait(true);
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var index = Properties.IndexOf(counting);
        var prefix = complete ? string.Empty : "≥ ";
        var stats = new PreviewProperty(Loc.Get("Preview_Contents"), prefix + Loc.Format("Preview_FolderStats", files.ToString("N0", CultureInfo.CurrentCulture), folders.ToString("N0", CultureInfo.CurrentCulture)));
        var size = new PreviewProperty(Loc.Get("Preview_Size"), prefix + ByteSizeFormatter.Format(bytes, CultureInfo.CurrentCulture));
        if (index >= 0)
        {
            Properties[index] = stats;
            Properties.Insert(index + 1, size);
        }
    }

    private static (long Files, long Folders, long Bytes, bool Complete) CountFolder(string path, CancellationToken cancellationToken)
    {
        long files = 0;
        long folders = 0;
        long bytes = 0;
        var deadline = Environment.TickCount64 + 2500;
        var pending = new Stack<string>();
        pending.Push(path);
        while (pending.Count > 0)
        {
            if (cancellationToken.IsCancellationRequested || Environment.TickCount64 > deadline)
            {
                return (files, folders, bytes, false);
            }

            var directory = pending.Pop();
            foreach (var raw in FileSystemEnumerator.Enumerate(directory, cancellationToken))
            {
                if (raw.IsDirectory)
                {
                    folders++;
                    if (!raw.IsLinkLoopRisk)
                    {
                        pending.Push(PathText.Combine(directory, raw.Name));
                    }
                }
                else
                {
                    files++;
                    bytes += raw.Size;
                }
            }
        }

        return (files, folders, bytes, true);
    }

    private static BitmapSource? DecodeImage(string path)
    {
        try
        {
            using var stream = new FileStream(PathText.ToLongPath(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.DecodePixelWidth = 900;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or FileFormatException)
        {
            return null;
        }
    }

    private static (string? Text, bool Truncated) ReadText(string path)
    {
        try
        {
            using var stream = new FileStream(PathText.ToLongPath(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 16 * 1024, FileOptions.SequentialScan);
            var buffer = new byte[Math.Min(TextPreviewBytes, Math.Max(0, stream.Length))];
            var read = 0;
            while (read < buffer.Length)
            {
                var chunk = stream.Read(buffer, read, buffer.Length - read);
                if (chunk == 0)
                {
                    break;
                }

                read += chunk;
            }

            if (LooksBinary(buffer, read))
            {
                return (null, false);
            }

            var text = Decode(buffer, read);
            var truncated = stream.Length > read;
            var lines = 0;
            for (var index = 0; index < text.Length; index++)
            {
                if (text[index] == '\n' && ++lines >= TextPreviewLines)
                {
                    return (text[..index], true);
                }
            }

            return (text, truncated);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (null, false);
        }
    }

    private static bool LooksBinary(byte[] buffer, int length)
    {
        if (length >= 2 && ((buffer[0] == 0xFF && buffer[1] == 0xFE) || (buffer[0] == 0xFE && buffer[1] == 0xFF)))
        {
            return false;
        }

        var sample = Math.Min(length, 8000);
        for (var index = 0; index < sample; index++)
        {
            if (buffer[index] == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static string Decode(byte[] buffer, int length)
    {
        if (length >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(buffer, 3, length - 3);
        }

        if (length >= 2 && buffer[0] == 0xFF && buffer[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(buffer, 2, length - 2);
        }

        if (length >= 2 && buffer[0] == 0xFE && buffer[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(buffer, 2, length - 2);
        }

        try
        {
            var strict = new UTF8Encoding(false, true);
            return strict.GetString(buffer, 0, length);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(buffer, 0, length);
        }
    }
}
