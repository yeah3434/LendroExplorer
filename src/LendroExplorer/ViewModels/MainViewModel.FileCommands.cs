using System.Globalization;
using System.IO;
using LendroExplorer.Core.Formatting;
using LendroExplorer.Core.Paths;
using LendroExplorer.FileOps;
using LendroExplorer.Localization;
using LendroExplorer.Services;
using LendroExplorer.Shell;

namespace LendroExplorer.ViewModels;

public sealed partial class MainViewModel
{
    private static readonly HashSet<string> ElevatableExtensions = new(StringComparer.OrdinalIgnoreCase) { "exe", "bat", "cmd", "msi", "ps1", "com", "lnk", "msc", "reg", "vbs" };

    public async Task OpenItemAsync(FileItem item, bool newTab)
    {
        if (SelectedTab is not { } tab)
        {
            return;
        }

        var location = LocationForItem(item, tab.Current);
        if (location is not null)
        {
            await NavigateAsync(location, newTab).ConfigureAwait(true);
            return;
        }

        if (newTab)
        {
            return;
        }

        await OpenFileAsync(item, tab).ConfigureAwait(true);
    }

    public static Location? LocationForItem(FileItem item, Location current)
    {
        if (current.Kind == LocationKind.Zip)
        {
            return item.IsContainer && item.ParsingName is { } inner ? Location.Zip(current.Path, inner) : null;
        }

        return item.Kind switch
        {
            ItemKind.Drive or ItemKind.Folder => Location.FileSystem(item.Path),
            ItemKind.File when item.IsArchive => Location.Zip(item.Path, string.Empty),
            ItemKind.Virtual when item.IsContainer => Directory.Exists(item.Path) ? Location.FileSystem(item.Path) : Location.Shell(item.ParsingName ?? item.Path),
            _ => null
        };
    }

    public async Task CommitRenameAsync(FileItem item, string newName)
    {
        item.IsRenaming = false;
        newName = newName.Trim();
        if (newName.Length == 0 || string.Equals(newName, item.Name, StringComparison.Ordinal))
        {
            return;
        }

        if (PathText.HasInvalidNameCharacters(newName))
        {
            ShowToast(Loc.Get("Rename_InvalidChars"), error: true);
            return;
        }

        var result = await _services.Operations.RenameAsync(item.Path, newName, Owner).ConfigureAwait(true);
        if (!result.Succeeded)
        {
            if (!result.Aborted)
            {
                ShowToast(Loc.Format("Error_OperationFailed", HResultText(result.Result)), error: true);
            }

            return;
        }

        var newPath = result.CreatedPaths.FirstOrDefault() ?? PathText.Combine(ParentOf(item.Path), newName);
        _services.Undo.RecordRename(item.Path, newPath);
        if (item.IsFolder)
        {
            _services.Pins.Replace(item.Path, newPath);
        }

        SelectedTab?.ApplyItemRename(item.Path, newPath);
    }

    public async Task DropAsync(IReadOnlyList<string> sources, string destination, bool move)
    {
        var filtered = sources
            .Where(source => !PathText.IsSameOrChild(source, destination) && (!move || !string.Equals(ParentOf(source), destination, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (filtered.Count == 0)
        {
            return;
        }

        var result = move
            ? await _services.Operations.MoveAsync(filtered, destination, Owner).ConfigureAwait(true)
            : await _services.Operations.CopyAsync(filtered, destination, Owner).ConfigureAwait(true);

        if (move)
        {
            _services.Undo.RecordMove(result);
        }
        else
        {
            _services.Undo.RecordCopy(result);
        }

        Reveal(result);
    }

    public async Task DropDataObjectAsync(nint marshaledDataObject, string destination, bool move)
    {
        var result = await _services.Operations.CopyFromDataObjectAsync(marshaledDataObject, destination, move, Owner).ConfigureAwait(true);
        _services.Undo.RecordCopy(result);
        Reveal(result);
    }

    public async Task PasteAsync(string? targetFolder = null)
    {
        var target = targetFolder ?? SelectedTab?.FileSystemFolder;
        if (target is null)
        {
            return;
        }

        var files = _services.Clipboard.GetFiles();
        if (files is { Paths.Count: > 0 })
        {
            if (files.IsCut)
            {
                var moved = await _services.Operations.MoveAsync(files.Paths, target, Owner).ConfigureAwait(true);
                if (moved.Succeeded)
                {
                    _services.Clipboard.ClearAfterMove();
                }

                _services.Undo.RecordMove(moved);
                Reveal(moved);
                return;
            }

            var copied = await _services.Operations.CopyAsync(files.Paths, target, Owner).ConfigureAwait(true);
            _services.Undo.RecordCopy(copied);
            Reveal(copied);
            return;
        }

        if (_services.Clipboard.HasVirtualContent())
        {
            var marshaled = FileOperationService.MarshalClipboardDataObject();
            if (marshaled != 0)
            {
                var result = await _services.Operations.CopyFromDataObjectAsync(marshaled, target, false, Owner).ConfigureAwait(true);
                _services.Undo.RecordCopy(result);
                Reveal(result);
                return;
            }
        }

        ShowToast(Loc.Get("Toast_NothingToPaste"));
    }

    private void RegisterFileCommands()
    {
        Register(new AppCommand("file.open", "Cmd_Open", "Enter", "IconOpen", _ => _ = OpenSelectionAsync(false), HasSelection));
        Register(new AppCommand("file.opennewtab", "Cmd_OpenInNewTab", null, "IconNewTab", _ => _ = OpenSelectionAsync(true), _ => Selection().Any(item => LocationForItem(item, SelectedTab!.Current) is not null)));
        Register(new AppCommand("file.openwith", "Cmd_OpenWith", null, "IconOpen", _ => OpenWith(), _ => Selection() is [{ Kind: ItemKind.File }]));
        Register(new AppCommand("file.runas", "Cmd_RunAsAdmin", null, "IconShield", _ => RunAsAdministrator(), _ => Selection() is [{ Kind: ItemKind.File } item] && ElevatableExtensions.Contains(item.Extension)));
        Register(new AppCommand("file.copypath", "Cmd_CopyPath", "Ctrl+Shift+C", "IconLink", _ => CopyPath(), _ => SelectedTab is not null));
        Register(new AppCommand("file.terminal", "Cmd_OpenTerminal", null, "IconTerminal", _ => OpenTerminal(), _ => TerminalFolder() is not null));
        Register(new AppCommand("file.properties", "Cmd_Properties", "Alt+Enter", "IconInfo", _ => ShowProperties(), _ => Selection().Count > 0 || SelectedTab?.FileSystemFolder is not null));
        Register(new AppCommand("file.cut", "Cmd_Cut", "Ctrl+X", "IconCut", _ => CutCopy(true), _ => HasFileSystemSelection(null) && SelectedTab!.CanWriteHere));
        Register(new AppCommand("file.copy", "Cmd_Copy", "Ctrl+C", "IconCopy", _ => CutCopy(false), HasFileSystemSelection));
        Register(new AppCommand("file.paste", "Cmd_Paste", "Ctrl+V", "IconPaste", _ => _ = PasteAsync(), _ => CanWrite(null) && _services.Clipboard.CanPaste()));
        Register(new AppCommand("file.rename", "Cmd_Rename", "F2", "IconRename", _ => BeginRename(), _ => SelectedTab is { } tab && (tab.CanWriteHere || tab.Current.Kind is LocationKind.Search or LocationKind.Home or LocationKind.Gallery) && Selection() is [{ IsFileSystem: true, Kind: not ItemKind.Drive }]));
        Register(new AppCommand("file.delete", "Cmd_Delete", "Del", "IconDelete", _ => _ = DeleteAsync(false), _ => HasFileSystemSelection(null) && Selection().All(item => item.Kind != ItemKind.Drive)));
        Register(new AppCommand("file.deletepermanent", "Cmd_DeletePermanently", "Shift+Del", "IconDelete", _ => _ = DeleteAsync(true), _ => HasFileSystemSelection(null) && Selection().All(item => item.Kind != ItemKind.Drive)));
        Register(new AppCommand("file.newfolder", "Cmd_NewFolderFull", "Ctrl+Shift+N", "IconFolderPlus", _ => _ = NewFolderAsync(), CanWrite));
        Register(new AppCommand("file.newtext", "Cmd_NewTextFile", null, "IconFile", _ => _ = NewFileAsync(null), CanWrite));
        Register(new AppCommand("file.undo", "Cmd_Undo", "Ctrl+Z", "IconUndo", _ => _ = UndoAsync(), _ => _services.Undo.CanUndo));
        Register(new AppCommand("file.selectall", "Cmd_SelectAll", "Ctrl+A", "IconSelectAll", _ => Request(UiRequest.SelectAll), HasTab));
        Register(new AppCommand("file.selectnone", "Cmd_SelectNone", null, null, _ => Request(UiRequest.SelectNone), HasTab));
        Register(new AppCommand("file.invert", "Cmd_InvertSelection", null, null, _ => Request(UiRequest.InvertSelection), HasTab));
        Register(new AppCommand("file.pin", "Cmd_Pin", null, "IconPin", _ => PinTarget(true), _ => PinCandidate() is { } path && !_services.Pins.IsPinned(path)));
        Register(new AppCommand("file.unpin", "Cmd_Unpin", null, "IconPin", _ => PinTarget(false), _ => PinCandidate() is { } path && _services.Pins.IsPinned(path)));
        Register(new AppCommand("file.extract", "Cmd_ExtractAll", null, "IconExtract", _ => _ = ExtractAsync(), _ => ExtractCandidate() is not null));
        Register(new AppCommand("file.compress", "Cmd_CompressZip", null, "IconZip", _ => _ = CompressAsync(), _ => HasFileSystemSelection(null) && SelectedTab!.CanWriteHere));
        Register(new AppCommand("file.openlocation", "Cmd_OpenLocation", null, "IconFolder", _ => _ = OpenLocationAsync(), _ => Selection() is [{ IsFileSystem: true }] && SelectedTab?.Current.Kind is LocationKind.Search or LocationKind.Home or LocationKind.Gallery));
    }

    private IReadOnlyList<FileItem> Selection() => SelectedTab?.Selection ?? [];

    private async Task OpenSelectionAsync(bool newTab)
    {
        var selection = Selection();
        if (selection.Count == 0 || SelectedTab is not { } tab)
        {
            return;
        }

        if (selection.Count == 1)
        {
            await OpenItemAsync(selection[0], newTab).ConfigureAwait(true);
            return;
        }

        var navigated = false;
        foreach (var item in selection.Take(32))
        {
            var location = LocationForItem(item, tab.Current);
            if (location is not null)
            {
                await NavigateAsync(location, newTab || navigated).ConfigureAwait(true);
                navigated = true;
            }
            else if (!newTab)
            {
                await OpenFileAsync(item, tab).ConfigureAwait(true);
            }
        }
    }

    private async Task OpenFileAsync(FileItem item, TabViewModel tab)
    {
        if (tab.Current.Kind == LocationKind.Zip)
        {
            var extracted = await _services.Zip.ExtractEntryForOpenAsync(tab.Current.Path, item.ParsingName ?? item.Name, CancellationToken.None).ConfigureAwait(true);
            if (extracted is null || !ShellLauncher.Open(extracted, Owner))
            {
                ShowToast(Loc.Get("Error_ZipRead"), error: true);
            }

            return;
        }

        if (tab.Current.Kind == LocationKind.RecycleBin)
        {
            ShellLauncher.ShowProperties([item.ParsingName ?? item.Path], Owner);
            return;
        }

        if (item.Kind == ItemKind.Virtual)
        {
            ShellLauncher.Open(item.ParsingName ?? item.Path, Owner);
            return;
        }

        if (string.Equals(item.Extension, "lnk", StringComparison.OrdinalIgnoreCase))
        {
            var target = ShortcutService.ReadTarget(item.Path);
            if (target is not null && Directory.Exists(target))
            {
                await NavigateAsync(Location.FileSystem(target)).ConfigureAwait(true);
                return;
            }
        }

        if (!ShellLauncher.Open(item.Path, Owner, null, ParentOf(item.Path)))
        {
            var error = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
            if (error != 1223)
            {
                ShowToast(Loc.Format("Error_OpenFailed", item.DisplayName, new System.ComponentModel.Win32Exception(error).Message), error: true);
            }
        }
    }

    private void OpenWith()
    {
        if (Selection() is [{ } item])
        {
            ShellLauncher.OpenWith(item.Path, Owner);
        }
    }

    private void RunAsAdministrator()
    {
        if (Selection() is [{ } item])
        {
            ShellLauncher.RunAsAdministrator(item.Path, Owner);
        }
    }

    private void CopyPath()
    {
        var selection = Selection();
        var paths = selection.Count > 0
            ? selection.Select(item => item.IsFileSystem ? item.Path : item.ParsingName ?? item.Path)
            : SelectedTab?.FileSystemFolder is { } folder ? [folder] : [];
        var text = string.Join(Environment.NewLine, paths.Select(path => "\"" + path + "\""));
        if (text.Length == 0)
        {
            return;
        }

        _services.Clipboard.SetText(text);
        ShowToast(Loc.Get("Toast_PathCopied"));
    }

    private string? TerminalFolder()
    {
        if (Selection() is [{ IsFolder: true, IsFileSystem: true } folder])
        {
            return folder.Path;
        }

        return SelectedTab?.FileSystemFolder;
    }

    private void OpenTerminal()
    {
        if (TerminalFolder() is { } folder && !ShellLauncher.OpenTerminal(folder))
        {
            ShowToast(Loc.Get("Error_TerminalMissing"), error: true);
        }
    }

    private void ShowProperties()
    {
        var selection = Selection();
        if (selection.Count > 0)
        {
            ShellLauncher.ShowProperties(selection.Select(item => item.IsFileSystem ? item.Path : item.ParsingName ?? item.Path).ToList(), Owner);
            return;
        }

        if (SelectedTab?.FileSystemFolder is { } folder)
        {
            ShellLauncher.ShowProperties([folder], Owner);
        }
    }

    private void CutCopy(bool cut)
    {
        var paths = Selection().Where(item => item.IsFileSystem).Select(item => item.Path).ToList();
        if (paths.Count > 0)
        {
            _services.Clipboard.SetFiles(paths, cut);
        }
    }

    private void BeginRename()
    {
        if (Selection() is [{ } item])
        {
            item.IsRenaming = true;
            Request(UiRequest.BeginRename);
        }
    }

    private async Task DeleteAsync(bool permanent)
    {
        var selection = Selection().Where(item => item.IsFileSystem && item.Kind != ItemKind.Drive).ToList();
        if (selection.Count == 0)
        {
            return;
        }

        var paths = selection.Select(item => item.Path).ToList();
        if (permanent)
        {
            var size = await MeasureAsync(selection).ConfigureAwait(true);
            var message = selection.Count == 1
                ? Loc.Format("Dialog_DeleteOne", selection[0].DisplayName, size)
                : Loc.Format("Dialog_DeleteMany", selection.Count.ToString("N0", CultureInfo.CurrentCulture), size);
            var answer = _services.Dialogs.Show(Owner, new DialogRequest(Loc.Get("Dialog_DeleteTitle"), message, Loc.Get("Dialog_DeleteWarning"), Loc.Get("Dialog_DeleteButton"), DialogTone.Danger));
            if (!answer.Accepted)
            {
                return;
            }

            var deleted = await _services.Operations.DeletePermanentlyAsync(paths, Owner).ConfigureAwait(true);
            ReportFailure(deleted);
            return;
        }

        if (_services.Config.Current.Behavior.ConfirmDelete)
        {
            var message = selection.Count == 1
                ? Loc.Format("Dialog_RecycleOne", selection[0].DisplayName)
                : Loc.Format("Dialog_RecycleMany", selection.Count.ToString("N0", CultureInfo.CurrentCulture));
            var answer = _services.Dialogs.Show(Owner, new DialogRequest(Loc.Get("Dialog_RecycleTitle"), message, null, Loc.Get("Dialog_RecycleButton"), DialogTone.Normal, Loc.Get("Dialog_DontAskAgain")));
            if (!answer.Accepted)
            {
                return;
            }

            if (answer.Checked)
            {
                _services.Config.Update(config => config.Behavior.ConfirmDelete = false);
            }
        }

        var recycled = await _services.Operations.RecycleAsync(paths, Owner).ConfigureAwait(true);
        ReportFailure(recycled);
    }

    private static async Task<string> MeasureAsync(IReadOnlyList<FileItem> selection)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var complete = true;
        var total = await Task.Run(() =>
        {
            long bytes = 0;
            foreach (var item in selection)
            {
                if (item.Kind == ItemKind.File)
                {
                    bytes += item.Size;
                    continue;
                }

                var pending = new Stack<string>();
                pending.Push(item.Path);
                while (pending.Count > 0)
                {
                    if (cancellation.IsCancellationRequested)
                    {
                        complete = false;
                        return bytes;
                    }

                    var directory = pending.Pop();
                    foreach (var raw in FileSystemEnumerator.Enumerate(directory, CancellationToken.None))
                    {
                        if (raw.IsDirectory)
                        {
                            if (!raw.IsLinkLoopRisk)
                            {
                                pending.Push(PathText.Combine(directory, raw.Name));
                            }
                        }
                        else
                        {
                            bytes += raw.Size;
                        }
                    }
                }
            }

            return bytes;
        }).ConfigureAwait(true);

        var text = ByteSizeFormatter.Format(total, CultureInfo.CurrentCulture);
        return complete ? text : "≥ " + text;
    }

    private async Task NewFolderAsync()
    {
        if (SelectedTab is not { FileSystemFolder: { } folder } tab)
        {
            return;
        }

        var name = UniqueName(folder, Loc.Get("New_FolderName"));
        var result = await _services.Operations.CreateAsync(folder, name, true, null, Owner).ConfigureAwait(true);
        AfterCreate(tab, result);
    }

    public async Task NewFileAsync(ShellNewEntry? entry)
    {
        if (SelectedTab is not { FileSystemFolder: { } folder } tab)
        {
            return;
        }

        string name;
        string? template = null;
        if (entry is null)
        {
            name = UniqueName(folder, Loc.Get("New_TextFileName"));
        }
        else
        {
            name = UniqueName(folder, Loc.Get("Cmd_New") + " " + entry.FriendlyName + entry.Extension);
            template = ShellNewProvider.MaterializeTemplate(entry);
        }

        var result = await _services.Operations.CreateAsync(folder, name, false, template, Owner).ConfigureAwait(true);
        AfterCreate(tab, result);
    }

    private void AfterCreate(TabViewModel tab, FileOperationResult result)
    {
        if (!result.Succeeded)
        {
            ReportFailure(result);
            return;
        }

        var created = result.CreatedPaths.FirstOrDefault();
        if (created is null)
        {
            return;
        }

        _services.Undo.RecordCreate(created);
        tab.PendingRenamePath = created;
        tab.RequestSelect(created);
    }

    private static string UniqueName(string folder, string baseName)
    {
        var extension = Path.GetExtension(baseName);
        var stem = extension.Length > 0 ? baseName[..^extension.Length] : baseName;
        var candidate = baseName;
        for (var index = 2; index < 10000; index++)
        {
            var path = PathText.Combine(folder, candidate);
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                return candidate;
            }

            candidate = string.Create(CultureInfo.InvariantCulture, $"{stem} ({index}){extension}");
        }

        return candidate;
    }

    private async Task UndoAsync()
    {
        var entry = await _services.Undo.UndoAsync(Owner).ConfigureAwait(true);
        if (entry is null)
        {
            ShowToast(Loc.Get("Toast_NothingToUndo"));
            return;
        }

        var what = entry.Kind switch
        {
            FileOps.UndoKind.Rename => Loc.Get("Undo_Rename"),
            FileOps.UndoKind.Move => Loc.Get("Undo_Move"),
            FileOps.UndoKind.Copy => Loc.Get("Undo_Copy"),
            _ => Loc.Get("Undo_Create")
        };
        ShowToast(Loc.Format("Toast_Undone", what));
    }

    private string? PinCandidate()
    {
        if (Selection() is [{ IsFolder: true, IsFileSystem: true } folder])
        {
            return folder.Path;
        }

        return Selection().Count == 0 ? SelectedTab?.FileSystemFolder : null;
    }

    private void PinTarget(bool pin)
    {
        if (PinCandidate() is not { } path)
        {
            return;
        }

        if (pin)
        {
            _services.Pins.Pin(path);
            ShowToast(Loc.Get("Toast_Pinned"));
        }
        else
        {
            _services.Pins.Unpin(path);
            ShowToast(Loc.Get("Toast_Unpinned"));
        }
    }

    private string? ExtractCandidate()
    {
        if (Selection() is [{ IsArchive: true, IsFileSystem: true } archive])
        {
            return archive.Path;
        }

        return SelectedTab?.Current is { Kind: LocationKind.Zip } zip ? zip.Path : null;
    }

    private async Task ExtractAsync()
    {
        if (ExtractCandidate() is not { } archive)
        {
            return;
        }

        var destination = await _services.Zip.ExtractAllAsync(archive, Owner).ConfigureAwait(true);
        if (destination is not null && SelectedTab is { } tab && tab.Current.IsFileSystem)
        {
            tab.RequestSelect(destination);
        }
    }

    private async Task CompressAsync()
    {
        var paths = Selection().Where(item => item.IsFileSystem).Select(item => item.Path).ToList();
        if (paths.Count == 0)
        {
            return;
        }

        var archive = await _services.Zip.CompressAsync(paths, Owner).ConfigureAwait(true);
        if (archive is not null && SelectedTab is { } tab)
        {
            tab.PendingRenamePath = archive;
            tab.RequestSelect(archive);
        }
    }

    private async Task OpenLocationAsync()
    {
        if (Selection() is not [{ } item])
        {
            return;
        }

        var parent = PathText.GetParent(item.Path);
        if (parent is not null && SelectedTab is { } tab)
        {
            await tab.NavigateAsync(Location.FileSystem(parent), item.Path).ConfigureAwait(true);
        }
    }

    private void Reveal(FileOperationResult result)
    {
        ReportFailure(result);
        var created = result.CreatedPaths.ToList();
        if (created.Count > 0 && SelectedTab is { } tab)
        {
            tab.RequestSelect(created[0]);
        }
    }

    private void ReportFailure(FileOperationResult result)
    {
        if (!result.Succeeded && !result.Aborted && result.Result != unchecked((int)0x800704C7))
        {
            ShowToast(Loc.Format("Error_OperationFailed", HResultText(result.Result)), error: true);
        }
    }

    private static string HResultText(int hresult)
    {
        var exception = System.Runtime.InteropServices.Marshal.GetExceptionForHR(hresult);
        return exception?.Message ?? string.Create(CultureInfo.InvariantCulture, $"0x{hresult:X8}");
    }
}
