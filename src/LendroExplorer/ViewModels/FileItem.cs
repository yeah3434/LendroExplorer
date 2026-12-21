using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LendroExplorer.Core.Formatting;
using LendroExplorer.Core.Paths;
using LendroExplorer.Core.Search;
using LendroExplorer.Localization;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.ViewModels;

public enum ItemKind
{
    File,
    Folder,
    Drive,
    Virtual
}

public enum CloudState
{
    None,
    OnlineOnly,
    LocallyAvailable,
    AlwaysAvailable
}

public sealed partial class FileItem : ObservableObject, IDisplayEntry
{
    private string? _modifiedText;
    private string? _createdText;
    private string? _sizeText;
    private string? _extension;

    public FileItem(
        string path,
        string name,
        ItemKind kind,
        long size,
        long modifiedFileTime,
        long createdFileTime,
        uint attributes,
        string typeName,
        bool showExtension,
        CloudState cloud = CloudState.None)
    {
        Path = path;
        Name = name;
        Kind = kind;
        Size = size;
        ModifiedFileTime = modifiedFileTime;
        CreatedFileTime = createdFileTime;
        Attributes = attributes;
        TypeName = typeName;
        Cloud = cloud;
        DisplayName = kind == ItemKind.File && !showExtension && name.LastIndexOf('.') > 0
            ? name[..name.LastIndexOf('.')]
            : name;
        Modified = modifiedFileTime > 0 ? SafeFromFileTime(modifiedFileTime) : DateTime.MinValue;
    }

    public string Path { get; }

    public string Name { get; }

    public string DisplayName { get; init; }

    public string Extension => _extension ??= Kind is ItemKind.Folder or ItemKind.Drive || IsContainer || Name.LastIndexOf('.') <= 0
        ? string.Empty
        : FileTypeCatalog.NormalizeExtension(Name);

    public bool UsesExtensionIcon { get; init; }

    public ItemKind Kind { get; }

    public long Size { get; }

    public long ModifiedFileTime { get; }

    public long CreatedFileTime { get; }

    public DateTime Modified { get; }

    public DateTime Created => CreatedFileTime > 0 ? SafeFromFileTime(CreatedFileTime) : DateTime.MinValue;

    public uint Attributes { get; }

    public string TypeName { get; }

    public CloudState Cloud { get; }

    public string? LocationText { get; init; }

    public string? ParsingName { get; init; }

    public string? Category { get; init; }

    public int CategoryOrder { get; init; }

    public bool IsContainer { get; init; }

    public long TotalBytes { get; init; }

    public long FreeBytes { get; init; }

    public bool IsArchive => Kind == ItemKind.File && Extension == "zip";

    public bool IsFolder => Kind is ItemKind.Folder or ItemKind.Drive || (Kind == ItemKind.Virtual && IsContainer);

    public bool IsHidden => (Attributes & NativeMethods.FileAttributeHidden) != 0;

    public bool IsFileSystem => Kind is ItemKind.File or ItemKind.Folder or ItemKind.Drive;

    public bool IsCloudOnly => Cloud == CloudState.OnlineOnly;

    public bool HasCloudBadge => Cloud != CloudState.None;

    public double UsedFraction => TotalBytes > 0 ? Math.Clamp(1 - FreeBytes / (double)TotalBytes, 0, 1) : 0;

    public bool IsNearlyFull => TotalBytes > 0 && UsedFraction >= 0.9;

    public string CapacityText => TotalBytes > 0
        ? Loc.Format("Drive_Capacity", ByteSizeFormatter.Format(FreeBytes, CultureInfo.CurrentCulture), ByteSizeFormatter.Format(TotalBytes, CultureInfo.CurrentCulture))
        : string.Empty;

    public string ModifiedText => _modifiedText ??= FormatDate(Modified);

    public string CreatedText => _createdText ??= FormatDate(Created);

    public string SizeText => _sizeText ??= Kind == ItemKind.File ? ByteSizeFormatter.FormatKilobytes(Size, CultureInfo.CurrentCulture) : string.Empty;

    public string FriendlySizeText => Kind == ItemKind.File ? ByteSizeFormatter.Format(Size, CultureInfo.CurrentCulture) : string.Empty;

    public string FolderText => LocationText ?? PathText.GetParent(Path) ?? string.Empty;

    public string AttributesText
    {
        get
        {
            var flags = new char[5];
            var count = 0;
            if ((Attributes & NativeMethods.FileAttributeReadOnly) != 0)
            {
                flags[count++] = 'R';
            }

            if (IsHidden)
            {
                flags[count++] = 'H';
            }

            if ((Attributes & NativeMethods.FileAttributeSystem) != 0)
            {
                flags[count++] = 'S';
            }

            if ((Attributes & 0x20) != 0)
            {
                flags[count++] = 'A';
            }

            if ((Attributes & NativeMethods.FileAttributeReparsePoint) != 0)
            {
                flags[count++] = 'L';
            }

            return new string(flags, 0, count);
        }
    }

    [ObservableProperty]
    public partial bool IsCut { get; set; }

    [ObservableProperty]
    public partial bool IsRenaming { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<TextRange>? Highlights { get; set; }

    public double Score { get; set; }

    internal IReadOnlyList<TextRange>? PendingHighlights { get; set; }

    public void CommitHighlights()
    {
        if (!ReferenceEquals(Highlights, PendingHighlights))
        {
            Highlights = PendingHighlights;
        }
    }

    public static CloudState DetectCloudState(uint attributes, bool underSyncRoot)
    {
        if ((attributes & (NativeMethods.FileAttributeRecallOnDataAccess | NativeMethods.FileAttributeRecallOnOpen | NativeMethods.FileAttributeOffline)) != 0)
        {
            return CloudState.OnlineOnly;
        }

        if ((attributes & NativeMethods.FileAttributePinned) != 0)
        {
            return CloudState.AlwaysAvailable;
        }

        if ((attributes & NativeMethods.FileAttributeUnpinned) != 0)
        {
            return CloudState.OnlineOnly;
        }

        return underSyncRoot ? CloudState.LocallyAvailable : CloudState.None;
    }

    public static string FormatDate(DateTime value)
    {
        if (value == DateTime.MinValue)
        {
            return string.Empty;
        }

        var culture = CultureInfo.CurrentCulture;
        return value.ToString(culture.DateTimeFormat.ShortDatePattern, culture) + " " + value.ToString(culture.DateTimeFormat.ShortTimePattern, culture);
    }

    private static DateTime SafeFromFileTime(long fileTime)
    {
        try
        {
            return DateTime.FromFileTime(fileTime);
        }
        catch (ArgumentOutOfRangeException)
        {
            return DateTime.MinValue;
        }
    }
}
