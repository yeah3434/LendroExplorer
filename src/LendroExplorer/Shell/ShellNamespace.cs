using System.IO;
using LendroExplorer.Shell.Interop;
using Microsoft.Win32;

namespace LendroExplorer.Shell;

public sealed record ShellChild(string Name, string ParsingName, bool IsFolder, string? FileSystemPath);

public sealed record CloudRoot(string Name, string Path);

public sealed record WslDistribution(string Name, string Path);

public static class ShellNamespace
{
    private const string NameSpaceKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Desktop\NameSpace";
    private const string LxssKey = @"Software\Microsoft\Windows\CurrentVersion\Lxss";

    public static IReadOnlyList<ShellChild> EnumerateKnownFolder(Guid folderId, CancellationToken cancellationToken)
    {
        var folder = ComHelpers.CreateKnownFolderItem(folderId);
        return folder is null ? [] : EnumerateAndRelease(folder, cancellationToken);
    }

    public static IReadOnlyList<ShellChild> EnumerateParsingName(string parsingName, CancellationToken cancellationToken)
    {
        var folder = ComHelpers.CreateItem(parsingName);
        return folder is null ? [] : EnumerateAndRelease(folder, cancellationToken);
    }

    public static string? GetDisplayName(string parsingName)
    {
        var item = ComHelpers.CreateItem(parsingName);
        if (item is null)
        {
            return null;
        }

        try
        {
            return ComHelpers.GetDisplayName(item, ShellItemDisplayName.NormalDisplay);
        }
        finally
        {
            ComHelpers.Release(item);
        }
    }

    public static string? ResolveShellPath(string input, out bool isVirtual)
    {
        isVirtual = false;
        var item = ComHelpers.CreateItem(input);
        if (item is null)
        {
            return null;
        }

        try
        {
            var fileSystemPath = ComHelpers.GetDisplayName(item, ShellItemDisplayName.FileSystemPath);
            if (!string.IsNullOrEmpty(fileSystemPath))
            {
                return fileSystemPath;
            }

            isVirtual = true;
            return ComHelpers.GetDisplayName(item, ShellItemDisplayName.DesktopAbsoluteParsing);
        }
        finally
        {
            ComHelpers.Release(item);
        }
    }

    public static IReadOnlyList<CloudRoot> GetCloudRoots()
    {
        var roots = new List<CloudRoot>();
        try
        {
            using var nameSpace = Registry.CurrentUser.OpenSubKey(NameSpaceKey);
            if (nameSpace is not null)
            {
                foreach (var clsid in nameSpace.GetSubKeyNames())
                {
                    using var classKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\CLSID\{clsid}");
                    if (classKey is null || classKey.GetValue("System.IsPinnedToNameSpaceTree") is not int pinned || pinned == 0)
                    {
                        continue;
                    }

                    using var bag = classKey.OpenSubKey(@"Instance\InitPropertyBag");
                    var target = bag?.GetValue("TargetFolderPath") as string;
                    var name = classKey.GetValue(null) as string;
                    if (!string.IsNullOrWhiteSpace(target) && !string.IsNullOrWhiteSpace(name) && Directory.Exists(target))
                    {
                        roots.Add(new CloudRoot(name, target));
                    }
                }
            }
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            Services.AppLog.Warn("No se pudieron leer las raíces de la nube", exception);
        }

        if (roots.Count == 0 && KnownFolders.GetPath(KnownFolders.OneDrive) is { } oneDrive && Directory.Exists(oneDrive))
        {
            roots.Add(new CloudRoot("OneDrive", oneDrive));
        }

        return roots
            .GroupBy(root => root.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(root => root.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<WslDistribution> GetWslDistributions()
    {
        var list = new List<WslDistribution>();
        try
        {
            using var lxss = Registry.CurrentUser.OpenSubKey(LxssKey);
            if (lxss is null)
            {
                return list;
            }

            foreach (var id in lxss.GetSubKeyNames())
            {
                using var distribution = lxss.OpenSubKey(id);
                if (distribution?.GetValue("DistributionName") is string name && !string.IsNullOrWhiteSpace(name))
                {
                    list.Add(new WslDistribution(name, $@"\\wsl.localhost\{name}"));
                }
            }
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            Services.AppLog.Warn("No se pudieron leer las distribuciones WSL", exception);
        }

        return list.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static IReadOnlyList<ShellChild> EnumerateAndRelease(IShellItem folder, CancellationToken cancellationToken)
    {
        var children = new List<ShellChild>();
        try
        {
            foreach (var child in ComHelpers.EnumerateChildren(folder, cancellationToken))
            {
                try
                {
                    var name = ComHelpers.GetDisplayName(child, ShellItemDisplayName.NormalDisplay);
                    var parsing = ComHelpers.GetDisplayName(child, ShellItemDisplayName.DesktopAbsoluteParsing);
                    if (name is null || parsing is null)
                    {
                        continue;
                    }

                    var attributes = ComHelpers.GetAttributes(child, ShellGuids.SfgaoFolder | ShellGuids.SfgaoFileSystem | ShellGuids.SfgaoStream);
                    var isFolder = (attributes & ShellGuids.SfgaoFolder) != 0 && (attributes & ShellGuids.SfgaoStream) == 0;
                    var fileSystemPath = (attributes & ShellGuids.SfgaoFileSystem) != 0 ? ComHelpers.GetDisplayName(child, ShellItemDisplayName.FileSystemPath) : null;
                    children.Add(new ShellChild(name, parsing, isFolder, fileSystemPath));
                }
                finally
                {
                    ComHelpers.Release(child);
                }
            }
        }
        finally
        {
            ComHelpers.Release(folder);
        }

        return children;
    }
}
