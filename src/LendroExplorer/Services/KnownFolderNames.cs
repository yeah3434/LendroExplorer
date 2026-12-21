using LendroExplorer.Core.Paths;
using LendroExplorer.Localization;
using LendroExplorer.Shell;

namespace LendroExplorer.Services;

public static class KnownFolderNames
{
    public static string? DisplayNameFor(string path)
    {
        var id = SpecialFolderRegistry.Identify(path);
        if (id is null)
        {
            return null;
        }

        return NameFor(id.Value);
    }

    public static string? NameFor(Guid id)
    {
        if (id == KnownFolders.Desktop)
        {
            return Loc.Get("Folder_Desktop");
        }

        if (id == KnownFolders.Downloads)
        {
            return Loc.Get("Folder_Downloads");
        }

        if (id == KnownFolders.Documents)
        {
            return Loc.Get("Folder_Documents");
        }

        if (id == KnownFolders.Pictures)
        {
            return Loc.Get("Folder_Pictures");
        }

        if (id == KnownFolders.Music)
        {
            return Loc.Get("Folder_Music");
        }

        if (id == KnownFolders.Videos)
        {
            return Loc.Get("Folder_Videos");
        }

        return null;
    }

    public static string IconKeyFor(string path)
    {
        var id = SpecialFolderRegistry.Identify(path);
        if (id == KnownFolders.Desktop)
        {
            return "IconDesktop";
        }

        if (id == KnownFolders.Downloads)
        {
            return "IconDownload";
        }

        if (id == KnownFolders.Documents)
        {
            return "IconDocument";
        }

        if (id == KnownFolders.Pictures)
        {
            return "IconPicture";
        }

        if (id == KnownFolders.Music)
        {
            return "IconMusic";
        }

        if (id == KnownFolders.Videos)
        {
            return "IconVideo";
        }

        return PathText.IsDriveRoot(path) ? "IconDrive" : "IconFolder";
    }
}
