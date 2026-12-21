using System.Runtime.InteropServices.Marshalling;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.FileOps;

public enum OperationKind
{
    Copy,
    Move,
    Rename,
    Delete,
    Create
}

public sealed record OperationRecord(OperationKind Kind, string? SourcePath, string? CreatedPath, int Result)
{
    public bool Succeeded => Result >= 0;
}

[GeneratedComClass]
public sealed partial class ProgressSink : IFileOperationProgressSink
{
    private readonly Lock _gate = new();
    private readonly List<OperationRecord> _records = [];

    public IReadOnlyList<OperationRecord> Records
    {
        get
        {
            lock (_gate)
            {
                return _records.ToList();
            }
        }
    }

    public int StartOperations() => NativeMethods.SOk;

    public int FinishOperations(int result) => NativeMethods.SOk;

    public int PreRenameItem(uint flags, IShellItem? item, string? newName) => NativeMethods.SOk;

    public int PostRenameItem(uint flags, IShellItem? item, string? newName, int result, IShellItem? created)
    {
        Record(OperationKind.Rename, item, created, result);
        return NativeMethods.SOk;
    }

    public int PreMoveItem(uint flags, IShellItem? item, IShellItem? destination, string? newName) => NativeMethods.SOk;

    public int PostMoveItem(uint flags, IShellItem? item, IShellItem? destination, string? newName, int result, IShellItem? created)
    {
        Record(OperationKind.Move, item, created, result);
        return NativeMethods.SOk;
    }

    public int PreCopyItem(uint flags, IShellItem? item, IShellItem? destination, string? newName) => NativeMethods.SOk;

    public int PostCopyItem(uint flags, IShellItem? item, IShellItem? destination, string? newName, int result, IShellItem? created)
    {
        Record(OperationKind.Copy, item, created, result);
        return NativeMethods.SOk;
    }

    public int PreDeleteItem(uint flags, IShellItem? item) => NativeMethods.SOk;

    public int PostDeleteItem(uint flags, IShellItem? item, int result, IShellItem? created)
    {
        Record(OperationKind.Delete, item, null, result);
        return NativeMethods.SOk;
    }

    public int PreNewItem(uint flags, IShellItem? destination, string? newName) => NativeMethods.SOk;

    public int PostNewItem(uint flags, IShellItem? destination, string? newName, string? templateName, uint attributes, int result, IShellItem? created)
    {
        Record(OperationKind.Create, null, created, result);
        return NativeMethods.SOk;
    }

    public int UpdateProgress(uint workTotal, uint workSoFar) => NativeMethods.SOk;

    public int ResetTimer() => NativeMethods.SOk;

    public int PauseTimer() => NativeMethods.SOk;

    public int ResumeTimer() => NativeMethods.SOk;

    private void Record(OperationKind kind, IShellItem? source, IShellItem? created, int result)
    {
        var sourcePath = source is null ? null : ComHelpers.GetDisplayName(source, ShellItemDisplayName.FileSystemPath);
        var createdPath = created is null ? null : ComHelpers.GetDisplayName(created, ShellItemDisplayName.FileSystemPath);
        lock (_gate)
        {
            _records.Add(new OperationRecord(kind, sourcePath, createdPath, result));
        }
    }
}
