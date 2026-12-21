using System.IO;
using LendroExplorer.Core.Setup;
using LendroExplorer.Core.Startup;
using LendroExplorer.Services;
using Microsoft.Win32;

namespace LendroExplorer.Setup;

public static class InstallationState
{
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LendroExplorer";

    public static InstallManifest? Load()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(InstallManifest.RegistryRoot);
            return InstallManifest.TryDeserialize(key?.GetValue(InstallManifest.ManifestValueName) as string);
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("No se pudo leer el manifiesto de instalación", exception);
            return null;
        }
    }

    public static void Save(InstallManifest manifest)
    {
        manifest.UpdatedAt = DateTimeOffset.Now;
        using var key = Registry.CurrentUser.CreateSubKey(InstallManifest.RegistryRoot, writable: true);
        key.SetValue(InstallManifest.ManifestValueName, manifest.Serialize(), RegistryValueKind.String);
    }

    public static bool IsInstalled => Load() is not null;

    public static bool IsRunningInstalledCopy(InstallManifest? manifest)
    {
        return manifest is not null && StartupModeResolver.IsSameExecutable(AppPaths.CurrentExecutable, manifest.ExecutablePath);
    }
}
