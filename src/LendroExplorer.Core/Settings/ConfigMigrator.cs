using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LendroExplorer.Core.Settings;

public enum ConfigLoadStatus
{
    Loaded,
    Migrated,
    CreatedDefaults,
    RecoveredFromCorruption,
    NewerSchema
}

public sealed record ConfigLoadResult(AppConfig Config, ConfigLoadStatus Status, int SourceVersion);

public static class ConfigMigrator
{
    private static readonly Dictionary<string, string> FlatKeySections = new(StringComparer.OrdinalIgnoreCase)
    {
        ["theme"] = "appearance",
        ["accentColor"] = "appearance",
        ["backdrop"] = "appearance",
        ["cornerRadius"] = "appearance",
        ["density"] = "appearance",
        ["fontScale"] = "appearance",
        ["animations"] = "appearance",
        ["startLocation"] = "behavior",
        ["customStartPath"] = "behavior",
        ["defaultView"] = "behavior",
        ["showHidden"] = "behavior",
        ["showProtectedSystemFiles"] = "behavior",
        ["showExtensions"] = "behavior",
        ["groupByDate"] = "behavior",
        ["confirmDelete"] = "behavior",
        ["previewPane"] = "behavior",
        ["restoreSession"] = "behavior",
        ["showThumbnails"] = "behavior",
        ["indexingEnabled"] = "search",
        ["roots"] = "search",
        ["exclusions"] = "search",
        ["throttle"] = "search",
        ["startMenuShortcut"] = "integration",
        ["desktopShortcut"] = "integration",
        ["folderContextMenu"] = "integration",
        ["startWithWindows"] = "integration",
        ["globalHotkey"] = "integration"
    };

    private static readonly IReadOnlyList<Action<JsonObject>> Migrations =
    [
        MigrateUnversionedToV1
    ];

    public static ConfigLoadResult Load(string? json, Func<AppConfig> createDefaults)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ConfigLoadResult(Normalize(createDefaults(), createDefaults), ConfigLoadStatus.CreatedDefaults, AppConfig.CurrentSchemaVersion);
        }

        JsonObject root;
        try
        {
            var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            if (JsonNode.Parse(json, documentOptions: options) is not JsonObject parsed)
            {
                return Recovered(createDefaults);
            }

            root = parsed;
        }
        catch (JsonException)
        {
            return Recovered(createDefaults);
        }

        var sourceVersion = ReadVersion(root);
        var status = ConfigLoadStatus.Loaded;

        if (sourceVersion > AppConfig.CurrentSchemaVersion)
        {
            status = ConfigLoadStatus.NewerSchema;
        }
        else
        {
            for (var version = sourceVersion; version < AppConfig.CurrentSchemaVersion; version++)
            {
                Migrations[version](root);
                status = ConfigLoadStatus.Migrated;
            }
        }

        AppConfig? config;
        try
        {
            config = root.Deserialize(CoreJsonContext.Default.AppConfig);
        }
        catch (JsonException)
        {
            return Recovered(createDefaults);
        }

        if (config is null)
        {
            return Recovered(createDefaults);
        }

        return new ConfigLoadResult(Normalize(config, createDefaults), status, sourceVersion);
    }

    public static string Serialize(AppConfig config)
    {
        return JsonSerializer.Serialize(config, CoreJsonContext.Default.AppConfig);
    }

    public static AppConfig Normalize(AppConfig config, Func<AppConfig> createDefaults)
    {
        var defaults = createDefaults();
        config.SchemaVersion = AppConfig.CurrentSchemaVersion;
        config.Language = config.Language is "en" or "es" ? config.Language : defaults.Language;
        config.Appearance ??= defaults.Appearance;
        config.Behavior ??= defaults.Behavior;
        config.Search ??= defaults.Search;
        config.Integration ??= defaults.Integration;
        config.Columns ??= defaults.Columns;
        config.Columns.Order ??= [];
        config.Columns.Widths ??= [];
        config.Columns.Hidden ??= [];
        config.Pins = Distinct(config.Pins);

        var appearance = config.Appearance;
        appearance.CornerRadius = Math.Clamp(appearance.CornerRadius, 0, 20);
        appearance.FontScale = double.IsFinite(appearance.FontScale) ? Math.Round(Math.Clamp(appearance.FontScale, 0.8, 1.5), 2) : 1.0;
        appearance.AccentColor = IsHexColor(appearance.AccentColor) ? appearance.AccentColor!.ToUpperInvariant() : null;

        var search = config.Search;
        search.Roots = Distinct(search.Roots);
        search.Exclusions = Distinct(search.Exclusions);
        if (search.Roots.Count == 0)
        {
            search.Roots = defaults.Search.Roots;
        }

        if (config.Behavior.StartLocation == StartLocationKind.Custom && string.IsNullOrWhiteSpace(config.Behavior.CustomStartPath))
        {
            config.Behavior.StartLocation = StartLocationKind.Home;
        }

        return config;
    }

    public static bool IsHexColor(string? value)
    {
        if (value is null || value.Length != 7 || value[0] != '#')
        {
            return false;
        }

        return int.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _);
    }

    private static ConfigLoadResult Recovered(Func<AppConfig> createDefaults)
    {
        return new ConfigLoadResult(Normalize(createDefaults(), createDefaults), ConfigLoadStatus.RecoveredFromCorruption, 0);
    }

    private static int ReadVersion(JsonObject root)
    {
        foreach (var pair in root)
        {
            if (string.Equals(pair.Key, "schemaVersion", StringComparison.OrdinalIgnoreCase) &&
                pair.Value is JsonValue value &&
                value.TryGetValue<int>(out var version))
            {
                return Math.Max(0, version);
            }
        }

        return 0;
    }

    private static void MigrateUnversionedToV1(JsonObject root)
    {
        var flatKeys = root.Select(pair => pair.Key).Where(FlatKeySections.ContainsKey).ToList();
        foreach (var key in flatKeys)
        {
            var sectionName = FlatKeySections[key];
            var section = FindSection(root, sectionName);
            if (section is null)
            {
                section = [];
                root[sectionName] = section;
            }

            var value = root[key];
            root.Remove(key);
            if (!section.ContainsKey(key))
            {
                section[key] = value;
            }
        }

        foreach (var pair in root.ToList())
        {
            if (string.Equals(pair.Key, "schemaVersion", StringComparison.OrdinalIgnoreCase))
            {
                root.Remove(pair.Key);
            }
        }

        root["schemaVersion"] = 1;
    }

    private static JsonObject? FindSection(JsonObject root, string name)
    {
        foreach (var pair in root)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase) && pair.Value is JsonObject section)
            {
                return section;
            }
        }

        return null;
    }

    private static List<string> Distinct(List<string>? values)
    {
        if (values is null)
        {
            return [];
        }

        return values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
