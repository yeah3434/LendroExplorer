using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using LendroExplorer.Services;

namespace LendroExplorer.FileOps;

public sealed record ClipboardFiles(IReadOnlyList<string> Paths, bool IsCut);

public sealed class ClipboardService
{
    public const string PreferredDropEffect = "Preferred DropEffect";
    private const string ShellIdListArray = "Shell IDList Array";
    private const string FileGroupDescriptor = "FileGroupDescriptorW";
    private const int DropEffectCopy = 1;
    private const int DropEffectMove = 2;
    private const int DropEffectLink = 4;
    private const int Attempts = 5;

    private uint _pasteSequence;
    private bool _canPaste;

    public event EventHandler? CutChanged;

    public IReadOnlyCollection<string> CutPaths { get; private set; } = [];

    public void SetFiles(IReadOnlyList<string> paths, bool cut)
    {
        if (paths.Count == 0)
        {
            return;
        }

        var data = CreateDataObject(paths, cut ? DropEffectMove : DropEffectCopy | DropEffectLink);
        if (Retry(() => Clipboard.SetDataObject(data, true)))
        {
            CutPaths = cut ? paths.ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
            CutChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetText(string text)
    {
        Retry(() => Clipboard.SetText(text));
    }

    public static DataObject CreateDataObject(IReadOnlyList<string> paths, int dropEffect)
    {
        var data = new DataObject();
        var collection = new StringCollection();
        collection.AddRange([.. paths]);
        data.SetFileDropList(collection);
        data.SetData(PreferredDropEffect, new MemoryStream(BitConverter.GetBytes(dropEffect)));
        return data;
    }

    public bool CanPaste()
    {
        var sequence = Shell.Interop.NativeMethods.GetClipboardSequenceNumber();
        if (sequence != 0 && sequence == _pasteSequence)
        {
            return _canPaste;
        }

        var result = false;
        Retry(() => result = Clipboard.ContainsFileDropList() || Clipboard.ContainsData(ShellIdListArray) || Clipboard.ContainsData(FileGroupDescriptor));
        _pasteSequence = sequence;
        _canPaste = result;
        return result;
    }

    public ClipboardFiles? GetFiles()
    {
        ClipboardFiles? files = null;
        Retry(() =>
        {
            if (!Clipboard.ContainsFileDropList())
            {
                return;
            }

            var list = Clipboard.GetFileDropList().Cast<string>().ToList();
            var effect = Clipboard.GetData(PreferredDropEffect) is MemoryStream stream ? ReadEffect(stream) : DropEffectCopy;
            files = new ClipboardFiles(list, (effect & DropEffectMove) != 0 && (effect & DropEffectCopy) == 0);
        });
        return files;
    }

    public bool HasVirtualContent()
    {
        var result = false;
        Retry(() => result = !Clipboard.ContainsFileDropList() && (Clipboard.ContainsData(ShellIdListArray) || Clipboard.ContainsData(FileGroupDescriptor)));
        return result;
    }

    public void ClearAfterMove()
    {
        Retry(Clipboard.Clear);
        CutPaths = [];
        CutChanged?.Invoke(this, EventArgs.Empty);
    }

    public static int ReadEffect(Stream stream)
    {
        Span<byte> buffer = stackalloc byte[4];
        stream.Position = 0;
        return stream.Read(buffer) == 4 ? BitConverter.ToInt32(buffer) : DropEffectCopy;
    }

    private static bool Retry(Action action)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            try
            {
                action();
                return true;
            }
            catch (COMException exception)
            {
                if (attempt == Attempts - 1)
                {
                    AppLog.Warn("El portapapeles está ocupado", exception);
                }

                Thread.Sleep(20 * (attempt + 1));
            }
            catch (ExternalException exception)
            {
                AppLog.Warn("Error de portapapeles", exception);
                return false;
            }
        }

        return false;
    }
}
