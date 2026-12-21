using LendroExplorer.Core.Setup;

namespace LendroExplorer.Core.Tests;

public sealed class InstallManifestTests
{
    private const string InstallDirectory = @"C:\Users\Ana\AppData\Local\Programs\LendroExplorer";
    private const string ConfigDirectory = @"C:\Users\Ana\AppData\Roaming\LendroExplorer";
    private const string DataDirectory = @"C:\Users\Ana\AppData\Local\LendroExplorer";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LendroExplorer";
    private const string Shortcut = @"C:\Users\Ana\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\LendroExplorer.lnk";

    private static InstallManifest Create()
    {
        var manifest = new InstallManifest
        {
            Version = "1.0.0",
            InstallDirectory = InstallDirectory,
            ExecutablePath = InstallDirectory + @"\LendroExplorer.exe",
            ConfigDirectory = ConfigDirectory,
            DataDirectory = DataDirectory
        };
        manifest.AddFile(manifest.ExecutablePath);
        manifest.AddFile(ConfigDirectory + @"\config.json");
        manifest.AddOwnedDirectory(ConfigDirectory);
        manifest.AddOwnedDirectory(DataDirectory);
        manifest.AddDirectory(InstallDirectory);
        manifest.AddRegistryKey(UninstallKey);
        manifest.AddRegistryKey(InstallManifest.RegistryRoot);
        manifest.AddRegistryValue(@"Software\Microsoft\Windows\CurrentVersion\Run", "LendroExplorer");
        manifest.AddShortcut(Shortcut);
        return manifest;
    }

    [Fact]
    public void ValidatesRequiredPaths()
    {
        Assert.False(new InstallManifest().IsValid());
        Assert.False(new InstallManifest { ExecutablePath = "LendroExplorer.exe", InstallDirectory = "Programs" }.IsValid());
        Assert.True(Create().IsValid());
    }

    [Fact]
    public void IgnoresDuplicates()
    {
        var manifest = Create();
        manifest.AddFile(manifest.ExecutablePath.ToUpperInvariant());
        manifest.AddShortcut(Shortcut);
        manifest.AddRegistryValue(@"software\microsoft\windows\currentversion\run", "lendroexplorer");
        Assert.Equal(2, manifest.Files.Count);
        Assert.Single(manifest.Shortcuts);
        Assert.Single(manifest.RegistryValues);
    }

    [Fact]
    public void FullUninstallRemovesEverything()
    {
        var plan = Create().BuildUninstallPlan(keepConfiguration: false);

        Assert.Equal(UninstallStepKind.DeleteShortcut, plan[0].Kind);
        Assert.Contains(plan, step => step.Kind == UninstallStepKind.DeleteRegistryKey && step.Target == InstallManifest.RegistryRoot);
        Assert.Contains(plan, step => step.Kind == UninstallStepKind.DeleteRegistryKey && step.Target == UninstallKey);
        Assert.Contains(plan, step => step.Kind == UninstallStepKind.DeleteRegistryValue && step.ValueName == "LendroExplorer");
        Assert.Contains(plan, step => step.Kind == UninstallStepKind.DeleteFile && step.Target.EndsWith("config.json", StringComparison.Ordinal));
        Assert.Contains(plan, step => step.Kind == UninstallStepKind.DeleteDirectoryTree && step.Target == ConfigDirectory);
        Assert.Contains(plan, step => step.Kind == UninstallStepKind.DeleteDirectoryTree && step.Target == DataDirectory);
        Assert.Equal(UninstallStepKind.DeleteDirectoryIfEmpty, plan[^1].Kind);
        Assert.Equal(InstallDirectory, plan[^1].Target);
    }

    [Fact]
    public void KeepingConfigurationPreservesSettings()
    {
        var plan = Create().BuildUninstallPlan(keepConfiguration: true);

        Assert.DoesNotContain(plan, step => step.Target.StartsWith(ConfigDirectory, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(plan, step => step.Kind == UninstallStepKind.DeleteRegistryKey && step.Target == InstallManifest.RegistryRoot);
        Assert.Contains(plan, step => step.Kind == UninstallStepKind.DeleteRegistryValue && step.Target == InstallManifest.RegistryRoot && step.ValueName == InstallManifest.ManifestValueName);
        Assert.Contains(plan, step => step.Kind == UninstallStepKind.DeleteDirectoryTree && step.Target == DataDirectory);
    }

    [Fact]
    public void RoundTripsAndRejectsGarbage()
    {
        var original = Create();
        var restored = InstallManifest.TryDeserialize(original.Serialize());

        Assert.NotNull(restored);
        Assert.Equal(original.ExecutablePath, restored.ExecutablePath);
        Assert.Equal(original.Files, restored.Files);
        Assert.Equal(original.RegistryValues, restored.RegistryValues);
        Assert.Null(InstallManifest.TryDeserialize("no es json"));
        Assert.Null(InstallManifest.TryDeserialize("{}"));
        Assert.Null(InstallManifest.TryDeserialize(null));
    }

    [Fact]
    public void RestoresBackedUpValuesAndRemovesCreatedKeysLast()
    {
        var manifest = Create();
        const string shellKey = @"Software\Classes\Directory\shell";
        const string verbKey = shellKey + @"\LendroExplorer.Open";
        const string commandKey = @"Software\Classes\CLSID\{52205fd8-5dfb-447d-801a-d0b52f2e83e1}\shell\opennewwindow\command";
        manifest.AddCreatedRegistryKey(shellKey);
        manifest.AddCreatedRegistryKey(verbKey);
        manifest.AddCreatedRegistryKey(commandKey);
        manifest.AddRegistryKey(verbKey);
        manifest.AddRegistryBackup(shellKey, string.Empty, null);
        manifest.AddRegistryBackup(shellKey, string.Empty, "otro");
        manifest.AddRegistryBackup(commandKey, "DelegateExecute", "{52205fd8-5dfb-447d-801a-d0b52f2e83e1}");

        var plan = manifest.BuildUninstallPlan(keepConfiguration: false).ToList();

        var restores = plan.Where(step => step.Kind == UninstallStepKind.RestoreRegistryValue).ToList();
        Assert.Equal(2, restores.Count);
        Assert.Null(restores.Single(step => step.Target == shellKey).Data);
        Assert.Equal("{52205fd8-5dfb-447d-801a-d0b52f2e83e1}", restores.Single(step => step.Target == commandKey).Data);

        var lastRestore = plan.FindLastIndex(step => step.Kind == UninstallStepKind.RestoreRegistryValue);
        var verbDelete = plan.FindIndex(step => step.Kind == UninstallStepKind.DeleteRegistryKey && step.Target == verbKey);
        var emptyKeys = plan.Where(step => step.Kind == UninstallStepKind.DeleteRegistryKeyIfEmpty).Select(step => step.Target).ToList();
        Assert.True(lastRestore < verbDelete);
        Assert.True(verbDelete < plan.FindIndex(step => step.Kind == UninstallStepKind.DeleteRegistryKeyIfEmpty));
        Assert.Equal([commandKey, verbKey, shellKey], emptyKeys);
    }

    [Fact]
    public void BackupsSurviveSerialization()
    {
        var manifest = Create();
        manifest.AddRegistryBackup(@"Software\Classes\Drive\shell", string.Empty, null);
        manifest.AddCreatedRegistryKey(@"Software\Classes\Drive\shell");

        var copy = InstallManifest.TryDeserialize(manifest.Serialize());

        Assert.NotNull(copy);
        Assert.Single(copy.RegistryBackups);
        Assert.Null(copy.RegistryBackups[0].PreviousValue);
        Assert.Equal(@"Software\Classes\Drive\shell", Assert.Single(copy.CreatedRegistryKeys));
        copy.RemoveRegistryBackup(@"software\classes\drive\shell", string.Empty);
        Assert.Empty(copy.RegistryBackups);
    }
}
