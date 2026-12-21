using LendroExplorer.Core.Settings;

namespace LendroExplorer.Core.Tests;

public sealed class ConfigMigratorTests
{
    private static AppConfig Defaults()
    {
        var config = new AppConfig();
        config.Search.Roots.Add(@"C:\Users\Ana");
        return config;
    }

    [Fact]
    public void MissingFileCreatesDefaults()
    {
        var result = ConfigMigrator.Load(null, Defaults);
        Assert.Equal(ConfigLoadStatus.CreatedDefaults, result.Status);
        Assert.Equal("es", result.Config.Language);
        Assert.Equal(ThemeId.Nebula, result.Config.Appearance.Theme);
    }

    [Theory]
    [InlineData("{ esto no es json")]
    [InlineData("[1, 2, 3]")]
    [InlineData("{\"appearance\": 5}")]
    public void CorruptFileIsRecovered(string json)
    {
        var result = ConfigMigrator.Load(json, Defaults);
        Assert.Equal(ConfigLoadStatus.RecoveredFromCorruption, result.Status);
        Assert.Equal(ThemeId.Nebula, result.Config.Appearance.Theme);
    }

    [Fact]
    public void MigratesFlatUnversionedFile()
    {
        var result = ConfigMigrator.Load("{\"language\":\"en\",\"theme\":\"Midnight\",\"showHidden\":true,\"globalHotkey\":true}", Defaults);
        Assert.Equal(ConfigLoadStatus.Migrated, result.Status);
        Assert.Equal(0, result.SourceVersion);
        Assert.Equal("en", result.Config.Language);
        Assert.Equal(ThemeId.Midnight, result.Config.Appearance.Theme);
        Assert.True(result.Config.Behavior.ShowHidden);
        Assert.True(result.Config.Integration.GlobalHotkey);
        Assert.Equal(AppConfig.CurrentSchemaVersion, result.Config.SchemaVersion);
    }

    [Fact]
    public void FlagsNewerSchema()
    {
        var result = ConfigMigrator.Load("{\"schemaVersion\": 99}", Defaults);
        Assert.Equal(ConfigLoadStatus.NewerSchema, result.Status);
    }

    [Fact]
    public void RoundTripsCurrentSchema()
    {
        var config = Defaults();
        config.Language = "en";
        config.Appearance.Theme = ThemeId.Mono;
        config.Appearance.AccentColor = "#A1B2C3";
        config.Behavior.GroupByDate = false;
        config.Pins.Add(@"E:\Python proyectos");

        var result = ConfigMigrator.Load(ConfigMigrator.Serialize(config), Defaults);

        Assert.Equal(ConfigLoadStatus.Loaded, result.Status);
        Assert.Equal("en", result.Config.Language);
        Assert.Equal(ThemeId.Mono, result.Config.Appearance.Theme);
        Assert.Equal("#A1B2C3", result.Config.Appearance.AccentColor);
        Assert.False(result.Config.Behavior.GroupByDate);
        Assert.Equal([@"E:\Python proyectos"], result.Config.Pins);
    }

    [Fact]
    public void NormalizesOutOfRangeValues()
    {
        var config = new AppConfig { Language = "fr" };
        config.Appearance.CornerRadius = 50;
        config.Appearance.FontScale = double.NaN;
        config.Appearance.AccentColor = "#abc";
        config.Behavior.StartLocation = StartLocationKind.Custom;
        config.Behavior.CustomStartPath = " ";
        config.Pins.AddRange([@"C:\a", @"c:\A", @"C:\b"]);

        var normalized = ConfigMigrator.Normalize(config, Defaults);

        Assert.Equal("es", normalized.Language);
        Assert.Equal(20, normalized.Appearance.CornerRadius);
        Assert.Equal(1.0, normalized.Appearance.FontScale);
        Assert.Null(normalized.Appearance.AccentColor);
        Assert.Equal(StartLocationKind.Home, normalized.Behavior.StartLocation);
        Assert.Equal(2, normalized.Pins.Count);
        Assert.Equal([@"C:\Users\Ana"], normalized.Search.Roots);
    }

    [Theory]
    [InlineData("#7C5CFF", true)]
    [InlineData("#7c5cff", true)]
    [InlineData("7C5CFF", false)]
    [InlineData("#7C5CF", false)]
    [InlineData("#GGGGGG", false)]
    [InlineData(null, false)]
    public void ValidatesHexColors(string? value, bool expected)
    {
        Assert.Equal(expected, ConfigMigrator.IsHexColor(value));
    }
}
