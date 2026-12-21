using System.IO;
using LendroExplorer.Core.Settings;
using LendroExplorer.Core.Setup;
using LendroExplorer.Localization;
using LendroExplorer.Services;
using LendroExplorer.Shell;
using LendroExplorer.Shell.Interop;
using Microsoft.Win32;

namespace LendroExplorer.Setup;

public static class IntegrationService
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RunValue = "LendroExplorer";
    public const string DirectoryVerbKey = @"Software\Classes\Directory\shell\LendroExplorer";
    public const string BackgroundVerbKey = @"Software\Classes\Directory\Background\shell\LendroExplorer";
    public const string DriveVerbKey = @"Software\Classes\Drive\shell\LendroExplorer";
    public const string DefaultVerbName = "LendroExplorer.Open";
    public const string DirectoryShellKey = @"Software\Classes\Directory\shell";
    public const string DriveShellKey = @"Software\Classes\Drive\shell";
    public const string WinECommandKey = @"Software\Classes\CLSID\{52205fd8-5dfb-447d-801a-d0b52f2e83e1}\shell\opennewwindow\command";
    private const string ClassesPrefix = @"Software\Classes\";
    private const string DelegateExecuteValue = "DelegateExecute";
    private const uint ShcneAssocChanged = 0x08000000;

    public static string StartMenuShortcutPath => Path.Combine(KnownFolders.GetPath(KnownFolders.Programs) ?? Path.Combine(AppPaths.RoamingAppData, @"Microsoft\Windows\Start Menu\Programs"), "LendroExplorer.lnk");

    public static string DesktopShortcutPath => Path.Combine(KnownFolders.GetPath(KnownFolders.Desktop) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "LendroExplorer.lnk");

    public static ushort HotkeyValue => ShortcutService.MakeHotkey('E', control: true, alt: true, shift: false);

    public static void Apply(IntegrationSettings settings, InstallManifest manifest)
    {
        var executable = manifest.ExecutablePath;
        ApplyShortcut(manifest, StartMenuShortcutPath, settings.StartMenuShortcut, executable, settings.GlobalHotkey);
        ApplyShortcut(manifest, DesktopShortcutPath, settings.DesktopShortcut, executable, false);
        var changed = ApplyContextMenu(manifest, settings.FolderContextMenu, executable);
        changed |= ApplyDefaultFileManager(manifest, settings.DefaultFileManager, executable);
        ApplyRunAtStartup(manifest, settings.StartWithWindows, executable);
        CleanupCreatedKeys(manifest);
        if (changed)
        {
            NotifyAssociationsChanged();
        }
    }

    public static void RemoveAll(InstallManifest manifest)
    {
        Apply(new IntegrationSettings { StartMenuShortcut = false, DesktopShortcut = false, FolderContextMenu = false, StartWithWindows = false, GlobalHotkey = false, DefaultFileManager = false }, manifest);
    }

    public static void NotifyAssociationsChanged()
    {
        NativeMethods.SHChangeNotify(ShcneAssocChanged, 0, 0, 0);
    }

    public static void RestoreRegistryValue(string keyPath, string valueName, string? previousValue)
    {
        if (previousValue is null)
        {
            using var existing = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
            existing?.DeleteValue(valueName, throwOnMissingValue: false);
            return;
        }

        using var key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
        key.SetValue(valueName, previousValue, RegistryValueKind.String);
    }

    public static void DeleteKeyIfEmpty(string keyPath)
    {
        if (!keyPath.StartsWith(ClassesPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
        {
            if (key is null || key.ValueCount > 0 || key.SubKeyCount > 0)
            {
                return;
            }
        }

        Registry.CurrentUser.DeleteSubKey(keyPath, throwOnMissingSubKey: false);
    }

    private static void ApplyShortcut(InstallManifest manifest, string path, bool enabled, string executable, bool hotkey)
    {
        try
        {
            if (enabled)
            {
                ShortcutService.Create(new ShortcutDefinition(
                    path,
                    executable,
                    string.Empty,
                    Path.GetDirectoryName(executable) ?? string.Empty,
                    Loc.Get("Integration_ShortcutDescription"),
                    executable,
                    hotkey ? HotkeyValue : (ushort)0));
                manifest.AddShortcut(path);
            }
            else
            {
                if (manifest.Shortcuts.Contains(path, StringComparer.OrdinalIgnoreCase) && File.Exists(path))
                {
                    File.Delete(path);
                }

                manifest.RemoveShortcut(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            AppLog.Warn("No se pudo actualizar el acceso directo " + path, exception);
        }
    }

    private static bool ApplyContextMenu(InstallManifest manifest, bool enabled, string executable)
    {
        var verbs = new (string Key, string Argument)[]
        {
            (DirectoryVerbKey, "%1"),
            (BackgroundVerbKey, "%V"),
            (DriveVerbKey, "%1")
        };

        var changed = false;
        foreach (var (keyPath, argument) in verbs)
        {
            try
            {
                if (enabled)
                {
                    using var key = CreateTrackedKey(manifest, keyPath);
                    key.SetValue(null, Loc.Get("Integration_OpenWith"), RegistryValueKind.String);
                    key.SetValue("Icon", "\"" + executable + "\",0", RegistryValueKind.String);
                    using var command = key.CreateSubKey("command", writable: true);
                    command.SetValue(null, "\"" + executable + "\" \"" + argument + "\"", RegistryValueKind.String);
                    manifest.AddRegistryKey(keyPath);
                    changed = true;
                }
                else if (manifest.RegistryKeys.Contains(keyPath, StringComparer.OrdinalIgnoreCase))
                {
                    Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
                    manifest.RemoveRegistryKey(keyPath);
                    changed = true;
                }
            }
            catch (Exception exception) when (exception is System.Security.SecurityException or IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("No se pudo actualizar el menú contextual de carpetas", exception);
            }
        }

        return changed;
    }

    private static bool ApplyDefaultFileManager(InstallManifest manifest, bool enabled, string executable)
    {
        var active = manifest.FindRegistryBackup(DirectoryShellKey, string.Empty) is not null ||
                     manifest.FindRegistryBackup(DriveShellKey, string.Empty) is not null ||
                     manifest.FindRegistryBackup(WinECommandKey, string.Empty) is not null;
        if (!enabled && !active)
        {
            return false;
        }

        try
        {
            if (enabled)
            {
                foreach (var shellKey in new[] { DirectoryShellKey, DriveShellKey })
                {
                    var verbKey = shellKey + "\\" + DefaultVerbName;
                    using (var verb = CreateTrackedKey(manifest, verbKey))
                    {
                        verb.SetValue("MUIVerb", Loc.Get("Integration_OpenDefault"), RegistryValueKind.String);
                        verb.SetValue("Icon", "\"" + executable + "\",0", RegistryValueKind.String);
                        using var command = verb.CreateSubKey("command", writable: true);
                        command.SetValue(null, "\"" + executable + "\" \"%1\"", RegistryValueKind.String);
                    }

                    manifest.AddRegistryKey(verbKey);
                    SetWithBackup(manifest, shellKey, string.Empty, DefaultVerbName, executable);
                }

                CreateTrackedKey(manifest, WinECommandKey).Dispose();
                var previousCommand = ReadString(WinECommandKey, string.Empty);
                SetWithBackup(manifest, WinECommandKey, string.Empty, "\"" + executable + "\"", executable);
                if (manifest.FindRegistryBackup(WinECommandKey, DelegateExecuteValue) is null)
                {
                    var previousDelegate = previousCommand is null || IsOwnValue(previousCommand, executable) ? null : ReadString(WinECommandKey, DelegateExecuteValue);
                    manifest.AddRegistryBackup(WinECommandKey, DelegateExecuteValue, previousDelegate);
                }

                using var winE = Registry.CurrentUser.CreateSubKey(WinECommandKey, writable: true);
                winE.SetValue(DelegateExecuteValue, string.Empty, RegistryValueKind.String);
            }
            else
            {
                foreach (var shellKey in new[] { DirectoryShellKey, DriveShellKey })
                {
                    RestoreBackup(manifest, shellKey, string.Empty);
                    var verbKey = shellKey + "\\" + DefaultVerbName;
                    if (manifest.RegistryKeys.Contains(verbKey, StringComparer.OrdinalIgnoreCase))
                    {
                        Registry.CurrentUser.DeleteSubKeyTree(verbKey, throwOnMissingSubKey: false);
                        manifest.RemoveRegistryKey(verbKey);
                    }
                }

                RestoreBackup(manifest, WinECommandKey, string.Empty);
                RestoreBackup(manifest, WinECommandKey, DelegateExecuteValue);
            }
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("No se pudo actualizar el explorador predeterminado", exception);
        }

        return true;
    }

    private static void SetWithBackup(InstallManifest manifest, string keyPath, string valueName, string value, string executable)
    {
        if (manifest.FindRegistryBackup(keyPath, valueName) is null)
        {
            var previous = ReadString(keyPath, valueName);
            manifest.AddRegistryBackup(keyPath, valueName, previous is not null && IsOwnValue(previous, executable) ? null : previous);
        }

        using var key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
        key.SetValue(valueName, value, RegistryValueKind.String);
    }

    private static void RestoreBackup(InstallManifest manifest, string keyPath, string valueName)
    {
        var backup = manifest.FindRegistryBackup(keyPath, valueName);
        if (backup is null)
        {
            return;
        }

        RestoreRegistryValue(keyPath, valueName, backup.PreviousValue);
        manifest.RemoveRegistryBackup(keyPath, valueName);
    }

    private static string? ReadString(string keyPath, string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString();
    }

    private static bool IsOwnValue(string value, string executable)
    {
        return string.Equals(value, DefaultVerbName, StringComparison.OrdinalIgnoreCase) ||
               value.Contains(Path.GetFileName(executable), StringComparison.OrdinalIgnoreCase);
    }

    private static RegistryKey CreateTrackedKey(InstallManifest manifest, string keyPath)
    {
        var parts = keyPath.Split('\\');
        var current = string.Empty;
        for (var index = 0; index < parts.Length; index++)
        {
            current = index == 0 ? parts[0] : current + "\\" + parts[index];
            if (!current.StartsWith(ClassesPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var existing = Registry.CurrentUser.OpenSubKey(current);
            if (existing is null)
            {
                manifest.AddCreatedRegistryKey(current);
            }
        }

        return Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
    }

    private static void CleanupCreatedKeys(InstallManifest manifest)
    {
        foreach (var keyPath in manifest.CreatedRegistryKeys.OrderByDescending(key => key.Length).ToList())
        {
            try
            {
                DeleteKeyIfEmpty(keyPath);
                using var remaining = Registry.CurrentUser.OpenSubKey(keyPath);
                if (remaining is null)
                {
                    manifest.RemoveCreatedRegistryKey(keyPath);
                }
            }
            catch (Exception exception) when (exception is System.Security.SecurityException or IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("No se pudo limpiar la clave " + keyPath, exception);
            }
        }
    }

    private static void ApplyRunAtStartup(InstallManifest manifest, bool enabled, string executable)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled)
            {
                key.SetValue(RunValue, "\"" + executable + "\" --background", RegistryValueKind.String);
                manifest.AddRegistryValue(RunKey, RunValue);
            }
            else if (manifest.RegistryValues.Any(value => string.Equals(value.KeyPath, RunKey, StringComparison.OrdinalIgnoreCase) && string.Equals(value.ValueName, RunValue, StringComparison.OrdinalIgnoreCase)))
            {
                key.DeleteValue(RunValue, throwOnMissingValue: false);
                manifest.RemoveRegistryValue(RunKey, RunValue);
            }
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("No se pudo actualizar el inicio con Windows", exception);
        }
    }
}
