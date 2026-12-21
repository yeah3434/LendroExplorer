using System.IO;
using System.Runtime.InteropServices;
using LendroExplorer.Core.Paths;
using LendroExplorer.Services;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.FileOps;

public sealed record FileOperationResult(bool Aborted, IReadOnlyList<OperationRecord> Records, int Result)
{
    public bool Succeeded => Result >= 0 && !Aborted;

    public IEnumerable<string> CreatedPaths => Records.Where(record => record.Succeeded && record.CreatedPath is not null).Select(record => record.CreatedPath!);
}

public sealed class FileOperationService
{
    private const uint FofRenameOnCollision = 0x8;
    private const uint FofNoConfirmation = 0x10;
    private const uint FofAllowUndo = 0x40;
    private const uint FofNoConfirmMkdir = 0x200;
    private const uint FofWantNukeWarning = 0x4000;
    private const uint FofxShowElevationPrompt = 0x40000;
    private const uint FofxRecycleOnDelete = 0x80000;
    private const uint FofxAddUndoRecord = 0x20000000;

    private const uint DefaultFlags = FofAllowUndo | FofNoConfirmMkdir | FofxShowElevationPrompt | FofxAddUndoRecord;

    public event EventHandler<IReadOnlyList<string>>? DirectoriesChanged;

    public Task<FileOperationResult> CopyAsync(IReadOnlyList<string> sources, string destination, nint owner)
    {
        var flags = DefaultFlags | (SharesParent(sources, destination) ? FofRenameOnCollision : 0);
        return RunAsync(owner, flags, (operation, _) => QueueItems(sources, items => operation.CopyItems(items, RequireItem(destination))), destination);
    }

    public Task<FileOperationResult> MoveAsync(IReadOnlyList<string> sources, string destination, nint owner)
    {
        var parents = sources.Select(PathText.GetParent).OfType<string>().Append(destination).ToArray();
        return RunAsync(owner, DefaultFlags, (operation, _) => QueueItems(sources, items => operation.MoveItems(items, RequireItem(destination))), parents);
    }

    public Task<FileOperationResult> MoveBackAsync(IReadOnlyList<(string Current, string OriginalPath)> moves, nint owner)
    {
        var parents = moves.SelectMany(move => new[] { PathText.GetParent(move.Current), PathText.GetParent(move.OriginalPath) }).OfType<string>().ToArray();
        return RunAsync(owner, DefaultFlags, (operation, sink) =>
        {
            foreach (var (current, original) in moves)
            {
                var item = RequireItem(current);
                var destination = RequireItem(PathText.GetParent(original) ?? original);
                Check(operation.MoveItem(item, destination, Path.GetFileName(original), sink));
            }
        }, parents);
    }

    public static nint MarshalDataObject(nint dataObject)
    {
        var hr = NativeMethods.CoMarshalInterThreadInterfaceInStream(ShellGuids.DataObjectInterface, dataObject, out var stream);
        return hr >= 0 ? stream : 0;
    }

    public static nint MarshalClipboardDataObject()
    {
        if (NativeMethods.OleGetClipboard(out var dataObject) < 0 || dataObject == 0)
        {
            return 0;
        }

        try
        {
            return MarshalDataObject(dataObject);
        }
        finally
        {
            Marshal.Release(dataObject);
        }
    }

    public Task<FileOperationResult> CopyFromDataObjectAsync(nint marshaledDataObject, string destination, bool move, nint owner)
    {
        return RunAsync(owner, DefaultFlags, (operation, _) =>
        {
            Check(NativeMethods.CoGetInterfaceAndReleaseStream(marshaledDataObject, ShellGuids.DataObjectInterface, out var dataObject));
            try
            {
                var target = RequireItem(destination);
                Check(move ? operation.MoveItems(dataObject, target) : operation.CopyItems(dataObject, target));
            }
            finally
            {
                Marshal.Release(dataObject);
            }
        }, destination);
    }

    public Task<FileOperationResult> RenameAsync(string path, string newName, nint owner)
    {
        return RunAsync(owner, DefaultFlags, (operation, sink) => Check(operation.RenameItem(RequireItem(path), newName, sink)), PathText.GetParent(path) ?? path);
    }

    public Task<FileOperationResult> RecycleAsync(IReadOnlyList<string> paths, nint owner)
    {
        const uint flags = FofAllowUndo | FofNoConfirmation | FofWantNukeWarning | FofxRecycleOnDelete | FofxShowElevationPrompt | FofxAddUndoRecord;
        return RunAsync(owner, flags, (operation, _) => QueueItems(paths, operation.DeleteItems), Parents(paths));
    }

    public Task<FileOperationResult> DeletePermanentlyAsync(IReadOnlyList<string> paths, nint owner)
    {
        const uint flags = FofNoConfirmation | FofxShowElevationPrompt;
        return RunAsync(owner, flags, (operation, _) => QueueItems(paths, operation.DeleteItems), Parents(paths));
    }

    public Task<FileOperationResult> CreateAsync(string folder, string name, bool isDirectory, string? template, nint owner)
    {
        var attributes = isDirectory ? NativeMethods.FileAttributeDirectory : NativeMethods.FileAttributeNormal;
        return RunAsync(owner, DefaultFlags | FofRenameOnCollision, (operation, sink) =>
            Check(operation.NewItem(RequireItem(folder), attributes, name, template, sink)), folder);
    }

    public Task<FileOperationResult> CopyEnumerationAsync(string shellFolder, string destination, nint owner)
    {
        return RunAsync(owner, DefaultFlags, (operation, _) =>
        {
            var source = RequireItem(shellFolder);
            try
            {
                Check(source.BindToHandler(0, ShellGuids.BindHandlerEnumItems, typeof(IEnumShellItems).GUID, out var enumerator));
                try
                {
                    Check(operation.CopyItems(enumerator, RequireItem(destination)));
                }
                finally
                {
                    Marshal.Release(enumerator);
                }
            }
            finally
            {
                ComHelpers.Release(source);
            }
        }, destination);
    }

    private Task<FileOperationResult> RunAsync(nint owner, uint flags, Action<IFileOperation, ProgressSink> configure, params string[] affectedDirectories)
    {
        var completion = new TaskCompletionSource<FileOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            IFileOperation? operation = null;
            var sink = new ProgressSink();
            try
            {
                operation = ComHelpers.CreateInstance<IFileOperation>(ShellGuids.FileOperationClass);
                Check(operation.SetOperationFlags(flags));
                if (owner != 0)
                {
                    operation.SetOwnerWindow(owner);
                }

                Check(operation.Advise(sink, out var cookie));
                configure(operation, sink);
                var result = operation.PerformOperations();
                operation.GetAnyOperationsAborted(out var aborted);
                operation.Unadvise(cookie);
                completion.TrySetResult(new FileOperationResult(aborted != 0, sink.Records, result));
            }
            catch (Exception exception) when (exception is COMException or FileNotFoundException or UnauthorizedAccessException or ArgumentException)
            {
                AppLog.Warn("Operación de archivos fallida", exception);
                completion.TrySetResult(new FileOperationResult(true, sink.Records, exception.HResult));
            }
            finally
            {
                ComHelpers.Release(operation);
            }
        })
        {
            IsBackground = true,
            Name = "FileOperation"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        return NotifyWhenDone(completion.Task, affectedDirectories);
    }

    private async Task<FileOperationResult> NotifyWhenDone(Task<FileOperationResult> task, IReadOnlyList<string> directories)
    {
        var result = await task.ConfigureAwait(true);
        DirectoriesChanged?.Invoke(this, directories);
        return result;
    }

    private static void QueueItems(IReadOnlyList<string> paths, Func<nint, int> queue)
    {
        var array = ComHelpers.CreateItemArray(paths) ?? throw new FileNotFoundException(paths.FirstOrDefault());
        var unknown = ComHelpers.GetUnknown(array);
        try
        {
            Check(queue(unknown));
        }
        finally
        {
            Marshal.Release(unknown);
            ComHelpers.Release(array);
        }
    }

    private static IShellItem RequireItem(string path)
    {
        return ComHelpers.CreateItem(path) ?? throw new FileNotFoundException(path);
    }

    private static bool SharesParent(IReadOnlyList<string> sources, string destination)
    {
        return sources.Any(source => string.Equals(PathText.GetParent(source), PathText.Normalize(destination), StringComparison.OrdinalIgnoreCase));
    }

    private static string[] Parents(IReadOnlyList<string> paths)
    {
        return paths.Select(PathText.GetParent).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static void Check(int hresult)
    {
        if (hresult < 0)
        {
            Marshal.ThrowExceptionForHR(hresult);
        }
    }
}
