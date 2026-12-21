using System.Runtime.InteropServices;

namespace LendroExplorer.Shell.Interop;

public static partial class NativeMethods
{
    public const int SOk = 0;
    public const uint ClsctxAll = 0x17;
    public const uint ClsctxInprocServer = 0x1;

    public const uint FileAttributeReadOnly = 0x1;
    public const uint FileAttributeHidden = 0x2;
    public const uint FileAttributeSystem = 0x4;
    public const uint FileAttributeDirectory = 0x10;
    public const uint FileAttributeNormal = 0x80;
    public const uint FileAttributeReparsePoint = 0x400;
    public const uint FileAttributeOffline = 0x1000;
    public const uint FileAttributeRecallOnOpen = 0x40000;
    public const uint FileAttributePinned = 0x80000;
    public const uint FileAttributeUnpinned = 0x100000;
    public const uint FileAttributeRecallOnDataAccess = 0x400000;

    public const uint ReparseTagMountPoint = 0xA0000003;
    public const uint ReparseTagSymlink = 0xA000000C;

    public const int FindExInfoBasic = 1;
    public const int FindExSearchNameMatch = 0;
    public const uint FindFirstExLargeFetch = 0x2;
    public static readonly nint InvalidHandleValue = -1;

    public const uint ShgfiIcon = 0x100;
    public const uint ShgfiTypeName = 0x400;
    public const uint ShgfiDisplayName = 0x200;
    public const uint ShgfiSmallIcon = 0x1;
    public const uint ShgfiUseFileAttributes = 0x10;

    public const uint SeeMaskInvokeIdList = 0xC;
    public const uint SeeMaskNoCloseProcess = 0x40;
    public const uint SeeMaskFlagNoUi = 0x400;
    public const uint SeeMaskUnicode = 0x4000;
    public const int SwShowNormal = 1;
    public const int SwRestore = 9;
    public const int SwShow = 5;

    public const uint ShopFilePath = 0x2;
    public const uint OaifAllowRegistration = 0x1;
    public const uint OaifRegisterExt = 0x2;
    public const uint OaifExec = 0x4;

    public const uint TpmReturnCmd = 0x100;
    public const uint TpmRightButton = 0x2;
    public const uint TpmLeftAlign = 0x0;

    public const int ThreadModeBackgroundBegin = 0x10000;
    public const int ThreadModeBackgroundEnd = 0x20000;
    public const uint SemFailCriticalErrors = 0x1;

    public const int DwmwaUseImmersiveDarkMode = 20;
    public const int DwmwaWindowCornerPreference = 33;
    public const int DwmwaSystemBackdropType = 38;

    public const uint ModAlt = 0x1;
    public const uint ModControl = 0x2;
    public const uint ModNoRepeat = 0x4000;
    public const int WmHotkey = 0x312;

    public const uint ShcneAssocChanged = 0x08000000;
    public const uint ShcnfIdList = 0x0;

    [LibraryImport("ole32.dll")]
    public static partial int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid interfaceId, out nint instance);

    [LibraryImport("ole32.dll")]
    public static partial int OleGetClipboard(out nint dataObject);

    [LibraryImport("ole32.dll")]
    public static partial int CoMarshalInterThreadInterfaceInStream(in Guid interfaceId, nint unknown, out nint stream);

    [LibraryImport("ole32.dll")]
    public static partial int CoGetInterfaceAndReleaseStream(nint stream, in Guid interfaceId, out nint result);

    [LibraryImport("ole32.dll")]
    public static partial void CoTaskMemFree(nint memory);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int SHCreateItemFromParsingName(string path, nint bindContext, in Guid interfaceId, out nint item);

    [LibraryImport("shell32.dll")]
    public static partial int SHGetKnownFolderPath(in Guid folderId, uint flags, nint token, out nint path);

    [LibraryImport("shell32.dll")]
    public static partial int SHGetKnownFolderItem(in Guid folderId, uint flags, nint token, in Guid interfaceId, out nint item);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int SHParseDisplayName(string name, nint bindContext, out nint idList, uint attributesIn, out uint attributesOut);

    [LibraryImport("shell32.dll")]
    public static partial int SHCreateShellItemArrayFromIDLists(uint count, nint[] idLists, out nint itemArray);

    [LibraryImport("shell32.dll")]
    public static partial int SHCreateItemFromIDList(nint idList, in Guid interfaceId, out nint item);

    [LibraryImport("shell32.dll")]
    public static partial void ILFree(nint idList);

    [LibraryImport("shell32.dll", EntryPoint = "SHGetFileInfoW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

    [LibraryImport("shell32.dll", EntryPoint = "ShellExecuteExW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShellExecuteEx(ref ShellExecuteInfo info);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SHObjectProperties(nint window, uint type, string objectName, string? page);

    [LibraryImport("shell32.dll")]
    public static partial int SHMultiFileProperties(nint dataObject, uint flags);

    [LibraryImport("shell32.dll")]
    public static partial int SHOpenWithDialog(nint window, ref OpenAsInfo info);

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShellNotifyIcon(uint message, ref NotifyIconData data);

    [LibraryImport("shell32.dll")]
    public static partial void SHChangeNotify(uint eventId, uint flags, nint item1, nint item2);

    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint ExtractIconEx(string file, int index, out nint large, out nint small, uint count);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    public static partial nint SetWindowLongPtr(nint window, int index, nint value);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterWindowMessage(string name);

    [LibraryImport("kernel32.dll", EntryPoint = "FindFirstFileExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    public static partial nint FindFirstFileEx(string fileName, int infoLevel, out Win32FindData findData, int searchOp, nint searchFilter, uint additionalFlags);

    [LibraryImport("kernel32.dll", EntryPoint = "FindNextFileW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FindNextFile(nint findHandle, out Win32FindData findData);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FindClose(nint findHandle);

    [LibraryImport("kernel32.dll")]
    public static partial nint GetCurrentThread();

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetThreadPriority(nint thread, int priority);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetThreadErrorMode(uint newMode, out uint oldMode);

    [LibraryImport("user32.dll")]
    public static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyMenu(nint menu);

    [LibraryImport("user32.dll")]
    public static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out NativePoint point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(nint icon);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint virtualKey);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(nint window, int id);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AllowSetForegroundWindow(int processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint serverProcessId);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll")]
    public static partial uint GetClipboardSequenceNumber();

    [LibraryImport("user32.dll")]
    public static partial int GetSystemMetricsForDpi(int index, uint dpi);

    [LibraryImport("user32.dll")]
    public static partial nint MonitorFromWindow(nint window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteObject(nint handle);

    [LibraryImport("gdi32.dll", EntryPoint = "GetObjectW")]
    public static partial int GetObject(nint handle, int size, out NativeBitmap bitmap);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmExtendFrameIntoClientArea(nint window, ref NativeMargins margins);

    [LibraryImport("uxtheme.dll", EntryPoint = "#135")]
    public static partial int SetPreferredAppMode(int mode);

    [LibraryImport("uxtheme.dll", EntryPoint = "#136")]
    public static partial void FlushMenuThemes();

    public static bool Succeeded(int hresult) => hresult >= 0;

    public static string? TakeCoTaskString(nint pointer)
    {
        if (pointer == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(pointer);
        }
        finally
        {
            CoTaskMemFree(pointer);
        }
    }
}
