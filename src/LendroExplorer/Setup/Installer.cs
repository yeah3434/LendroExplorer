using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using LendroExplorer.Core.Settings;
using LendroExplorer.Core.Setup;
using LendroExplorer.Core.Startup;
using LendroExplorer.Localization;
using LendroExplorer.Search;
using LendroExplorer.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace LendroExplorer.Setup;

public sealed record InstallProgress(double Fraction, string Message);

public sealed record UninstallResult(bool Completed, IReadOnlyList<string> Leftovers);

public sealed class InstallFailedException : Exception
{
    public InstallFailedException(string message, bool rolledBack, Exception inner)
        : base(message, inner)
    {
        RolledBack = rolledBack;
    }

    public bool RolledBack { get; }
}

public static class Installer
{
    public const string Publisher = "Lendro";
    private const string ProductFolder = "LendroExplorer";
    private static readonly List<UninstallStep> PendingCleanup = [];

    public static bool HasPendingCleanup => PendingCleanup.Count > 0;

    public static bool IsExpectedFailure(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or System.Security.SecurityException or COMException or SqliteException or InvalidOperationException;
    }

    public static async Task<InstallManifest> InstallAsync(AppConfig config, IProgress<InstallProgress> progress, CancellationToken cancellationToken)
    {
        var existing = InstallationState.Load();
        var manifest = existing ?? new InstallManifest { InstalledAt = DateTimeOffset.Now };
        manifest.Version = AppPaths.Version;
        manifest.InstallDirectory = AppPaths.InstallDirectory;
        manifest.ExecutablePath = AppPaths.InstalledExecutable;
        manifest.ConfigDirectory = AppPaths.ConfigDirectory;
        manifest.DataDirectory = AppPaths.DataDirectory;

        try
        {
            progress.Report(new InstallProgress(0.05, Loc.Get("Setup_TaskPrepare")));
            await Task.Run(StopRunningCopy, cancellationToken).ConfigureAwait(true);

            progress.Report(new InstallProgress(0.2, Loc.Get("Setup_TaskCopy")));
            await Task.Run(() => CopyExecutable(manifest), cancellationToken).ConfigureAwait(true);

            progress.Report(new InstallProgress(0.42, Loc.Get("Setup_TaskConfig")));
            await Task.Run(() => WriteConfiguration(manifest, config), cancellationToken).ConfigureAwait(true);

            progress.Report(new InstallProgress(0.58, Loc.Get("Setup_TaskData")));
            await Task.Run(() => PrepareData(manifest), cancellationToken).ConfigureAwait(true);

            progress.Report(new InstallProgress(0.72, Loc.Get("Setup_TaskRegistry")));
            await Task.Run(() => RegisterUninstall(manifest), cancellationToken).ConfigureAwait(true);

            progress.Report(new InstallProgress(0.84, Loc.Get("Setup_TaskShortcuts")));
            await Task.Run(() => IntegrationService.Apply(config.Integration, manifest), cancellationToken).ConfigureAwait(true);

            progress.Report(new InstallProgress(0.95, Loc.Get("Setup_TaskManifest")));
            manifest.AddRegistryKey(InstallManifest.RegistryRoot);
            InstallationState.Save(manifest);
        }
        catch (Exception exception) when (IsExpectedFailure(exception) || exception is OperationCanceledException)
        {
            AppLog.Error("La instalación falló", exception);
            var rolledBack = existing is null && await Task.Run(() => RollBack(manifest)).ConfigureAwait(true);
            throw new InstallFailedException(exception.Message, rolledBack, exception);
        }

        progress.Report(new InstallProgress(1, Loc.Get("Setup_TaskDone")));
        AppLog.Info("Instalación completada en " + manifest.InstallDirectory);
        return manifest;
    }

    public static async Task<InstallManifest?> RepairAsync(AppConfig config, IProgress<InstallProgress> progress)
    {
        var manifest = InstallationState.Load();
        if (manifest is null)
        {
            return null;
        }

        progress.Report(new InstallProgress(0.1, Loc.Get("Setup_TaskPrepare")));
        await Task.Run(StopRunningCopy).ConfigureAwait(true);
        progress.Report(new InstallProgress(0.3, Loc.Get("Setup_TaskCopy")));
        await Task.Run(() => CopyExecutable(manifest)).ConfigureAwait(true);
        progress.Report(new InstallProgress(0.5, Loc.Get("Setup_TaskConfig")));
        await Task.Run(() =>
        {
            Directory.CreateDirectory(manifest.ConfigDirectory);
            manifest.AddOwnedDirectory(manifest.ConfigDirectory);
            if (!File.Exists(AppPaths.ConfigFile) && !AtomicFile.WriteAllText(AppPaths.ConfigFile, ConfigMigrator.Serialize(config)))
            {
                throw new IOException(Loc.Get("Setup_ConfigFailed"));
            }

            manifest.AddFile(AppPaths.ConfigFile);
        }).ConfigureAwait(true);
        progress.Report(new InstallProgress(0.65, Loc.Get("Setup_TaskData")));
        await Task.Run(() => PrepareData(manifest)).ConfigureAwait(true);
        progress.Report(new InstallProgress(0.8, Loc.Get("Setup_TaskRegistry")));
        manifest.Version = AppPaths.Version;
        await Task.Run(() => RegisterUninstall(manifest)).ConfigureAwait(true);
        progress.Report(new InstallProgress(0.9, Loc.Get("Setup_TaskShortcuts")));
        await Task.Run(() => IntegrationService.Apply(config.Integration, manifest)).ConfigureAwait(true);
        manifest.AddRegistryKey(InstallManifest.RegistryRoot);
        InstallationState.Save(manifest);
        progress.Report(new InstallProgress(1, Loc.Get("Setup_TaskDone")));
        AppLog.Info("Reparación completada");
        return manifest;
    }

    public static async Task<UninstallResult> UninstallAsync(bool keepConfiguration, IProgress<InstallProgress> progress)
    {
        var manifest = InstallationState.Load();
        if (manifest is null)
        {
            return new UninstallResult(false, []);
        }

        progress.Report(new InstallProgress(0.05, Loc.Get("Uninstall_Stopping")));
        await Task.Run(() => SingleInstance.RequestExitAndWait(TimeSpan.FromSeconds(8))).ConfigureAwait(true);
        IndexDatabase.ReleaseFileHandles();
        AppLog.Info(string.Create(CultureInfo.InvariantCulture, $"Desinstalando. Conservar configuración: {keepConfiguration}"));
        AppLog.Enabled = false;

        var plan = manifest.BuildUninstallPlan(keepConfiguration).ToList();
        plan.AddRange(RuntimeLeftovers());
        var leftovers = new List<string>();
        var running = AppPaths.CurrentExecutable;
        for (var index = 0; index < plan.Count; index++)
        {
            var step = plan[index];
            progress.Report(new InstallProgress(0.1 + (0.85 * index / Math.Max(1, plan.Count)), Loc.Get("Uninstall_Removing")));
            if (TouchesRunningProcess(step, running))
            {
                PendingCleanup.Add(step);
                continue;
            }

            var ok = await Task.Run(() => Execute(step)).ConfigureAwait(true);
            if (ok)
            {
                continue;
            }

            if (step.Kind is UninstallStepKind.DeleteFile or UninstallStepKind.DeleteShortcut or UninstallStepKind.DeleteDirectoryIfEmpty or UninstallStepKind.DeleteDirectoryTree)
            {
                PendingCleanup.Add(step);
            }
            else
            {
                leftovers.Add(step.Target);
            }
        }

        IntegrationService.NotifyAssociationsChanged();
        progress.Report(new InstallProgress(1, Loc.Get("Uninstall_Removing")));
        return new UninstallResult(leftovers.Count == 0, leftovers);
    }

    public static void FlushPendingCleanup()
    {
        if (PendingCleanup.Count == 0)
        {
            return;
        }

        var steps = PendingCleanup.ToList();
        PendingCleanup.Clear();
        ScheduleDeferredDelete(steps);
    }

    public static void ApplyIntegration(IntegrationSettings settings)
    {
        var manifest = InstallationState.Load();
        if (manifest is null)
        {
            return;
        }

        IntegrationService.Apply(settings, manifest);
        InstallationState.Save(manifest);
    }

    public static bool LaunchInstalled(string? argument)
    {
        var manifest = InstallationState.Load();
        if (manifest is null || !File.Exists(manifest.ExecutablePath))
        {
            return false;
        }

        try
        {
            var start = new ProcessStartInfo(manifest.ExecutablePath) { UseShellExecute = false, WorkingDirectory = manifest.InstallDirectory };
            if (!string.IsNullOrEmpty(argument))
            {
                start.ArgumentList.Add(argument);
            }

            Process.Start(start)?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            AppLog.Error("No se pudo iniciar la copia instalada", exception);
            return false;
        }
    }

    public static bool IsSafeTreeTarget(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        var normalized = Path.GetFullPath(path).TrimEnd('\\');
        if (!string.Equals(Path.GetFileName(normalized), ProductFolder, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parent = Path.GetDirectoryName(normalized);
        if (parent is null)
        {
            return false;
        }

        var allowed = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Path.GetTempPath(),
            Path.Combine(Path.GetTempPath(), ".net")
        };
        return allowed.Any(root => root.Length > 3 && string.Equals(parent.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<UninstallStep> RuntimeLeftovers()
    {
        var temp = Path.GetTempPath();
        yield return new UninstallStep(UninstallStepKind.DeleteDirectoryTree, AppPaths.TempDirectory);
        yield return new UninstallStep(UninstallStepKind.DeleteDirectoryTree, Path.Combine(temp, ".net", ProductFolder));
    }

    private static void StopRunningCopy()
    {
        if (!SingleInstance.RequestExitAndWait(TimeSpan.FromSeconds(8)))
        {
            AppLog.Warn("La instancia en ejecución no se cerró a tiempo");
        }
    }

    private static void CopyExecutable(InstallManifest manifest)
    {
        Directory.CreateDirectory(manifest.InstallDirectory);
        manifest.AddDirectory(manifest.InstallDirectory);
        manifest.AddFile(manifest.ExecutablePath);
        if (StartupModeResolver.IsSameExecutable(AppPaths.CurrentExecutable, manifest.ExecutablePath))
        {
            return;
        }

        var temporary = manifest.ExecutablePath + ".new";
        Exception? last = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                File.Copy(AppPaths.CurrentExecutable, temporary, overwrite: true);
                File.Move(temporary, manifest.ExecutablePath, overwrite: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                last = exception;
                Thread.Sleep(400);
            }
        }

        TryDeleteFile(temporary);
        throw new IOException(Loc.Get("Setup_CopyFailed"), last);
    }

    private static void WriteConfiguration(InstallManifest manifest, AppConfig config)
    {
        Directory.CreateDirectory(manifest.ConfigDirectory);
        manifest.AddOwnedDirectory(manifest.ConfigDirectory);
        if (!AtomicFile.WriteAllText(AppPaths.ConfigFile, ConfigMigrator.Serialize(config)))
        {
            throw new IOException(Loc.Get("Setup_ConfigFailed"));
        }

        manifest.AddFile(AppPaths.ConfigFile);
    }

    private static void PrepareData(InstallManifest manifest)
    {
        Directory.CreateDirectory(manifest.DataDirectory);
        Directory.CreateDirectory(AppPaths.LogDirectory);
        manifest.AddOwnedDirectory(manifest.DataDirectory);
        new IndexDatabase(AppPaths.IndexDatabase).EnsureSchema();
        IndexDatabase.ReleaseFileHandles();
    }

    private static void RegisterUninstall(InstallManifest manifest)
    {
        using var key = Registry.CurrentUser.CreateSubKey(InstallationState.UninstallKey, writable: true);
        var executable = manifest.ExecutablePath;
        key.SetValue("DisplayName", "LendroExplorer", RegistryValueKind.String);
        key.SetValue("DisplayIcon", "\"" + executable + "\",0", RegistryValueKind.String);
        key.SetValue("DisplayVersion", manifest.Version, RegistryValueKind.String);
        key.SetValue("Publisher", Publisher, RegistryValueKind.String);
        key.SetValue("InstallLocation", manifest.InstallDirectory, RegistryValueKind.String);
        key.SetValue("InstallDate", manifest.InstalledAt.ToString("yyyyMMdd", CultureInfo.InvariantCulture), RegistryValueKind.String);
        key.SetValue("UninstallString", "\"" + executable + "\" --uninstall", RegistryValueKind.String);
        key.SetValue("ModifyPath", "\"" + executable + "\" --reconfigure", RegistryValueKind.String);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        var size = File.Exists(executable) ? new FileInfo(executable).Length / 1024 : 0;
        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, size), RegistryValueKind.DWord);
        manifest.AddRegistryKey(InstallationState.UninstallKey);
    }

    private static bool RollBack(InstallManifest manifest)
    {
        var running = AppPaths.CurrentExecutable;
        var success = true;
        manifest.AddRegistryKey(InstallManifest.RegistryRoot);
        foreach (var step in manifest.BuildUninstallPlan(keepConfiguration: false))
        {
            if (TouchesRunningProcess(step, running))
            {
                continue;
            }

            success &= Execute(step);
        }

        return success;
    }

    private static bool TouchesRunningProcess(UninstallStep step, string running)
    {
        return step.Kind switch
        {
            UninstallStepKind.DeleteFile => StartupModeResolver.IsSameExecutable(step.Target, running),
            UninstallStepKind.DeleteDirectoryIfEmpty or UninstallStepKind.DeleteDirectoryTree =>
                running.StartsWith(step.Target.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)
                || AppContext.BaseDirectory.StartsWith(step.Target.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static bool Execute(UninstallStep step)
    {
        try
        {
            switch (step.Kind)
            {
                case UninstallStepKind.DeleteShortcut:
                case UninstallStepKind.DeleteFile:
                    DeleteFileWithRetry(step.Target);
                    return !File.Exists(step.Target);
                case UninstallStepKind.DeleteRegistryValue:
                    using (var key = Registry.CurrentUser.OpenSubKey(step.Target, writable: true))
                    {
                        key?.DeleteValue(step.ValueName ?? string.Empty, throwOnMissingValue: false);
                    }

                    if (string.Equals(step.Target, InstallManifest.RegistryRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        DeleteKeyIfEmpty(step.Target);
                    }

                    return true;
                case UninstallStepKind.RestoreRegistryValue:
                    if (!step.Target.StartsWith(@"Software\", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    IntegrationService.RestoreRegistryValue(step.Target, step.ValueName ?? string.Empty, step.Data);
                    return true;
                case UninstallStepKind.DeleteRegistryKey:
                    if (!step.Target.StartsWith(@"Software\", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    Registry.CurrentUser.DeleteSubKeyTree(step.Target, throwOnMissingSubKey: false);
                    return true;
                case UninstallStepKind.DeleteRegistryKeyIfEmpty:
                    IntegrationService.DeleteKeyIfEmpty(step.Target);
                    return true;
                case UninstallStepKind.DeleteDirectoryTree:
                    if (!IsSafeTreeTarget(step.Target))
                    {
                        AppLog.Warn("Ruta de desinstalación rechazada " + step.Target);
                        return true;
                    }

                    if (Directory.Exists(step.Target))
                    {
                        Directory.Delete(step.Target, recursive: true);
                    }

                    return !Directory.Exists(step.Target);
                case UninstallStepKind.DeleteDirectoryIfEmpty:
                    if (Directory.Exists(step.Target) && !Directory.EnumerateFileSystemEntries(step.Target).Any())
                    {
                        Directory.Delete(step.Target);
                    }

                    return !Directory.Exists(step.Target);
                default:
                    return true;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppLog.Warn("No se pudo eliminar " + step.Target, exception);
            return false;
        }
    }

    private static void DeleteKeyIfEmpty(string path)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(path))
        {
            if (key is null || key.ValueCount > 0 || key.SubKeyCount > 0)
            {
                return;
            }
        }

        Registry.CurrentUser.DeleteSubKey(path, throwOnMissingSubKey: false);
    }

    private static void DeleteFileWithRetry(string path)
    {
        for (var attempt = 0; attempt < 5 && File.Exists(path); attempt++)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(250);
            }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("No se pudo eliminar el temporal " + path, exception);
        }
    }

    private static void ScheduleDeferredDelete(IReadOnlyList<UninstallStep> steps)
    {
        var commands = new List<string> { "ping -n 3 127.0.0.1 >nul" };
        foreach (var step in steps.Where(step => step.Kind is UninstallStepKind.DeleteFile or UninstallStepKind.DeleteShortcut))
        {
            commands.Add("(for /l %i in (1,1,40) do @if exist \"" + step.Target + "\" (del /f /q \"" + step.Target + "\" >nul 2>&1 & ping -n 2 127.0.0.1 >nul))");
        }

        foreach (var step in steps.Where(step => step.Kind == UninstallStepKind.DeleteDirectoryTree && IsSafeTreeTarget(step.Target)))
        {
            var target = step.Target.TrimEnd('\\');
            commands.Add("(for /l %i in (1,1,20) do @if exist \"" + target + "\\\" (rmdir /s /q \"" + target + "\" >nul 2>&1 & ping -n 2 127.0.0.1 >nul))");
        }

        foreach (var step in steps.Where(step => step.Kind == UninstallStepKind.DeleteDirectoryIfEmpty).OrderByDescending(step => step.Target.Length))
        {
            commands.Add("rmdir \"" + step.Target.TrimEnd('\\') + "\" >nul 2>&1");
        }

        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        try
        {
            var start = new ProcessStartInfo(Path.Combine(system, "cmd.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = system,
                Arguments = "/d /s /c \"" + string.Join(" & ", commands) + "\""
            };
            Process.Start(start)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            AppLog.Error("No se pudo programar el borrado diferido", exception);
        }
    }
}
