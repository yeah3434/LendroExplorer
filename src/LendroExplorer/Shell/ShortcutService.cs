using System.IO;
using System.Runtime.InteropServices;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Shell;

public sealed record ShortcutDefinition(
    string ShortcutPath,
    string TargetPath,
    string Arguments,
    string WorkingDirectory,
    string Description,
    string IconPath,
    ushort Hotkey);

public static class ShortcutService
{
    private const uint StgmRead = 0x0;
    private const int MaxPath = 1024;

    public static void Create(ShortcutDefinition definition)
    {
        var link = ComHelpers.CreateInstance<IShellLinkW>(ShellGuids.ShellLinkClass);
        try
        {
            Check(link.SetPath(definition.TargetPath));
            Check(link.SetArguments(definition.Arguments));
            Check(link.SetWorkingDirectory(definition.WorkingDirectory));
            Check(link.SetDescription(definition.Description));
            Check(link.SetIconLocation(definition.IconPath, 0));
            Check(link.SetHotkey(definition.Hotkey));

            var directory = Path.GetDirectoryName(definition.ShortcutPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var persist = (IPersistFile)link;
            Check(persist.Save(definition.ShortcutPath, true));
        }
        finally
        {
            ComHelpers.Release(link);
        }
    }

    public static unsafe string? ReadTarget(string shortcutPath)
    {
        IShellLinkW? link = null;
        try
        {
            link = ComHelpers.CreateInstance<IShellLinkW>(ShellGuids.ShellLinkClass);
            var persist = (IPersistFile)link;
            if (persist.Load(shortcutPath, StgmRead) < 0)
            {
                return null;
            }

            var buffer = stackalloc char[MaxPath];
            buffer[0] = '\0';
            if (link.GetPath(buffer, MaxPath, 0, 0) < 0)
            {
                return null;
            }

            var target = new string(buffer);
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch (COMException)
        {
            return null;
        }
        catch (InvalidCastException)
        {
            return null;
        }
        finally
        {
            ComHelpers.Release(link);
        }
    }

    public static ushort MakeHotkey(char key, bool control, bool alt, bool shift)
    {
        const int hotkeyShift = 0x01;
        const int hotkeyControl = 0x02;
        const int hotkeyAlt = 0x04;
        var modifiers = (control ? hotkeyControl : 0) | (alt ? hotkeyAlt : 0) | (shift ? hotkeyShift : 0);
        return (ushort)((modifiers << 8) | char.ToUpperInvariant(key));
    }

    private static void Check(int hresult)
    {
        Marshal.ThrowExceptionForHR(hresult);
    }
}
