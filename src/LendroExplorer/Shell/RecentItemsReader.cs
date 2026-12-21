using System.IO;

namespace LendroExplorer.Shell;

public static class RecentItemsReader
{
    public static IReadOnlyList<string> Read(int maximum, CancellationToken cancellationToken)
    {
        var recent = KnownFolders.GetPath(KnownFolders.Recent);
        if (recent is null || !Directory.Exists(recent))
        {
            return [];
        }

        var shortcuts = FileSystemEnumerator.Enumerate(recent, cancellationToken)
            .Where(entry => !entry.IsDirectory && entry.Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(entry => entry.LastWriteTime)
            .Take(maximum * 2)
            .ToList();

        var targets = new List<string>(maximum);
        foreach (var shortcut in shortcuts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = ShortcutService.ReadTarget(Path.Combine(recent, shortcut.Name));
            if (target is null || target.StartsWith(@"\\", StringComparison.Ordinal))
            {
                continue;
            }

            targets.Add(target);
            if (targets.Count >= maximum)
            {
                break;
            }
        }

        return targets;
    }
}
