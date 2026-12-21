using System.IO;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Shell;

public sealed record DriveSnapshot(
    string Root,
    string Label,
    DriveType Type,
    bool IsReady,
    long TotalBytes,
    long FreeBytes,
    string FileSystem);

public static class DriveInfoSafe
{
    public static IReadOnlyList<string> GetFixedDrives()
    {
        var drives = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType == DriveType.Fixed && drive.IsReady)
                {
                    drives.Add(drive.RootDirectory.FullName);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return drives;
    }

    public static IReadOnlyList<DriveSnapshot> GetDrives()
    {
        using var scope = new CriticalErrorScope();
        var list = new List<DriveSnapshot>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            list.Add(Snapshot(drive));
        }

        return list;
    }

    public static DriveSnapshot? TryGet(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root))
            {
                return null;
            }

            using var scope = new CriticalErrorScope();
            return Snapshot(new DriveInfo(root));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static DriveSnapshot Snapshot(DriveInfo drive)
    {
        var root = drive.RootDirectory.FullName;
        try
        {
            if (!drive.IsReady)
            {
                return new DriveSnapshot(root, string.Empty, drive.DriveType, false, 0, 0, string.Empty);
            }

            return new DriveSnapshot(root, drive.VolumeLabel, drive.DriveType, true, drive.TotalSize, drive.AvailableFreeSpace, drive.DriveFormat);
        }
        catch (IOException)
        {
            return new DriveSnapshot(root, string.Empty, drive.DriveType, false, 0, 0, string.Empty);
        }
        catch (UnauthorizedAccessException)
        {
            return new DriveSnapshot(root, string.Empty, drive.DriveType, false, 0, 0, string.Empty);
        }
    }

    private readonly struct CriticalErrorScope : IDisposable
    {
        private readonly uint _previous;

        public CriticalErrorScope()
        {
            NativeMethods.SetThreadErrorMode(NativeMethods.SemFailCriticalErrors, out _previous);
        }

        public void Dispose()
        {
            NativeMethods.SetThreadErrorMode(_previous, out _);
        }
    }
}
