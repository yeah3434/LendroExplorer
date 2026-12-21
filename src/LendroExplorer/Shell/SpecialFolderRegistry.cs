using System.Collections.Concurrent;
using LendroExplorer.Core.Paths;

namespace LendroExplorer.Shell;

public static class SpecialFolderRegistry
{
    private static readonly ConcurrentDictionary<string, Guid> Paths = new(StringComparer.OrdinalIgnoreCase);
    private static int _initialized;

    public static bool IsSpecial(string path)
    {
        EnsureInitialized();
        return Paths.ContainsKey(PathText.Normalize(path));
    }

    public static Guid? Identify(string path)
    {
        EnsureInitialized();
        return Paths.TryGetValue(PathText.Normalize(path), out var id) ? id : null;
    }

    public static void Refresh()
    {
        Paths.Clear();
        Interlocked.Exchange(ref _initialized, 0);
        EnsureInitialized();
    }

    private static void EnsureInitialized()
    {
        if (Interlocked.CompareExchange(ref _initialized, 1, 0) != 0)
        {
            return;
        }

        foreach (var id in new[] { KnownFolders.Desktop, KnownFolders.Downloads, KnownFolders.Documents, KnownFolders.Pictures, KnownFolders.Music, KnownFolders.Videos, KnownFolders.Profile, KnownFolders.OneDrive })
        {
            var path = KnownFolders.GetPath(id);
            if (path is not null)
            {
                Paths[PathText.Normalize(path)] = id;
            }
        }
    }
}
