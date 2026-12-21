using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace LendroExplorer.Shell.Interop;

public static class ComHelpers
{
    private static readonly StrategyBasedComWrappers Wrappers = new();

    public static T Wrap<T>(nint pointer) where T : class
    {
        try
        {
            return (T)Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    public static T? TryWrap<T>(int hresult, nint pointer) where T : class
    {
        if (hresult < 0 || pointer == 0)
        {
            return null;
        }

        return Wrap<T>(pointer);
    }

    public static nint GetUnknown(object instance)
    {
        if (ComWrappers.TryGetComInstance(instance, out var unknown))
        {
            return unknown;
        }

        return Wrappers.GetOrCreateComInterfaceForObject(instance, CreateComInterfaceFlags.None);
    }

    public static void Release(object? instance)
    {
        if (instance is ComObject comObject)
        {
            comObject.FinalRelease();
        }
    }

    public static T CreateInstance<T>(Guid classId) where T : class
    {
        var hresult = NativeMethods.CoCreateInstance(classId, 0, NativeMethods.ClsctxInprocServer, typeof(T).GUID, out var pointer);
        Marshal.ThrowExceptionForHR(hresult);
        return Wrap<T>(pointer);
    }

    public static IShellItem? CreateItem(string parsingName)
    {
        var hresult = NativeMethods.SHCreateItemFromParsingName(parsingName, 0, typeof(IShellItem).GUID, out var pointer);
        return TryWrap<IShellItem>(hresult, pointer);
    }

    public static IShellItem? CreateKnownFolderItem(Guid folderId)
    {
        var hresult = NativeMethods.SHGetKnownFolderItem(folderId, 0, 0, typeof(IShellItem).GUID, out var pointer);
        return TryWrap<IShellItem>(hresult, pointer);
    }

    public static string? GetDisplayName(IShellItem item, ShellItemDisplayName kind)
    {
        return item.GetDisplayName(kind, out var pointer) >= 0 ? NativeMethods.TakeCoTaskString(pointer) : null;
    }

    public static uint GetAttributes(IShellItem item, uint mask)
    {
        return item.GetAttributes(mask, out var attributes) >= 0 ? attributes : 0;
    }

    public static IShellItemArray? CreateItemArray(IReadOnlyList<string> paths)
    {
        var idLists = new List<nint>(paths.Count);
        try
        {
            foreach (var path in paths)
            {
                if (NativeMethods.SHParseDisplayName(path, 0, out var idList, 0, out _) >= 0 && idList != 0)
                {
                    idLists.Add(idList);
                }
            }

            if (idLists.Count == 0)
            {
                return null;
            }

            var hresult = NativeMethods.SHCreateShellItemArrayFromIDLists((uint)idLists.Count, [.. idLists], out var pointer);
            return TryWrap<IShellItemArray>(hresult, pointer);
        }
        finally
        {
            foreach (var idList in idLists)
            {
                NativeMethods.ILFree(idList);
            }
        }
    }

    public static IEnumerable<IShellItem> EnumerateChildren(IShellItem folder, CancellationToken cancellationToken)
    {
        if (folder.BindToHandler(0, ShellGuids.BindHandlerEnumItems, typeof(IEnumShellItems).GUID, out var pointer) < 0 || pointer == 0)
        {
            yield break;
        }

        var enumerator = Wrap<IEnumShellItems>(pointer);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (enumerator.Next(1, out var child, out var fetched) != NativeMethods.SOk || fetched == 0 || child is null)
                {
                    yield break;
                }

                yield return child;
            }
        }
        finally
        {
            Release(enumerator);
        }
    }
}
