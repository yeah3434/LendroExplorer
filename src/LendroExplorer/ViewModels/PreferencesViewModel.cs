using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LendroExplorer.Core.Formatting;
using LendroExplorer.Core.Settings;
using LendroExplorer.Localization;
using LendroExplorer.Search;
using LendroExplorer.Services;
using LendroExplorer.Settings;
using LendroExplorer.Setup;
using LendroExplorer.Themes;

namespace LendroExplorer.ViewModels;

public sealed record ShortcutRow(string Title, string Gesture);

public sealed record ShortcutGroup(string Title, IReadOnlyList<ShortcutRow> Rows);

public sealed partial class PreferencesViewModel : ObservableObject
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ThemeId, ResourceDictionary> ThemeDictionaries = new();
    private static readonly string[] AccentPresets = ["#8B5CF6", "#6366F1", "#3B82F6", "#0EA5E9", "#14B8A6", "#22C55E", "#F59E0B", "#F97316", "#F43F5E", "#EC4899"];

    private readonly ConfigStore _store;
    private readonly ThemeService _theme;
    private readonly AppConfig? _draft;
    private readonly Indexer? _indexer;
    private readonly IndexDatabase? _database;
    private readonly SemaphoreSlim _integrationGate = new(1, 1);
    private readonly List<OptionItem> _allOptions = [];
    private List<AppCommand> _commands = [];
    private bool _released;

    public PreferencesViewModel(ConfigStore store, ThemeService theme, AppConfig? draft = null, Indexer? indexer = null, IndexDatabase? database = null)
    {
        _store = store;
        _theme = theme;
        _draft = draft;
        _indexer = indexer;
        _database = database;

        Languages = Options(("es", "Lang_Spanish"), ("en", "Lang_English"));
        Themes = new ObservableCollection<OptionItem>(Enum.GetValues<ThemeId>().Select(id => Track(new OptionItem(id, "Theme_" + id, preview: BuildPreview(id)))));
        Backdrops = Options((BackdropKind.Mica, "Backdrop_Mica"), (BackdropKind.Acrylic, "Backdrop_Acrylic"), (BackdropKind.Solid, "Backdrop_Solid"));
        Densities = Options((DensityLevel.Compact, "Density_Compact"), (DensityLevel.Normal, "Density_Normal"), (DensityLevel.Comfortable, "Density_Comfortable"));
        StartLocations = Options((StartLocationKind.Home, "Start_Home"), (StartLocationKind.ThisPC, "Start_ThisPC"), (StartLocationKind.Downloads, "Start_Downloads"), (StartLocationKind.Custom, "Start_Custom"));
        Views = Options(
            (ViewMode.Details, "View_Details"),
            (ViewMode.List, "View_List"),
            (ViewMode.Tiles, "View_Tiles"),
            (ViewMode.IconsSmall, "View_IconsSmall"),
            (ViewMode.IconsMedium, "View_IconsMedium"),
            (ViewMode.IconsLarge, "View_IconsLarge"),
            (ViewMode.IconsExtraLarge, "View_IconsExtraLarge"));
        Throttles = Options((ThrottleLevel.Gentle, "Throttle_Gentle"), (ThrottleLevel.Balanced, "Throttle_Balanced"), (ThrottleLevel.Fast, "Throttle_Fast"));
        Accents = new ObservableCollection<OptionItem>(AccentPresets.Select(hex => Track(new OptionItem(hex, hex, swatch: BrushFor(hex), localized: false))));
        Accents.Insert(0, Track(new OptionItem(string.Empty, "Settings_AccentTheme", swatch: ThemeAccent(Config.Appearance.Theme))));
        Roots = new ObservableCollection<string>(Config.Search.Roots);

        Loc.Instance.LanguageChanged += OnLanguageChanged;
        if (_indexer is not null)
        {
            _indexer.StatusChanged += OnIndexStatusChanged;
        }

        if (IsLive)
        {
            _store.Changed += OnStoreChanged;
        }
    }

    public event EventHandler? Changed;

    public event EventHandler<string>? Notification;

    public event EventHandler<string>? OpenFolderRequested;

    public bool IsLive => _draft is null;

    public AppConfig Config => _draft ?? _store.Current;

    public ObservableCollection<OptionItem> Languages { get; }

    public ObservableCollection<OptionItem> Themes { get; }

    public ObservableCollection<OptionItem> Accents { get; }

    public ObservableCollection<OptionItem> Backdrops { get; }

    public ObservableCollection<OptionItem> Densities { get; }

    public ObservableCollection<OptionItem> StartLocations { get; }

    public ObservableCollection<OptionItem> Views { get; }

    public ObservableCollection<OptionItem> Throttles { get; }

    public ObservableCollection<string> Roots { get; }

    public ObservableCollection<ShortcutGroup> Shortcuts { get; } = [];

    public bool BackdropSupported => Environment.OSVersion.Version.Build >= 22621;

    public bool IsInstalled => InstallationState.IsInstalled;

    public bool IntegrationEditable => !IsLive || IsInstalled;

    public string VersionText => Loc.Format("Settings_Version", AppPaths.Version);

    public string ConfigDirectory => AppPaths.ConfigDirectory;

    public string DataDirectory => AppPaths.DataDirectory;

    public string InstallDirectory => AppPaths.InstallDirectory;

    public string Language
    {
        get => Config.Language;
        set
        {
            if (value == Config.Language)
            {
                return;
            }

            Set(config => config.Language = value);
            if (!IsLive)
            {
                Loc.Instance.SetLanguage(value);
            }
        }
    }

    public ThemeId Theme
    {
        get => Config.Appearance.Theme;
        set
        {
            SetAppearance(config => config.Appearance.Theme = value);
            if (Accents.Count > 0)
            {
                var replacement = Track(new OptionItem(string.Empty, "Settings_AccentTheme", swatch: ThemeAccent(value)));
                Accents[0] = replacement;
            }
        }
    }

    public string AccentColor
    {
        get => Config.Appearance.AccentColor ?? string.Empty;
        set
        {
            SetAppearance(config => config.Appearance.AccentColor = string.IsNullOrEmpty(value) ? null : value);
            OnPropertyChanged(nameof(AccentText));
        }
    }

    public string AccentText
    {
        get => Config.Appearance.AccentColor ?? string.Empty;
        set
        {
            var text = value.Trim();
            if (text.Length == 0)
            {
                AccentColor = string.Empty;
                return;
            }

            if (!text.StartsWith('#'))
            {
                text = "#" + text;
            }

            if (ThemeService.TryParseColor(text, out var color))
            {
                AccentColor = ThemeService.ToHex(color);
            }
        }
    }

    public BackdropKind Backdrop
    {
        get => Config.Appearance.Backdrop;
        set => SetAppearance(config => config.Appearance.Backdrop = value);
    }

    public double CornerRadius
    {
        get => Config.Appearance.CornerRadius;
        set
        {
            var radius = (int)Math.Round(Math.Clamp(value, 0, 16));
            if (radius != Config.Appearance.CornerRadius)
            {
                SetAppearance(config => config.Appearance.CornerRadius = radius);
                OnPropertyChanged(nameof(CornerRadiusText));
            }
        }
    }

    public string CornerRadiusText => Config.Appearance.CornerRadius.ToString(CultureInfo.CurrentCulture) + " px";

    public DensityLevel Density
    {
        get => Config.Appearance.Density;
        set => SetAppearance(config => config.Appearance.Density = value);
    }

    public double FontScale
    {
        get => Config.Appearance.FontScale;
        set
        {
            var scale = Math.Round(Math.Clamp(value, 0.85, 1.4) * 20) / 20;
            if (Math.Abs(scale - Config.Appearance.FontScale) > 0.001)
            {
                SetAppearance(config => config.Appearance.FontScale = scale);
                OnPropertyChanged(nameof(FontScaleText));
            }
        }
    }

    public string FontScaleText => Config.Appearance.FontScale.ToString("P0", CultureInfo.CurrentCulture);

    public bool Animations
    {
        get => Config.Appearance.Animations;
        set => SetAppearance(config => config.Appearance.Animations = value);
    }

    public StartLocationKind StartLocation
    {
        get => Config.Behavior.StartLocation;
        set
        {
            Set(config => config.Behavior.StartLocation = value);
            OnPropertyChanged(nameof(IsCustomStart));
        }
    }

    public bool IsCustomStart => Config.Behavior.StartLocation == StartLocationKind.Custom;

    public string CustomStartPath
    {
        get => Config.Behavior.CustomStartPath ?? string.Empty;
        set => Set(config => config.Behavior.CustomStartPath = string.IsNullOrWhiteSpace(value) ? null : value.Trim());
    }

    public ViewMode DefaultView
    {
        get => Config.Behavior.DefaultView;
        set => Set(config => config.Behavior.DefaultView = value);
    }

    public bool ShowHidden
    {
        get => Config.Behavior.ShowHidden;
        set => Set(config => config.Behavior.ShowHidden = value);
    }

    public bool ShowProtectedSystemFiles
    {
        get => Config.Behavior.ShowProtectedSystemFiles;
        set => Set(config => config.Behavior.ShowProtectedSystemFiles = value);
    }

    public bool ShowExtensions
    {
        get => Config.Behavior.ShowExtensions;
        set => Set(config => config.Behavior.ShowExtensions = value);
    }

    public bool GroupByDate
    {
        get => Config.Behavior.GroupByDate;
        set => Set(config => config.Behavior.GroupByDate = value);
    }

    public bool ConfirmDelete
    {
        get => Config.Behavior.ConfirmDelete;
        set => Set(config => config.Behavior.ConfirmDelete = value);
    }

    public bool PreviewPane
    {
        get => Config.Behavior.PreviewPane;
        set => Set(config => config.Behavior.PreviewPane = value);
    }

    public bool RestoreSession
    {
        get => Config.Behavior.RestoreSession;
        set => Set(config => config.Behavior.RestoreSession = value);
    }

    public bool ShowThumbnails
    {
        get => Config.Behavior.ShowThumbnails;
        set => Set(config => config.Behavior.ShowThumbnails = value);
    }

    public bool IndexingEnabled
    {
        get => Config.Search.IndexingEnabled;
        set => Set(config => config.Search.IndexingEnabled = value);
    }

    public ThrottleLevel Throttle
    {
        get => Config.Search.Throttle;
        set => Set(config => config.Search.Throttle = value);
    }

    public string ExclusionsText
    {
        get => string.Join(Environment.NewLine, Config.Search.Exclusions);
        set
        {
            var lines = value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (!lines.SequenceEqual(Config.Search.Exclusions, StringComparer.OrdinalIgnoreCase))
            {
                Set(config => config.Search.Exclusions = lines);
            }
        }
    }

    public string IndexInfoText
    {
        get
        {
            if (_indexer is null || _database is null)
            {
                return string.Empty;
            }

            var count = _indexer.Count.ToString("N0", CultureInfo.CurrentCulture);
            var size = ByteSizeFormatter.Format(_database.FileSizeBytes, CultureInfo.CurrentCulture);
            var state = _indexer.State switch
            {
                IndexState.Disabled => Loc.Get("Search_IndexDisabled"),
                _ when !_indexer.IsComplete => Loc.Format("Status_Indexing", count),
                _ => Loc.Format("Status_IndexReady", count)
            };
            return state + "  ·  " + Loc.Format("Settings_IndexInfo", count, size);
        }
    }

    public bool StartMenuShortcut
    {
        get => Config.Integration.StartMenuShortcut;
        set => SetIntegration(config => config.Integration.StartMenuShortcut = value);
    }

    public bool DesktopShortcut
    {
        get => Config.Integration.DesktopShortcut;
        set => SetIntegration(config => config.Integration.DesktopShortcut = value);
    }

    public bool FolderContextMenu
    {
        get => Config.Integration.FolderContextMenu;
        set => SetIntegration(config => config.Integration.FolderContextMenu = value);
    }

    public bool StartWithWindows
    {
        get => Config.Integration.StartWithWindows;
        set => SetIntegration(config => config.Integration.StartWithWindows = value);
    }

    public bool GlobalHotkey
    {
        get => Config.Integration.GlobalHotkey;
        set => SetIntegration(config => config.Integration.GlobalHotkey = value);
    }

    public bool DefaultFileManager
    {
        get => Config.Integration.DefaultFileManager;
        set => SetIntegration(config => config.Integration.DefaultFileManager = value);
    }

    public void LoadShortcuts(IEnumerable<AppCommand> commands)
    {
        _commands = commands.ToList();
        Shortcuts.Clear();
        foreach (var group in _commands.Where(command => command.Gesture.Length > 0).GroupBy(command => SectionOrder(command.Id)).OrderBy(group => group.Key))
        {
            var rows = group
                .GroupBy(command => command.Title, StringComparer.CurrentCulture)
                .Select(same => new ShortcutRow(same.Key, string.Join("  /  ", same.Select(command => command.GestureDisplay).Distinct())))
                .OrderBy(row => row.Title, StringComparer.CurrentCulture)
                .ToList();
            Shortcuts.Add(new ShortcutGroup(Loc.Get(SectionKey(group.Key)), rows));
        }
    }

    public void Release()
    {
        if (_released)
        {
            return;
        }

        _released = true;
        Loc.Instance.LanguageChanged -= OnLanguageChanged;
        if (_indexer is not null)
        {
            _indexer.StatusChanged -= OnIndexStatusChanged;
        }

        if (IsLive)
        {
            _store.Changed -= OnStoreChanged;
        }
    }

    [RelayCommand]
    private void AddRoot()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = true, Title = Loc.Get("Settings_IndexRoots") };
        if (dialog.ShowDialog(Application.Current?.MainWindow) != true)
        {
            return;
        }

        foreach (var folder in dialog.FolderNames)
        {
            if (!Roots.Contains(folder, StringComparer.OrdinalIgnoreCase))
            {
                Roots.Add(folder);
            }
        }

        CommitRoots();
    }

    [RelayCommand]
    private void RemoveRoot(string? root)
    {
        if (root is not null && Roots.Remove(root))
        {
            CommitRoots();
        }
    }

    [RelayCommand]
    private void ResetRoots()
    {
        Roots.Clear();
        foreach (var root in DefaultConfigFactory.DefaultRoots())
        {
            Roots.Add(root);
        }

        CommitRoots();
        var defaults = DefaultConfigFactory.DefaultExclusions();
        Set(config => config.Search.Exclusions = defaults, nameof(ExclusionsText));
    }

    [RelayCommand]
    private void BrowseStartFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.Get("Start_Custom") };
        if (!string.IsNullOrEmpty(CustomStartPath))
        {
            dialog.InitialDirectory = CustomStartPath;
        }

        if (dialog.ShowDialog(Application.Current?.MainWindow) == true)
        {
            CustomStartPath = dialog.FolderName;
            OnPropertyChanged(nameof(CustomStartPath));
        }
    }

    [RelayCommand]
    private void RebuildIndex()
    {
        if (_indexer is { } indexer)
        {
            _ = Task.Run(indexer.Rebuild);
        }
    }

    [RelayCommand]
    private void OpenConfigFolder() => OpenFolderRequested?.Invoke(this, AppPaths.ConfigDirectory);

    [RelayCommand]
    private void OpenDataFolder() => OpenFolderRequested?.Invoke(this, AppPaths.DataDirectory);

    [RelayCommand]
    private void Repair()
    {
        if (!Installer.LaunchInstalled("--repair"))
        {
            Notification?.Invoke(this, Loc.Get("Uninstall_NotInstalled"));
        }
    }

    [RelayCommand]
    private void Uninstall()
    {
        if (!Installer.LaunchInstalled("--uninstall"))
        {
            Notification?.Invoke(this, Loc.Get("Uninstall_NotInstalled"));
        }
    }

    [RelayCommand]
    private void ResetAll()
    {
        var defaults = DefaultConfigFactory.Create();
        Set(config =>
        {
            config.Appearance = defaults.Appearance;
            config.Behavior = defaults.Behavior;
            config.Search = defaults.Search;
            config.Columns = defaults.Columns;
        }, string.Empty);
        if (_draft is not null)
        {
            _theme.Apply(_draft.Appearance);
        }

        Roots.Clear();
        foreach (var root in Config.Search.Roots)
        {
            Roots.Add(root);
        }
    }

    [RelayCommand]
    private void ResetAppearance()
    {
        var defaults = new AppearanceSettings();
        SetAppearance(config => config.Appearance = defaults);
        RaiseAll();
    }

    private static Brush BrushFor(string hex)
    {
        var brush = ThemeService.TryParseColor(hex, out var color) ? new SolidColorBrush(color) : new SolidColorBrush(Colors.Transparent);
        brush.Freeze();
        return brush;
    }

    private static Brush ThemeAccent(ThemeId id)
    {
        return ThemeDictionaries.GetOrAdd(id, ThemeService.LoadTheme)["AccentBrush"] as Brush ?? Brushes.Transparent;
    }

    private static ThemePreview BuildPreview(ThemeId id)
    {
        var dictionary = ThemeDictionaries.GetOrAdd(id, ThemeService.LoadTheme);
        Brush Get(string key) => dictionary[key] as Brush ?? Brushes.Transparent;
        return new ThemePreview(Get("AppGradientBrush"), Get("SidebarBrush"), Get("SurfaceBrush"), Get("AccentBrush"), Get("TextBrush"), Get("TextSecondaryBrush"));
    }

    private static int SectionOrder(string id) => id.StartsWith("file.", StringComparison.Ordinal) ? 1 : id.StartsWith("nav.", StringComparison.Ordinal) || id.StartsWith("search.", StringComparison.Ordinal) ? 0 : 2;

    private static string SectionKey(int section) => section switch
    {
        0 => "Key_Section_Navigation",
        1 => "Key_Section_Files",
        _ => "Key_Section_Window"
    };

    private ObservableCollection<OptionItem> Options(params (object Value, string Key)[] options)
    {
        return new ObservableCollection<OptionItem>(options.Select(option => Track(new OptionItem(option.Value, option.Key))));
    }

    private OptionItem Track(OptionItem option)
    {
        _allOptions.Add(option);
        return option;
    }

    private void CommitRoots()
    {
        var roots = Roots.ToList();
        Set(config => config.Search.Roots = roots, nameof(Roots));
    }

    private void Set(Action<AppConfig> change, [CallerMemberName] string? property = null)
    {
        if (_draft is null)
        {
            _store.Update(change);
        }
        else
        {
            change(_draft);
        }

        OnPropertyChanged(property);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SetAppearance(Action<AppConfig> change, [CallerMemberName] string? property = null)
    {
        Set(change, property);
        if (_draft is not null)
        {
            _theme.Apply(_draft.Appearance);
        }
    }

    private void SetIntegration(Action<AppConfig> change, [CallerMemberName] string? property = null)
    {
        Set(change, property);
        if (_draft is null && IsInstalled)
        {
            _ = ApplyIntegrationAsync(ConfigStore.Clone(_store.Current).Integration);
        }
    }

    private async Task ApplyIntegrationAsync(IntegrationSettings settings)
    {
        await _integrationGate.WaitAsync().ConfigureAwait(true);
        try
        {
            await Task.Run(() => Installer.ApplyIntegration(settings)).ConfigureAwait(true);
            Notification?.Invoke(this, Loc.Get("Settings_IntegrationApplied"));
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppLog.Error("No se pudo aplicar la integración", exception);
            Notification?.Invoke(this, exception.Message);
        }
        finally
        {
            _integrationGate.Release();
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        foreach (var option in _allOptions)
        {
            option.Refresh();
        }

        OnPropertyChanged(nameof(VersionText));
        OnPropertyChanged(nameof(IndexInfoText));
        if (_commands.Count > 0)
        {
            LoadShortcuts(_commands);
        }

        OnPropertyChanged(nameof(FontScaleText));
        OnPropertyChanged(nameof(CornerRadiusText));
    }

    private void OnIndexStatusChanged(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher.InvokeAsync(() => OnPropertyChanged(nameof(IndexInfoText)));
    }

    private void OnStoreChanged(object? sender, EventArgs e)
    {
        if (Application.Current?.Dispatcher.CheckAccess() == false)
        {
            Application.Current.Dispatcher.InvokeAsync(() => OnStoreChanged(sender, e));
            return;
        }

        OnPropertyChanged(nameof(ShowHidden));
        OnPropertyChanged(nameof(ShowExtensions));
        OnPropertyChanged(nameof(PreviewPane));
        OnPropertyChanged(nameof(ConfirmDelete));
    }

    private void RaiseAll()
    {
        OnPropertyChanged(string.Empty);
    }
}
