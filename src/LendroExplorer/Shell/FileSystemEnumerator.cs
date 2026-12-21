using System.ComponentModel;
using System.Runtime.InteropServices;
using LendroExplorer.Core.Paths;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Shell;

public readonly record struct RawEntry(
    string Name,
    uint Attributes,
    long Size,
    long LastWriteTime,
    long CreationTime,
    uint ReparseTag)
{
    public bool IsDirectory => (Attributes & NativeMethods.FileAttributeDirectory) != 0;

    public bool IsHidden => (Attributes & NativeMethods.FileAttributeHidden) != 0;

    public bool IsSystem => (Attributes & NativeMethods.FileAttributeSystem) != 0;

    public bool IsReparsePoint => (Attributes & NativeMethods.FileAttributeReparsePoint) != 0;

    public bool IsLinkLoopRisk => IsDirectory && IsReparsePoint && (ReparseTag == NativeMethods.ReparseTagMountPoint || ReparseTag == NativeMethods.ReparseTagSymlink);
}

public sealed class DirectoryAccessException : Exception
{
    public DirectoryAccessException(string path, int errorCode)
        : base(new Win32Exception(errorCode).Message)
    {
        Path = path;
        ErrorCode = errorCode;
    }

    public string Path { get; }

    public int ErrorCode { get; }

    public bool IsAccessDenied => ErrorCode == 5;

    public bool IsNotFound => ErrorCode is 2 or 3 or 21 or 53 or 67 or 1231;
}

public static class FileSystemEnumerator
{
    private const int ErrorFileNotFound = 2;
    private const int ErrorNoMoreFiles = 18;

    public static IEnumerable<RawEntry> Enumerate(string directory, CancellationToken cancellationToken, bool throwOnError = false)
    {
        var pattern = PathText.ForceLongPath(PathText.Combine(PathText.StripLongPrefix(directory), "*"));
        var handle = NativeMethods.FindFirstFileEx(pattern, NativeMethods.FindExInfoBasic, out var data, NativeMethods.FindExSearchNameMatch, 0, NativeMethods.FindFirstExLargeFetch);

        if (handle == NativeMethods.InvalidHandleValue)
        {
            var error = Marshal.GetLastPInvokeError();
            if (throwOnError && error != ErrorFileNotFound && error != ErrorNoMoreFiles)
            {
                throw new DirectoryAccessException(directory, error);
            }

            yield break;
        }

        try
        {
            do
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    yield break;
                }

                var entry = ToEntry(ref data);
                if (entry is { } value)
                {
                    yield return value;
                }
            }
            while (NativeMethods.FindNextFile(handle, out data));
        }
        finally
        {
            NativeMethods.FindClose(handle);
        }
    }

    public static RawEntry? Stat(string path)
    {
        var handle = NativeMethods.FindFirstFileEx(PathText.ForceLongPath(path), NativeMethods.FindExInfoBasic, out var data, NativeMethods.FindExSearchNameMatch, 0, 0);
        if (handle == NativeMethods.InvalidHandleValue)
        {
            return null;
        }

        try
        {
            return ToEntry(ref data);
        }
        finally
        {
            NativeMethods.FindClose(handle);
        }
    }

    private static unsafe RawEntry? ToEntry(ref Win32FindData data)
    {
        string name;
        fixed (char* pointer = data.FileName)
        {
            name = new string(pointer);
        }

        if (name is "." or "..")
        {
            return null;
        }

        return new RawEntry(
            name,
            data.FileAttributes,
            data.Size,
            data.LastWriteTime.Value,
            data.CreationTime.Value,
            data.Reserved0);
    }
}
