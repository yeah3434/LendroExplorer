using System.Text.Json;
using LendroExplorer.Core.Settings;

namespace LendroExplorer.Core.Setup;

public sealed record ManifestRegistryValue(string KeyPath, string ValueName);

public sealed record ManifestRegistryBackup(string KeyPath, string ValueName, string? PreviousValue);

public enum UninstallStepKind
{
    DeleteShortcut,
    DeleteRegistryValue,
    RestoreRegistryValue,
    DeleteRegistryKey,
    DeleteRegistryKeyIfEmpty,
    DeleteFile,
    DeleteDirectoryTree,
    DeleteDirectoryIfEmpty
}

public sealed record UninstallStep(UninstallStepKind Kind, string Target, string? ValueName = null, string? Data = null);

public sealed class InstallManifest
{
    public const int CurrentFormat = 1;
    public const string RegistryRoot = @"Software\LendroExplorer";
    public const string ManifestValueName = "Manifest";

    public int Format { get; set; } = CurrentFormat;

    public string Version { get; set; } = string.Empty;

    public string InstallDirectory { get; set; } = string.Empty;

    public string ExecutablePath { get; set; } = string.Empty;

    public string ConfigDirectory { get; set; } = string.Empty;

    public string DataDirectory { get; set; } = string.Empty;

    public DateTimeOffset InstalledAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<string> Files { get; set; } = [];

    public List<string> OwnedDirectories { get; set; } = [];

    public List<string> Directories { get; set; } = [];

    public List<string> RegistryKeys { get; set; } = [];

    public List<ManifestRegistryValue> RegistryValues { get; set; } = [];

    public List<ManifestRegistryBackup> RegistryBackups { get; set; } = [];

    public List<string> CreatedRegistryKeys { get; set; } = [];

    public List<string> Shortcuts { get; set; } = [];

    public bool IsValid()
    {
        return Format is > 0 and <= CurrentFormat &&
               !string.IsNullOrWhiteSpace(ExecutablePath) &&
               !string.IsNullOrWhiteSpace(InstallDirectory) &&
               Path.IsPathFullyQualified(ExecutablePath) &&
               Path.IsPathFullyQualified(InstallDirectory);
    }

    public void AddFile(string path) => AddUnique(Files, path);

    public void AddOwnedDirectory(string path) => AddUnique(OwnedDirectories, path);

    public void AddDirectory(string path) => AddUnique(Directories, path);

    public void AddRegistryKey(string keyPath) => AddUnique(RegistryKeys, keyPath);

    public void AddShortcut(string path) => AddUnique(Shortcuts, path);

    public void AddRegistryValue(string keyPath, string valueName)
    {
        if (!RegistryValues.Any(value => string.Equals(value.KeyPath, keyPath, StringComparison.OrdinalIgnoreCase) &&
                                         string.Equals(value.ValueName, valueName, StringComparison.OrdinalIgnoreCase)))
        {
            RegistryValues.Add(new ManifestRegistryValue(keyPath, valueName));
        }
    }

    public void AddCreatedRegistryKey(string keyPath) => AddUnique(CreatedRegistryKeys, keyPath);

    public void RemoveCreatedRegistryKey(string keyPath) => CreatedRegistryKeys.RemoveAll(item => string.Equals(item, keyPath, StringComparison.OrdinalIgnoreCase));

    public ManifestRegistryBackup? FindRegistryBackup(string keyPath, string valueName)
    {
        return RegistryBackups.FirstOrDefault(backup => string.Equals(backup.KeyPath, keyPath, StringComparison.OrdinalIgnoreCase) &&
                                                         string.Equals(backup.ValueName, valueName, StringComparison.OrdinalIgnoreCase));
    }

    public void AddRegistryBackup(string keyPath, string valueName, string? previousValue)
    {
        if (FindRegistryBackup(keyPath, valueName) is null)
        {
            RegistryBackups.Add(new ManifestRegistryBackup(keyPath, valueName, previousValue));
        }
    }

    public void RemoveRegistryBackup(string keyPath, string valueName)
    {
        RegistryBackups.RemoveAll(backup => string.Equals(backup.KeyPath, keyPath, StringComparison.OrdinalIgnoreCase) &&
                                            string.Equals(backup.ValueName, valueName, StringComparison.OrdinalIgnoreCase));
    }

    public void RemoveShortcut(string path) => Shortcuts.RemoveAll(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));

    public void RemoveRegistryKey(string keyPath) => RegistryKeys.RemoveAll(item => string.Equals(item, keyPath, StringComparison.OrdinalIgnoreCase));

    public void RemoveRegistryValue(string keyPath, string valueName)
    {
        RegistryValues.RemoveAll(value => string.Equals(value.KeyPath, keyPath, StringComparison.OrdinalIgnoreCase) &&
                                          string.Equals(value.ValueName, valueName, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<UninstallStep> BuildUninstallPlan(bool keepConfiguration)
    {
        var steps = new List<UninstallStep>();
        steps.AddRange(Shortcuts.Select(path => new UninstallStep(UninstallStepKind.DeleteShortcut, path)));
        steps.AddRange(RegistryValues.Select(value => new UninstallStep(UninstallStepKind.DeleteRegistryValue, value.KeyPath, value.ValueName)));
        steps.AddRange(RegistryBackups.Select(backup => new UninstallStep(UninstallStepKind.RestoreRegistryValue, backup.KeyPath, backup.ValueName, backup.PreviousValue)));

        foreach (var key in RegistryKeys.OrderByDescending(key => key.Length))
        {
            if (keepConfiguration && string.Equals(key, RegistryRoot, StringComparison.OrdinalIgnoreCase))
            {
                steps.Add(new UninstallStep(UninstallStepKind.DeleteRegistryValue, key, ManifestValueName));
                continue;
            }

            steps.Add(new UninstallStep(UninstallStepKind.DeleteRegistryKey, key));
        }

        steps.AddRange(CreatedRegistryKeys
            .OrderByDescending(key => key.Length)
            .Select(key => new UninstallStep(UninstallStepKind.DeleteRegistryKeyIfEmpty, key)));

        foreach (var file in Files)
        {
            if (keepConfiguration && IsUnder(ConfigDirectory, file))
            {
                continue;
            }

            steps.Add(new UninstallStep(UninstallStepKind.DeleteFile, file));
        }

        foreach (var directory in OwnedDirectories.OrderByDescending(directory => directory.Length))
        {
            if (keepConfiguration && string.Equals(directory.TrimEnd('\\'), ConfigDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            steps.Add(new UninstallStep(UninstallStepKind.DeleteDirectoryTree, directory));
        }

        steps.AddRange(Directories
            .OrderByDescending(directory => directory.Length)
            .Select(directory => new UninstallStep(UninstallStepKind.DeleteDirectoryIfEmpty, directory)));

        return steps;
    }

    public string Serialize()
    {
        return JsonSerializer.Serialize(this, CoreJsonContext.Default.InstallManifest);
    }

    public static InstallManifest? TryDeserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var manifest = JsonSerializer.Deserialize(json, CoreJsonContext.Default.InstallManifest);
            return manifest is not null && manifest.IsValid() ? manifest : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsUnder(string directory, string path)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        var prefix = directory.TrimEnd('\\') + "\\";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static void AddUnique(List<string> list, string value)
    {
        if (!list.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(value);
        }
    }
}
