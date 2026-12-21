using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using LendroExplorer.Services;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Shell;

public static class ShellLauncher
{
    public static bool Open(string path, nint owner, string? verb = null, string? workingDirectory = null)
    {
        var info = new ShellExecuteInfo
        {
            Size = Marshal.SizeOf<ShellExecuteInfo>(),
            Mask = NativeMethods.SeeMaskUnicode | NativeMethods.SeeMaskInvokeIdList,
            Window = owner,
            Show = NativeMethods.SwShowNormal
        };

        var file = Marshal.StringToHGlobalUni(path);
        var verbPointer = verb is null ? 0 : Marshal.StringToHGlobalUni(verb);
        var directory = Marshal.StringToHGlobalUni(workingDirectory ?? Path.GetDirectoryName(path) ?? string.Empty);
        nint idList = 0;
        try
        {
            if (path.StartsWith("::", StringComparison.Ordinal) && NativeMethods.SHParseDisplayName(path, 0, out idList, 0, out _) >= 0)
            {
                info.IdList = idList;
            }
            else
            {
                info.File = file;
                info.Mask &= ~NativeMethods.SeeMaskInvokeIdList;
            }

            info.Verb = verbPointer;
            info.Directory = directory;
            var success = NativeMethods.ShellExecuteEx(ref info);
            if (!success)
            {
                var error = Marshal.GetLastPInvokeError();
                if (error != 1223)
                {
                    AppLog.Warn($"ShellExecuteEx falló ({error}) para {path}");
                }
            }

            return success;
        }
        finally
        {
            Marshal.FreeHGlobal(file);
            if (verbPointer != 0)
            {
                Marshal.FreeHGlobal(verbPointer);
            }

            Marshal.FreeHGlobal(directory);
            if (idList != 0)
            {
                NativeMethods.ILFree(idList);
            }
        }
    }

    public static bool RunAsAdministrator(string path, nint owner) => Open(path, owner, "runas");

    public static void OpenWith(string path, nint owner)
    {
        var file = Marshal.StringToHGlobalUni(path);
        try
        {
            var info = new OpenAsInfo
            {
                File = file,
                Flags = NativeMethods.OaifAllowRegistration | NativeMethods.OaifRegisterExt | NativeMethods.OaifExec
            };
            NativeMethods.SHOpenWithDialog(owner, ref info);
        }
        finally
        {
            Marshal.FreeHGlobal(file);
        }
    }

    public static void ShowProperties(IReadOnlyList<string> paths, nint owner)
    {
        if (paths.Count == 0)
        {
            return;
        }

        if (paths.Count == 1)
        {
            NativeMethods.SHObjectProperties(owner, NativeMethods.ShopFilePath, paths[0], null);
            return;
        }

        var array = ComHelpers.CreateItemArray(paths);
        if (array is null)
        {
            return;
        }

        try
        {
            if (array.BindToHandler(0, ShellGuids.BindHandlerDataObject, ShellGuids.DataObjectInterface, out var dataObject) >= 0 && dataObject != 0)
            {
                try
                {
                    NativeMethods.SHMultiFileProperties(dataObject, 0);
                }
                finally
                {
                    Marshal.Release(dataObject);
                }
            }
        }
        finally
        {
            ComHelpers.Release(array);
        }
    }

    public static bool OpenTerminal(string directory)
    {
        var terminal = FindOnPath("wt.exe");
        try
        {
            var start = terminal is not null
                ? new ProcessStartInfo(terminal) { ArgumentList = { "-d", directory }, UseShellExecute = false, WorkingDirectory = directory }
                : new ProcessStartInfo(FindOnPath("pwsh.exe") ?? "powershell.exe") { ArgumentList = { "-NoExit" }, UseShellExecute = true, WorkingDirectory = directory };
            Process.Start(start)?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            AppLog.Warn("No se pudo abrir la terminal", exception);
            return false;
        }
    }

    public static void StartProcess(string executable, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            Process.Start(start)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            AppLog.Warn($"No se pudo iniciar {executable}", exception);
        }
    }

    private static string? FindOnPath(string executable)
    {
        var windowsApps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", executable);
        if (File.Exists(windowsApps))
        {
            return windowsApps;
        }

        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim(), executable);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
            }
        }

        return null;
    }
}
