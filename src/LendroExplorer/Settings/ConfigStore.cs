using System.IO;
using System.Text.Json;
using LendroExplorer.Core.Settings;
using LendroExplorer.Services;

namespace LendroExplorer.Settings;

public sealed class ConfigStore
{
    private readonly Lock _gate = new();
    private readonly DebouncedAction _saveDebounce;

    public ConfigStore()
    {
        _saveDebounce = new DebouncedAction(TimeSpan.FromMilliseconds(400), SaveNow);
        Current = DefaultConfigFactory.Create();
    }

    public event EventHandler? Changed;

    public AppConfig Current { get; private set; }

    public bool PersistenceEnabled { get; set; } = true;

    public ConfigLoadStatus Load()
    {
        string? json = null;
        try
        {
            if (File.Exists(AppPaths.ConfigFile))
            {
                json = File.ReadAllText(AppPaths.ConfigFile);
            }
        }
        catch (IOException exception)
        {
            AppLog.Warn("No se pudo leer config.json", exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            AppLog.Warn("Acceso denegado a config.json", exception);
        }

        var result = ConfigMigrator.Load(json, DefaultConfigFactory.Create);
        Current = result.Config;

        if (result.Status == ConfigLoadStatus.RecoveredFromCorruption && json is not null)
        {
            BackupCorruptFile();
        }

        if (result.Status is ConfigLoadStatus.Migrated or ConfigLoadStatus.RecoveredFromCorruption)
        {
            SaveNow();
        }

        return result.Status;
    }

    public void Replace(AppConfig config)
    {
        Current = ConfigMigrator.Normalize(config, DefaultConfigFactory.Create);
        Changed?.Invoke(this, EventArgs.Empty);
        _saveDebounce.Trigger();
    }

    public void Update(Action<AppConfig> mutate)
    {
        lock (_gate)
        {
            mutate(Current);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        _saveDebounce.Trigger();
    }

    public void Flush()
    {
        _saveDebounce.Cancel();
        SaveNow();
    }

    public void SaveNow()
    {
        if (!PersistenceEnabled)
        {
            return;
        }

        string json;
        lock (_gate)
        {
            json = ConfigMigrator.Serialize(Current);
        }

        AtomicFile.WriteAllText(AppPaths.ConfigFile, json);
    }

    public static AppConfig Clone(AppConfig config)
    {
        var json = JsonSerializer.Serialize(config, CoreJsonContext.Default.AppConfig);
        return JsonSerializer.Deserialize(json, CoreJsonContext.Default.AppConfig) ?? DefaultConfigFactory.Create();
    }

    private static void BackupCorruptFile()
    {
        try
        {
            var backup = AppPaths.ConfigFile + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
            File.Copy(AppPaths.ConfigFile, backup, true);
        }
        catch (IOException exception)
        {
            AppLog.Warn("No se pudo respaldar la configuración dañada", exception);
        }
    }
}
