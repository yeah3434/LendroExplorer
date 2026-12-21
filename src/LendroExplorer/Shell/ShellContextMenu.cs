using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using LendroExplorer.Services;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Shell;

public static class ShellContextMenu
{
    private const uint FirstCommand = 1;
    private const uint LastCommand = 0x7FFF;
    private const uint CmfNormal = 0x0;
    private const uint CmfExplore = 0x4;
    private const uint CmfCanRename = 0x10;
    private const uint CmfExtendedVerbs = 0x100;
    private const uint GcsVerbW = 0x4;
    private const uint CmicMaskUnicode = 0x4000;
    private const uint CmicMaskPtInvoke = 0x20000000;
    private const uint CmicMaskShiftDown = 0x10000000;
    private const uint CmicMaskControlDown = 0x40000000;
    private const int WmInitMenuPopup = 0x117;
    private const int WmDrawItem = 0x2B;
    private const int WmMeasureItem = 0x2C;
    private const int WmMenuChar = 0x120;

    public static void ShowForItems(Window owner, IReadOnlyList<string> paths, Point screenPoint, bool extended, Func<string, bool> interceptVerb)
    {
        var array = ComHelpers.CreateItemArray(paths);
        if (array is null)
        {
            return;
        }

        try
        {
            if (array.BindToHandler(0, ShellGuids.BindHandlerUiObject, typeof(IContextMenu).GUID, out var pointer) < 0 || pointer == 0)
            {
                return;
            }

            var menu = ComHelpers.Wrap<IContextMenu>(pointer);
            Show(owner, menu, screenPoint, extended, null, interceptVerb);
        }
        finally
        {
            ComHelpers.Release(array);
        }
    }

    public static void ShowForBackground(Window owner, string folderPath, Point screenPoint, bool extended, Func<string, bool> interceptVerb)
    {
        var folder = ComHelpers.CreateItem(folderPath);
        if (folder is null)
        {
            return;
        }

        try
        {
            if (folder.BindToHandler(0, ShellGuids.BindHandlerShellFolder, typeof(IShellFolder).GUID, out var folderPointer) < 0 || folderPointer == 0)
            {
                return;
            }

            var shellFolder = ComHelpers.Wrap<IShellFolder>(folderPointer);
            try
            {
                var handle = new WindowInteropHelper(owner).Handle;
                if (shellFolder.CreateViewObject(handle, typeof(IContextMenu).GUID, out var menuPointer) < 0 || menuPointer == 0)
                {
                    return;
                }

                var menu = ComHelpers.Wrap<IContextMenu>(menuPointer);
                Show(owner, menu, screenPoint, extended, folderPath, interceptVerb);
            }
            finally
            {
                ComHelpers.Release(shellFolder);
            }
        }
        finally
        {
            ComHelpers.Release(folder);
        }
    }

    private static void Show(Window owner, IContextMenu menu, Point screenPoint, bool extended, string? directory, Func<string, bool> interceptVerb)
    {
        var handle = new WindowInteropHelper(owner).Handle;
        var source = HwndSource.FromHwnd(handle);
        var popup = NativeMethods.CreatePopupMenu();
        HwndSourceHook? hook = null;

        try
        {
            var flags = CmfNormal | CmfExplore | CmfCanRename | (extended ? CmfExtendedVerbs : 0);
            if (menu.QueryContextMenu(popup, 0, FirstCommand, LastCommand, flags) < 0)
            {
                return;
            }

            var menu2 = menu as IContextMenu2;
            var menu3 = menu as IContextMenu3;
            hook = (nint hwnd, int message, nint wParam, nint lParam, ref bool handled) =>
            {
                if (message is not (WmInitMenuPopup or WmDrawItem or WmMeasureItem or WmMenuChar))
                {
                    return 0;
                }

                try
                {
                    if (menu3 is not null && menu3.HandleMenuMsg2((uint)message, wParam, lParam, out var result) >= 0)
                    {
                        handled = true;
                        return result;
                    }

                    if (menu2 is not null && menu2.HandleMenuMsg((uint)message, wParam, lParam) >= 0)
                    {
                        handled = true;
                    }
                }
                catch (COMException)
                {
                }

                return 0;
            };
            source?.AddHook(hook);

            var command = NativeMethods.TrackPopupMenuEx(popup, NativeMethods.TpmReturnCmd | NativeMethods.TpmRightButton, (int)screenPoint.X, (int)screenPoint.Y, handle, 0);
            if (command <= 0)
            {
                return;
            }

            var offset = (uint)command - FirstCommand;
            var verb = GetVerb(menu, offset);
            if (verb is not null && interceptVerb(verb))
            {
                return;
            }

            Invoke(menu, offset, handle, screenPoint, directory);
        }
        catch (COMException exception)
        {
            AppLog.Warn("Error en el menú contextual del shell", exception);
        }
        finally
        {
            if (hook is not null)
            {
                source?.RemoveHook(hook);
            }

            NativeMethods.DestroyMenu(popup);
            ComHelpers.Release(menu);
        }
    }

    private static unsafe string? GetVerb(IContextMenu menu, uint offset)
    {
        const int capacity = 256;
        var buffer = stackalloc char[capacity];
        buffer[0] = '\0';
        if (menu.GetCommandString(offset, GcsVerbW, 0, (nint)buffer, capacity) < 0)
        {
            return null;
        }

        var verb = new string(buffer);
        return verb.Length == 0 ? null : verb;
    }

    private static unsafe void Invoke(IContextMenu menu, uint offset, nint window, Point screenPoint, string? directory)
    {
        var directoryPointer = directory is null ? 0 : Marshal.StringToHGlobalUni(directory);
        try
        {
            var mask = CmicMaskUnicode | CmicMaskPtInvoke;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                mask |= CmicMaskControlDown;
            }

            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                mask |= CmicMaskShiftDown;
            }

            var info = new InvokeCommandInfoEx
            {
                Size = sizeof(InvokeCommandInfoEx),
                Mask = mask,
                Window = window,
                Verb = (nint)offset,
                VerbW = (nint)offset,
                Show = NativeMethods.SwShowNormal,
                DirectoryW = directoryPointer,
                InvokePoint = new NativePoint { X = (int)screenPoint.X, Y = (int)screenPoint.Y }
            };

            var hresult = menu.InvokeCommand((nint)(&info));
            if (hresult < 0 && hresult != unchecked((int)0x800704C7))
            {
                AppLog.Warn($"InvokeCommand devolvió 0x{hresult:X8}");
            }
        }
        finally
        {
            if (directoryPointer != 0)
            {
                Marshal.FreeHGlobal(directoryPointer);
            }
        }
    }
}
