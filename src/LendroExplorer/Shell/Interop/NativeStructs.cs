using System.Runtime.InteropServices;

namespace LendroExplorer.Shell.Interop;

[StructLayout(LayoutKind.Sequential)]
public struct NativeSize
{
    public int Width;
    public int Height;

    public NativeSize(int width, int height)
    {
        Width = width;
        Height = height;
    }
}

[StructLayout(LayoutKind.Sequential)]
public struct NativePoint
{
    public int X;
    public int Y;
}

[StructLayout(LayoutKind.Sequential)]
public struct NativeMargins
{
    public int Left;
    public int Right;
    public int Top;
    public int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
public struct NativeFileTime
{
    public uint Low;
    public uint High;

    public readonly long Value => ((long)High << 32) | Low;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public unsafe struct Win32FindData
{
    public uint FileAttributes;
    public NativeFileTime CreationTime;
    public NativeFileTime LastAccessTime;
    public NativeFileTime LastWriteTime;
    public uint FileSizeHigh;
    public uint FileSizeLow;
    public uint Reserved0;
    public uint Reserved1;
    public fixed char FileName[260];
    public fixed char AlternateFileName[14];

    public readonly long Size => ((long)FileSizeHigh << 32) | FileSizeLow;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public unsafe struct ShFileInfo
{
    public nint Icon;
    public int IconIndex;
    public uint Attributes;
    public fixed char DisplayName[260];
    public fixed char TypeName[80];
}

[StructLayout(LayoutKind.Sequential)]
public struct ShellExecuteInfo
{
    public int Size;
    public uint Mask;
    public nint Window;
    public nint Verb;
    public nint File;
    public nint Parameters;
    public nint Directory;
    public int Show;
    public nint InstanceApp;
    public nint IdList;
    public nint Class;
    public nint ClassKey;
    public uint HotKey;
    public nint IconOrMonitor;
    public nint Process;
}

[StructLayout(LayoutKind.Sequential)]
public struct InvokeCommandInfoEx
{
    public int Size;
    public uint Mask;
    public nint Window;
    public nint Verb;
    public nint Parameters;
    public nint Directory;
    public int Show;
    public uint HotKey;
    public nint Icon;
    public nint Title;
    public nint VerbW;
    public nint ParametersW;
    public nint DirectoryW;
    public nint TitleW;
    public NativePoint InvokePoint;
}

[StructLayout(LayoutKind.Sequential)]
public struct OpenAsInfo
{
    public nint File;
    public nint Class;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
public struct NativeBitmap
{
    public int Type;
    public int Width;
    public int Height;
    public int WidthBytes;
    public ushort Planes;
    public ushort BitsPixel;
    public nint Bits;
}

[StructLayout(LayoutKind.Sequential)]
public struct PropertyKey
{
    public Guid FormatId;
    public uint PropertyId;

    public PropertyKey(Guid formatId, uint propertyId)
    {
        FormatId = formatId;
        PropertyId = propertyId;
    }
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public unsafe struct NotifyIconData
{
    public int Size;
    public nint Window;
    public uint Id;
    public uint Flags;
    public uint CallbackMessage;
    public nint Icon;
    public fixed char Tip[128];
    public uint State;
    public uint StateMask;
    public fixed char Info[256];
    public uint VersionOrTimeout;
    public fixed char InfoTitle[64];
    public uint InfoFlags;
    public Guid ItemGuid;
    public nint BalloonIcon;
}

[StructLayout(LayoutKind.Sequential)]
public struct NativeRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
public struct MonitorInfo
{
    public int Size;
    public NativeRect Monitor;
    public NativeRect Work;
    public uint Flags;
}
