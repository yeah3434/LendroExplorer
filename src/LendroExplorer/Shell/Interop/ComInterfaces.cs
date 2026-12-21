using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace LendroExplorer.Shell.Interop;

public enum ShellItemDisplayName : uint
{
    NormalDisplay = 0x00000000,
    ParentRelativeParsing = 0x80018001,
    DesktopAbsoluteParsing = 0x80028000,
    ParentRelativeEditing = 0x80031001,
    DesktopAbsoluteEditing = 0x8004C000,
    FileSystemPath = 0x80058000,
    Url = 0x80068000,
    ParentRelativeForAddressBar = 0x8007C001,
    ParentRelative = 0x80080001
}

[Flags]
public enum ShellImageFlags : uint
{
    ResizeToFit = 0x00,
    BiggerSizeOk = 0x01,
    MemoryOnly = 0x02,
    IconOnly = 0x04,
    ThumbnailOnly = 0x08,
    InCacheOnly = 0x10,
    CropToSquare = 0x20,
    WideThumbnails = 0x40,
    IconBackground = 0x80,
    ScaleUp = 0x100
}

public static class ShellGuids
{
    public static readonly Guid BindHandlerUiObject = new("3981E225-F559-11D3-8E3A-00C04F6837D5");
    public static readonly Guid BindHandlerShellFolder = new("3981E224-F559-11D3-8E3A-00C04F6837D5");
    public static readonly Guid BindHandlerEnumItems = new("94F60519-2850-4924-AA5A-D15E84868039");
    public static readonly Guid BindHandlerDataObject = new("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4");
    public static readonly Guid FileOperationClass = new("3AD05575-8857-4850-9277-11B85BDB8E09");
    public static readonly Guid ShellLinkClass = new("00021401-0000-0000-C000-000000000046");
    public static readonly Guid DataObjectInterface = new("0000010E-0000-0000-C000-000000000046");

    public const uint SfgaoFolder = 0x20000000;
    public const uint SfgaoFileSystem = 0x40000000;
    public const uint SfgaoFileSysAncestor = 0x10000000;
    public const uint SfgaoStream = 0x00400000;
    public const uint SfgaoHidden = 0x00080000;
    public const uint SfgaoLink = 0x00010000;
}

[GeneratedComInterface]
[Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
public partial interface IShellItem
{
    [PreserveSig]
    int BindToHandler(nint bindContext, in Guid handlerId, in Guid interfaceId, out nint result);

    [PreserveSig]
    int GetParent(out nint parent);

    [PreserveSig]
    int GetDisplayName(ShellItemDisplayName kind, out nint name);

    [PreserveSig]
    int GetAttributes(uint mask, out uint attributes);

    [PreserveSig]
    int Compare(nint other, uint hint, out int order);
}

[GeneratedComInterface]
[Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93")]
public partial interface IShellItem2 : IShellItem
{
    [PreserveSig]
    int GetPropertyStore(int flags, in Guid interfaceId, out nint store);

    [PreserveSig]
    int GetPropertyStoreWithCreateObject(int flags, nint createObject, in Guid interfaceId, out nint store);

    [PreserveSig]
    int GetPropertyStoreForKeys(nint keys, uint count, int flags, in Guid interfaceId, out nint store);

    [PreserveSig]
    int GetPropertyDescriptionList(in PropertyKey keyType, in Guid interfaceId, out nint list);

    [PreserveSig]
    int Update(nint bindContext);

    [PreserveSig]
    int GetProperty(in PropertyKey key, nint value);

    [PreserveSig]
    int GetCLSID(in PropertyKey key, out Guid classId);

    [PreserveSig]
    int GetFileTime(in PropertyKey key, out NativeFileTime fileTime);

    [PreserveSig]
    int GetInt32(in PropertyKey key, out int value);

    [PreserveSig]
    int GetString(in PropertyKey key, out nint value);

    [PreserveSig]
    int GetUInt32(in PropertyKey key, out uint value);

    [PreserveSig]
    int GetUInt64(in PropertyKey key, out ulong value);

    [PreserveSig]
    int GetBool(in PropertyKey key, out int value);
}

[GeneratedComInterface]
[Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
public partial interface IShellItemImageFactory
{
    [PreserveSig]
    int GetImage(NativeSize size, ShellImageFlags flags, out nint bitmap);
}

[GeneratedComInterface]
[Guid("B63EA76D-1F85-456F-A19C-48159EFA858B")]
public partial interface IShellItemArray
{
    [PreserveSig]
    int BindToHandler(nint bindContext, in Guid handlerId, in Guid interfaceId, out nint result);

    [PreserveSig]
    int GetPropertyStore(int flags, in Guid interfaceId, out nint store);

    [PreserveSig]
    int GetPropertyDescriptionList(in PropertyKey keyType, in Guid interfaceId, out nint list);

    [PreserveSig]
    int GetAttributes(int attributeFlags, uint mask, out uint attributes);

    [PreserveSig]
    int GetCount(out uint count);

    [PreserveSig]
    int GetItemAt(uint index, out IShellItem item);

    [PreserveSig]
    int EnumItems(out nint enumerator);
}

[GeneratedComInterface]
[Guid("70629033-E363-4A28-A567-0DB78006E6D7")]
public partial interface IEnumShellItems
{
    [PreserveSig]
    int Next(uint count, out IShellItem item, out uint fetched);

    [PreserveSig]
    int Skip(uint count);

    [PreserveSig]
    int Reset();

    [PreserveSig]
    int Clone(out nint enumerator);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2")]
public partial interface IFileOperationProgressSink
{
    [PreserveSig]
    int StartOperations();

    [PreserveSig]
    int FinishOperations(int result);

    [PreserveSig]
    int PreRenameItem(uint flags, IShellItem? item, string? newName);

    [PreserveSig]
    int PostRenameItem(uint flags, IShellItem? item, string? newName, int result, IShellItem? created);

    [PreserveSig]
    int PreMoveItem(uint flags, IShellItem? item, IShellItem? destination, string? newName);

    [PreserveSig]
    int PostMoveItem(uint flags, IShellItem? item, IShellItem? destination, string? newName, int result, IShellItem? created);

    [PreserveSig]
    int PreCopyItem(uint flags, IShellItem? item, IShellItem? destination, string? newName);

    [PreserveSig]
    int PostCopyItem(uint flags, IShellItem? item, IShellItem? destination, string? newName, int result, IShellItem? created);

    [PreserveSig]
    int PreDeleteItem(uint flags, IShellItem? item);

    [PreserveSig]
    int PostDeleteItem(uint flags, IShellItem? item, int result, IShellItem? created);

    [PreserveSig]
    int PreNewItem(uint flags, IShellItem? destination, string? newName);

    [PreserveSig]
    int PostNewItem(uint flags, IShellItem? destination, string? newName, string? templateName, uint attributes, int result, IShellItem? created);

    [PreserveSig]
    int UpdateProgress(uint workTotal, uint workSoFar);

    [PreserveSig]
    int ResetTimer();

    [PreserveSig]
    int PauseTimer();

    [PreserveSig]
    int ResumeTimer();
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8")]
public partial interface IFileOperation
{
    [PreserveSig]
    int Advise(IFileOperationProgressSink sink, out uint cookie);

    [PreserveSig]
    int Unadvise(uint cookie);

    [PreserveSig]
    int SetOperationFlags(uint flags);

    [PreserveSig]
    int SetProgressMessage(string message);

    [PreserveSig]
    int SetProgressDialog(nint dialog);

    [PreserveSig]
    int SetProperties(nint properties);

    [PreserveSig]
    int SetOwnerWindow(nint owner);

    [PreserveSig]
    int ApplyPropertiesToItem(IShellItem item);

    [PreserveSig]
    int ApplyPropertiesToItems(nint items);

    [PreserveSig]
    int RenameItem(IShellItem item, string newName, IFileOperationProgressSink? sink);

    [PreserveSig]
    int RenameItems(nint items, string newName);

    [PreserveSig]
    int MoveItem(IShellItem item, IShellItem destination, string? newName, IFileOperationProgressSink? sink);

    [PreserveSig]
    int MoveItems(nint items, IShellItem destination);

    [PreserveSig]
    int CopyItem(IShellItem item, IShellItem destination, string? copyName, IFileOperationProgressSink? sink);

    [PreserveSig]
    int CopyItems(nint items, IShellItem destination);

    [PreserveSig]
    int DeleteItem(IShellItem item, IFileOperationProgressSink? sink);

    [PreserveSig]
    int DeleteItems(nint items);

    [PreserveSig]
    int NewItem(IShellItem destination, uint attributes, string name, string? templateName, IFileOperationProgressSink? sink);

    [PreserveSig]
    int PerformOperations();

    [PreserveSig]
    int GetAnyOperationsAborted(out int aborted);
}

[GeneratedComInterface]
[Guid("000214E4-0000-0000-C000-000000000046")]
public partial interface IContextMenu
{
    [PreserveSig]
    int QueryContextMenu(nint menu, uint indexMenu, uint firstCommand, uint lastCommand, uint flags);

    [PreserveSig]
    int InvokeCommand(nint commandInfo);

    [PreserveSig]
    int GetCommandString(nuint command, uint type, nint reserved, nint name, uint maxLength);
}

[GeneratedComInterface]
[Guid("000214F4-0000-0000-C000-000000000046")]
public partial interface IContextMenu2 : IContextMenu
{
    [PreserveSig]
    int HandleMenuMsg(uint message, nint wParam, nint lParam);
}

[GeneratedComInterface]
[Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719")]
public partial interface IContextMenu3 : IContextMenu2
{
    [PreserveSig]
    int HandleMenuMsg2(uint message, nint wParam, nint lParam, out nint result);
}

[GeneratedComInterface]
[Guid("000214E6-0000-0000-C000-000000000046")]
public partial interface IShellFolder
{
    [PreserveSig]
    int ParseDisplayName(nint window, nint bindContext, nint displayName, nint eaten, out nint idList, nint attributes);

    [PreserveSig]
    int EnumObjects(nint window, uint flags, out nint enumerator);

    [PreserveSig]
    int BindToObject(nint idList, nint bindContext, in Guid interfaceId, out nint result);

    [PreserveSig]
    int BindToStorage(nint idList, nint bindContext, in Guid interfaceId, out nint result);

    [PreserveSig]
    int CompareIDs(nint parameter, nint first, nint second);

    [PreserveSig]
    int CreateViewObject(nint owner, in Guid interfaceId, out nint result);

    [PreserveSig]
    int GetAttributesOf(uint count, nint idLists, ref uint attributes);

    [PreserveSig]
    int GetUIObjectOf(nint owner, uint count, nint idLists, in Guid interfaceId, nint reserved, out nint result);

    [PreserveSig]
    int GetDisplayNameOf(nint idList, uint flags, nint name);

    [PreserveSig]
    int SetNameOf(nint owner, nint idList, nint name, uint flags, out nint outIdList);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("000214F9-0000-0000-C000-000000000046")]
public unsafe partial interface IShellLinkW
{
    [PreserveSig]
    int GetPath(char* file, int maxLength, nint findData, uint flags);

    [PreserveSig]
    int GetIDList(out nint idList);

    [PreserveSig]
    int SetIDList(nint idList);

    [PreserveSig]
    int GetDescription(char* description, int maxLength);

    [PreserveSig]
    int SetDescription(string description);

    [PreserveSig]
    int GetWorkingDirectory(char* directory, int maxLength);

    [PreserveSig]
    int SetWorkingDirectory(string directory);

    [PreserveSig]
    int GetArguments(char* arguments, int maxLength);

    [PreserveSig]
    int SetArguments(string arguments);

    [PreserveSig]
    int GetHotkey(out ushort hotkey);

    [PreserveSig]
    int SetHotkey(ushort hotkey);

    [PreserveSig]
    int GetShowCmd(out int command);

    [PreserveSig]
    int SetShowCmd(int command);

    [PreserveSig]
    int GetIconLocation(char* iconPath, int maxLength, out int iconIndex);

    [PreserveSig]
    int SetIconLocation(string iconPath, int iconIndex);

    [PreserveSig]
    int SetRelativePath(string path, uint reserved);

    [PreserveSig]
    int Resolve(nint window, uint flags);

    [PreserveSig]
    int SetPath(string file);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("0000010B-0000-0000-C000-000000000046")]
public partial interface IPersistFile
{
    [PreserveSig]
    int GetClassID(out Guid classId);

    [PreserveSig]
    int IsDirty();

    [PreserveSig]
    int Load(string fileName, uint mode);

    [PreserveSig]
    int Save(string? fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);

    [PreserveSig]
    int SaveCompleted(string? fileName);

    [PreserveSig]
    int GetCurFile(out nint fileName);
}
