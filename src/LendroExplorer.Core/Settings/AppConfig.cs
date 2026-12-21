using LendroExplorer.Core.Grouping;

namespace LendroExplorer.Core.Settings;

public enum ThemeId
{
    Nebula,
    AmethystLight,
    Midnight,
    Mono
}

public enum BackdropKind
{
    Mica,
    Acrylic,
    Solid
}

public enum DensityLevel
{
    Compact,
    Normal,
    Comfortable
}

public enum StartLocationKind
{
    Home,
    ThisPC,
    Downloads,
    Custom
}

public enum ViewMode
{
    Details,
    List,
    Tiles,
    IconsSmall,
    IconsMedium,
    IconsLarge,
    IconsExtraLarge
}

public enum SortColumn
{
    Name,
    Modified,
    Type,
    Size,
    Created,
    Location,
    Relevance
}

public enum ThrottleLevel
{
    Gentle,
    Balanced,
    Fast
}

public sealed class AppConfig
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public string Language { get; set; } = "es";

    public AppearanceSettings Appearance { get; set; } = new();

    public BehaviorSettings Behavior { get; set; } = new();

    public SearchSettings Search { get; set; } = new();

    public IntegrationSettings Integration { get; set; } = new();

    public List<string> Pins { get; set; } = [];

    public DetailsColumnSettings Columns { get; set; } = new();
}

public sealed class AppearanceSettings
{
    public ThemeId Theme { get; set; } = ThemeId.Nebula;

    public string? AccentColor { get; set; }

    public BackdropKind Backdrop { get; set; } = BackdropKind.Mica;

    public int CornerRadius { get; set; } = 8;

    public DensityLevel Density { get; set; } = DensityLevel.Normal;

    public double FontScale { get; set; } = 1.0;

    public bool Animations { get; set; } = true;
}

public sealed class BehaviorSettings
{
    public StartLocationKind StartLocation { get; set; } = StartLocationKind.Home;

    public string? CustomStartPath { get; set; }

    public ViewMode DefaultView { get; set; } = ViewMode.Details;

    public bool ShowHidden { get; set; }

    public bool ShowProtectedSystemFiles { get; set; }

    public bool ShowExtensions { get; set; } = true;

    public bool GroupByDate { get; set; } = true;

    public bool ConfirmDelete { get; set; } = true;

    public bool PreviewPane { get; set; }

    public bool RestoreSession { get; set; } = true;

    public bool ShowThumbnails { get; set; } = true;
}

public sealed class SearchSettings
{
    public bool IndexingEnabled { get; set; } = true;

    public List<string> Roots { get; set; } = [];

    public List<string> Exclusions { get; set; } = [];

    public ThrottleLevel Throttle { get; set; } = ThrottleLevel.Balanced;
}

public sealed class IntegrationSettings
{
    public bool StartMenuShortcut { get; set; } = true;

    public bool DesktopShortcut { get; set; }

    public bool FolderContextMenu { get; set; }

    public bool StartWithWindows { get; set; }

    public bool GlobalHotkey { get; set; }

    public bool DefaultFileManager { get; set; }
}

public sealed class DetailsColumnSettings
{
    public List<string> Order { get; set; } = [];

    public Dictionary<string, double> Widths { get; set; } = [];

    public List<string> Hidden { get; set; } = [];
}

public sealed class FolderViewState
{
    public ViewMode View { get; set; }

    public SortColumn Sort { get; set; } = SortColumn.Name;

    public bool Descending { get; set; }

    public GroupKind Group { get; set; }
}
