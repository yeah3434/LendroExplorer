using System.Collections.Frozen;

namespace LendroExplorer.Core.Search;

public enum FileKind
{
    Image,
    Video,
    Audio,
    Document,
    Code,
    Archive,
    Folder
}

public static class FileTypeCatalog
{
    private static readonly FrozenDictionary<FileKind, FrozenSet<string>> KindExtensions = new Dictionary<FileKind, FrozenSet<string>>
    {
        [FileKind.Image] = Set("jpg", "jpeg", "jpe", "jfif", "png", "gif", "bmp", "dib", "webp", "tif", "tiff", "heic", "heif", "ico", "svg", "avif", "jxl", "raw", "cr2", "cr3", "nef", "arw", "dng", "orf", "rw2", "psd"),
        [FileKind.Video] = Set("mp4", "m4v", "mkv", "avi", "mov", "wmv", "webm", "flv", "mpg", "mpeg", "3gp", "3g2", "ts", "mts", "m2ts", "vob", "ogv"),
        [FileKind.Audio] = Set("mp3", "wav", "flac", "aac", "ogg", "oga", "m4a", "wma", "opus", "aiff", "aif", "mid", "midi", "amr", "ape", "alac"),
        [FileKind.Document] = Set("pdf", "doc", "docx", "docm", "xls", "xlsx", "xlsm", "ppt", "pptx", "odt", "ods", "odp", "rtf", "txt", "md", "epub", "csv", "tsv", "one", "pub", "xps", "oxps", "pages", "numbers", "key"),
        [FileKind.Code] = Set("cs", "csx", "xaml", "py", "pyw", "ipynb", "js", "mjs", "cjs", "ts", "tsx", "jsx", "java", "kt", "kts", "c", "cc", "cpp", "cxx", "h", "hpp", "hh", "go", "rs", "rb", "php", "html", "htm", "css", "scss", "sass", "less", "json", "jsonc", "xml", "yaml", "yml", "toml", "ini", "cfg", "conf", "sh", "bash", "zsh", "ps1", "psm1", "psd1", "bat", "cmd", "sql", "lua", "swift", "dart", "vue", "svelte", "csproj", "vbproj", "fsproj", "sln", "slnx", "props", "targets", "gradle", "r", "m", "mm", "pl", "fs", "fsx", "vb", "asm", "s", "cmake", "dockerfile", "makefile", "gd", "luau", "zig", "nim", "ex", "exs", "erl", "hs", "clj", "scala", "groovy"),
        [FileKind.Archive] = Set("zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "tbz2", "xz", "txz", "zst", "cab", "iso", "lz", "lzma", "wim")
    }.ToFrozenDictionary();

    private static readonly FrozenSet<string> TextExtensions = KindExtensions[FileKind.Code]
        .Concat(["txt", "md", "markdown", "log", "csv", "tsv", "srt", "vtt", "nfo", "gitignore", "gitattributes", "editorconfig", "env", "reg", "inf", "lst", "properties", "rst", "tex", "diff", "patch", "manifest", "resx", "config", "plist", "url"])
        .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlySet<string> GetExtensions(FileKind kind)
    {
        return KindExtensions.TryGetValue(kind, out var set) ? set : FrozenSet<string>.Empty;
    }

    public static FileKind? Classify(string extension)
    {
        foreach (var pair in KindExtensions)
        {
            if (pair.Value.Contains(extension))
            {
                return pair.Key;
            }
        }

        return null;
    }

    public static bool IsTextPreviewable(string extension)
    {
        return TextExtensions.Contains(extension);
    }

    public static bool IsKind(string extension, FileKind kind)
    {
        return GetExtensions(kind).Contains(extension);
    }

    public static string NormalizeExtension(string nameOrExtension)
    {
        var dot = nameOrExtension.LastIndexOf('.');
        var extension = dot >= 0 ? nameOrExtension[(dot + 1)..] : nameOrExtension;
        return extension.ToLowerInvariant();
    }

    public static string ExtensionOf(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        return dot <= 0 || dot == fileName.Length - 1 ? string.Empty : fileName[(dot + 1)..].ToLowerInvariant();
    }

    private static FrozenSet<string> Set(params string[] values)
    {
        return values.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }
}
