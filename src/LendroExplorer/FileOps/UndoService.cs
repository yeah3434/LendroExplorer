using System.IO;
using LendroExplorer.Core.Paths;

namespace LendroExplorer.FileOps;

public enum UndoKind
{
    Rename,
    Move,
    Copy,
    Create
}

public sealed record UndoEntry(UndoKind Kind, IReadOnlyList<(string Before, string After)> Changes);

public sealed class UndoService
{
    private const int Capacity = 100;
    private readonly FileOperationService _operations;
    private readonly LinkedList<UndoEntry> _entries = new();
    private readonly Lock _gate = new();

    public UndoService(FileOperationService operations)
    {
        _operations = operations;
    }

    public event EventHandler? Changed;

    public bool CanUndo
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count > 0;
            }
        }
    }

    public UndoKind? PeekKind
    {
        get
        {
            lock (_gate)
            {
                return _entries.First?.Value.Kind;
            }
        }
    }

    public void RecordRename(string before, string after)
    {
        if (!string.Equals(before, after, StringComparison.Ordinal))
        {
            Push(new UndoEntry(UndoKind.Rename, [(before, after)]));
        }
    }

    public void RecordMove(FileOperationResult result)
    {
        var changes = result.Records
            .Where(record => record.Kind == OperationKind.Move && record.Succeeded && record.SourcePath is not null && record.CreatedPath is not null)
            .Select(record => (record.SourcePath!, record.CreatedPath!))
            .ToList();
        if (changes.Count > 0)
        {
            Push(new UndoEntry(UndoKind.Move, changes));
        }
    }

    public void RecordCopy(FileOperationResult result)
    {
        var created = result.Records
            .Where(record => record.Kind == OperationKind.Copy && record.Succeeded && record.CreatedPath is not null)
            .Select(record => (record.SourcePath ?? string.Empty, record.CreatedPath!))
            .ToList();
        if (created.Count > 0)
        {
            Push(new UndoEntry(UndoKind.Copy, created));
        }
    }

    public void RecordCreate(string createdPath)
    {
        Push(new UndoEntry(UndoKind.Create, [(string.Empty, createdPath)]));
    }

    public async Task<UndoEntry?> UndoAsync(nint owner)
    {
        UndoEntry? entry;
        lock (_gate)
        {
            entry = _entries.First?.Value;
            if (entry is not null)
            {
                _entries.RemoveFirst();
            }
        }

        if (entry is null)
        {
            return null;
        }

        Changed?.Invoke(this, EventArgs.Empty);

        switch (entry.Kind)
        {
            case UndoKind.Rename:
                var (before, after) = entry.Changes[0];
                if (Exists(after))
                {
                    await _operations.RenameAsync(after, PathText.GetName(before), owner).ConfigureAwait(true);
                }

                break;
            case UndoKind.Move:
                var moves = entry.Changes.Where(change => Exists(change.After)).Select(change => (change.After, change.Before)).ToList();
                if (moves.Count > 0)
                {
                    await _operations.MoveBackAsync(moves, owner).ConfigureAwait(true);
                }

                break;
            case UndoKind.Copy:
            case UndoKind.Create:
                var created = entry.Changes.Select(change => change.After).Where(Exists).ToList();
                if (created.Count > 0)
                {
                    await _operations.RecycleAsync(created, owner).ConfigureAwait(true);
                }

                break;
        }

        return entry;
    }

    private void Push(UndoEntry entry)
    {
        lock (_gate)
        {
            _entries.AddFirst(entry);
            while (_entries.Count > Capacity)
            {
                _entries.RemoveLast();
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static bool Exists(string path)
    {
        return File.Exists(path) || Directory.Exists(path);
    }
}
