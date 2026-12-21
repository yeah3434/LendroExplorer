using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using LendroExplorer.Core.Paths;
using LendroExplorer.Localization;
using LendroExplorer.Shell;
using LendroExplorer.Shell.Interop;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Services;

public sealed record ListingOptions(bool ShowHidden, bool ShowProtected, bool ShowExtensions);

public sealed class ItemFactory
{
    private readonly ConcurrentDictionary<string, string> _typeNames = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<CloudRoot> _cloudRoots = [];

    public IReadOnlyList<CloudRoot> CloudRoots => _cloudRoots;

    public void RefreshCloudRoots()
    {
        _cloudRoots = ShellNamespace.GetCloudRoots();
    }

    public bool IsUnderCloudRoot(string path)
    {
        foreach (var root in _cloudRoots)
        {
            if (PathText.IsSameOrChild(root.Path, path))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsVisible(RawEntry raw, ListingOptions options)
    {
        if (raw.IsHidden && raw.IsSystem && !options.ShowProtected)
        {
            return false;
        }

        return !raw.IsHidden || options.ShowHidden;
    }

    public FileItem FromRaw(string directory, RawEntry raw, ListingOptions options, bool underCloudRoot)
    {
        var path = PathText.Combine(directory, raw.Name);
        var kind = raw.IsDirectory ? ItemKind.Folder : ItemKind.File;
        return new FileItem(
            path,
            raw.Name,
            kind,
            raw.IsDirectory ? 0 : raw.Size,
            raw.LastWriteTime,
            raw.CreationTime,
            raw.Attributes,
            GetTypeName(raw.Name, raw.IsDirectory),
            options.ShowExtensions,
            FileItem.DetectCloudState(raw.Attributes, underCloudRoot));
    }

    public FileItem? FromPath(string path, ListingOptions options, string? locationText = null)
    {
        var raw = FileSystemEnumerator.Stat(path);
        if (raw is null)
        {
            return null;
        }

        var directory = PathText.GetParent(path) ?? path;
        var item = FromRaw(directory, raw.Value, options, IsUnderCloudRoot(path));
        return locationText is null ? item : WithLocation(item, locationText, null, options);
    }

    public static FileItem WithLocation(FileItem item, string locationText, string? category, ListingOptions options)
    {
        return new FileItem(item.Path, item.Name, item.Kind, item.Size, item.ModifiedFileTime, item.CreatedFileTime, item.Attributes, item.TypeName, options.ShowExtensions, item.Cloud)
        {
            LocationText = locationText,
            Category = category,
            ParsingName = item.ParsingName,
            IsContainer = item.IsContainer
        };
    }

    public FileItem CreateDrive(DriveSnapshot drive)
    {
        var letter = drive.Root.TrimEnd('\\');
        var label = string.IsNullOrWhiteSpace(drive.Label) ? DefaultDriveLabel(drive.Type) : drive.Label;
        return new FileItem(drive.Root, label + " (" + letter + ")", ItemKind.Drive, drive.TotalBytes - drive.FreeBytes, 0, 0, NativeMethods.FileAttributeDirectory, DefaultDriveLabel(drive.Type), true)
        {
            DisplayName = label + " (" + letter + ")",
            TotalBytes = drive.TotalBytes,
            FreeBytes = drive.FreeBytes,
            IsContainer = true
        };
    }

    public FileItem CreateVirtual(string name, string parsingName, bool isContainer, string typeName, string? fileSystemPath = null, string? category = null)
    {
        return new FileItem(fileSystemPath ?? parsingName, name, ItemKind.Virtual, 0, 0, 0, isContainer ? NativeMethods.FileAttributeDirectory : NativeMethods.FileAttributeNormal, typeName, true)
        {
            ParsingName = parsingName,
            IsContainer = isContainer,
            Category = category
        };
    }

    public string GetTypeName(string name, bool isFolder)
    {
        if (isFolder)
        {
            return Loc.Get("Type_Folder");
        }

        var dot = name.LastIndexOf('.');
        var extension = dot > 0 ? name[dot..] : string.Empty;
        if (extension.Length == 0)
        {
            return Loc.Get("Type_File");
        }

        return _typeNames.GetOrAdd(extension, static ext =>
        {
            var info = new ShFileInfo();
            var result = NativeMethods.SHGetFileInfo(ext, NativeMethods.FileAttributeNormal, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), NativeMethods.ShgfiTypeName | NativeMethods.ShgfiUseFileAttributes);
            if (result != 0)
            {
                unsafe
                {
                    var typeName = new string(info.TypeName);
                    if (!string.IsNullOrWhiteSpace(typeName))
                    {
                        return typeName;
                    }
                }
            }

            return Loc.Format("Type_FileWithExtension", ext.TrimStart('.').ToUpperInvariant());
        });
    }

    public void ClearTypeNames() => _typeNames.Clear();

    public static string DefaultDriveLabel(DriveType type)
    {
        return type switch
        {
            DriveType.Fixed => Loc.Get("Drive_Local"),
            DriveType.Removable => Loc.Get("Drive_Removable"),
            DriveType.Network => Loc.Get("Drive_Network"),
            DriveType.CDRom => Loc.Get("Drive_Optical"),
            DriveType.Ram => Loc.Get("Drive_Ram"),
            _ => Loc.Get("Drive_Generic")
        };
    }
}
