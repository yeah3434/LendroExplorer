using LendroExplorer.Core.Paths;

namespace LendroExplorer.Services;

public enum LocationKind
{
    FileSystem,
    Home,
    Gallery,
    ThisPC,
    Network,
    Linux,
    RecycleBin,
    Shell,
    Zip,
    Search,
    Settings
}

public sealed record Location(LocationKind Kind, string Path = "", string Query = "")
{
    private const string Scheme = "lendro:";

    public static Location Home { get; } = new(LocationKind.Home);

    public static Location Gallery { get; } = new(LocationKind.Gallery);

    public static Location ThisPC { get; } = new(LocationKind.ThisPC);

    public static Location Network { get; } = new(LocationKind.Network);

    public static Location Linux { get; } = new(LocationKind.Linux);

    public static Location RecycleBin { get; } = new(LocationKind.RecycleBin);

    public static Location Settings { get; } = new(LocationKind.Settings);

    public bool IsFileSystem => Kind == LocationKind.FileSystem;

    public bool SupportsWrite => Kind == LocationKind.FileSystem;

    public bool IsVirtualFolder => Kind is not LocationKind.FileSystem and not LocationKind.Zip;

    public string Key => Kind switch
    {
        LocationKind.FileSystem => Path,
        LocationKind.Shell => Scheme + "shell?" + Path,
        LocationKind.Zip => Scheme + "zip?" + Path + "|" + Query,
        LocationKind.Search => Scheme + "search?" + Path + "|" + Query,
        _ => Scheme + Kind.ToString().ToLowerInvariant()
    };

    public static Location FileSystem(string path) => new(LocationKind.FileSystem, PathText.Normalize(path));

    public static Location Zip(string archive, string inner) => new(LocationKind.Zip, PathText.Normalize(archive), inner.Trim('/', '\\').Replace('\\', '/'));

    public static Location Search(string scope, string query) => new(LocationKind.Search, scope, query);

    public static Location Shell(string parsingName) => new(LocationKind.Shell, parsingName);

    public static Location? FromKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        if (!key.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return FileSystem(key);
        }

        var body = key[Scheme.Length..];
        var question = body.IndexOf('?');
        var name = question >= 0 ? body[..question] : body;
        var payload = question >= 0 ? body[(question + 1)..] : string.Empty;

        switch (name.ToLowerInvariant())
        {
            case "shell":
                return Shell(payload);
            case "zip":
                var zipSeparator = payload.IndexOf('|');
                return zipSeparator < 0 ? null : Zip(payload[..zipSeparator], payload[(zipSeparator + 1)..]);
            case "search":
                var searchSeparator = payload.IndexOf('|');
                return searchSeparator < 0 ? null : Search(payload[..searchSeparator], payload[(searchSeparator + 1)..]);
        }

        return Enum.TryParse<LocationKind>(name, true, out var kind) && kind is not LocationKind.FileSystem
            ? new Location(kind)
            : null;
    }

    public bool IsSameAs(Location? other)
    {
        return other is not null && string.Equals(Key, other.Key, StringComparison.OrdinalIgnoreCase);
    }
}
