using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using LendroExplorer.Core.Paths;
using LendroExplorer.Core.Settings;
using LendroExplorer.Services;
using LendroExplorer.Shell;

namespace LendroExplorer.ViewModels;

public enum UiRequest
{
    FocusAddress,
    FocusSearch,
    FocusGlobalSearch,
    FocusList,
    SelectAll,
    SelectNone,
    InvertSelection,
    ToggleFullScreen,
    BeginRename,
    OpenPalette,
    CloseWindow,
    NewWindow
}

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private static readonly ViewMode[] ZoomOrder =
    [
        ViewMode.Tiles,
        ViewMode.Details,
        ViewMode.List,
        ViewMode.IconsSmall,
        ViewMode.IconsMedium,
        ViewMode.IconsLarge,
        ViewMode.IconsExtraLarge
    ];

    private readonly AppServices _services;
    private readonly Dictionary<string, AppCommand> _commands = new(StringComparer.Ordinal);
    private CancellationTokenSource? _toastCancellation;

    public MainViewModel(AppServices services)
    {
        _services = services;
        Sidebar = new SidebarViewModel(services, this);
        Preview = new PreviewViewModel(services);
        Palette = new CommandPaletteViewModel(this, services);
        IsPreviewVisible = services.Config.Current.Behavior.PreviewPane;
        RegisterCommands();
        services.Config.Changed += OnConfigChanged;
        services.Undo.Changed += OnUndoChanged;
    }

    public event EventHandler<UiRequest>? UiRequested;

    public event EventHandler? SessionChanged;

    public AppServices Services => _services;

    public ObservableCollection<TabViewModel> Tabs { get; } = [];

    public SidebarViewModel Sidebar { get; }

    public PreviewViewModel Preview { get; }

    public CommandPaletteViewModel Palette { get; }

    public IReadOnlyCollection<AppCommand> Commands => _commands.Values;

    public nint Owner { get; set; }

    [ObservableProperty]
    public partial TabViewModel? SelectedTab { get; set; }

    [ObservableProperty]
    public partial bool IsPreviewVisible { get; set; }

    [ObservableProperty]
    public partial string? ToastText { get; private set; }

    [ObservableProperty]
    public partial bool IsToastError { get; private set; }

    [ObservableProperty]
    public partial string IndexStatusText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanUndo { get; private set; }

    public AppCommand this[string id] => _commands[id];

    public AppCommand Command(string id) => _commands[id];

    public TabViewModel AddTab(Location location, bool select = true, int index = -1)
    {
        var tab = new TabViewModel(_services.TabServices, location) { Owner = Owner };
        tab.ErrorRaised += OnTabError;
        tab.PropertyChanged += OnTabPropertyChanged;
        if (index < 0 || index > Tabs.Count)
        {
            Tabs.Add(tab);
        }
        else
        {
            Tabs.Insert(index, tab);
        }

        if (select || SelectedTab is null)
        {
            SelectedTab = tab;
        }

        _ = tab.NavigateAsync(location);
        SessionChanged?.Invoke(this, EventArgs.Empty);
        return tab;
    }

    public void CloseTab(TabViewModel tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        if (Tabs.Count == 1)
        {
            UiRequested?.Invoke(this, UiRequest.CloseWindow);
            return;
        }

        tab.ErrorRaised -= OnTabError;
        tab.PropertyChanged -= OnTabPropertyChanged;
        Tabs.RemoveAt(index);
        if (ReferenceEquals(SelectedTab, tab) || SelectedTab is null)
        {
            SelectedTab = Tabs[Math.Min(index, Tabs.Count - 1)];
        }

        tab.Dispose();
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void MoveTab(TabViewModel tab, int newIndex)
    {
        var oldIndex = Tabs.IndexOf(tab);
        if (oldIndex < 0 || newIndex < 0 || newIndex >= Tabs.Count || oldIndex == newIndex)
        {
            return;
        }

        Tabs.Move(oldIndex, newIndex);
        SelectedTab = tab;
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task NavigateAsync(Location location, bool newTab = false)
    {
        if (newTab || SelectedTab is null)
        {
            AddTab(location, select: !newTab || SelectedTab is null, index: SelectedTab is null ? -1 : Tabs.IndexOf(SelectedTab) + 1);
            return Task.CompletedTask;
        }

        return SelectedTab.NavigateAsync(location);
    }

    public Task NavigateToInputAsync(string input)
    {
        return SelectedTab?.NavigateToInputAsync(input) ?? Task.CompletedTask;
    }

    public void ShowToast(string message, bool error = false)
    {
        _toastCancellation?.Cancel();
        _toastCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _toastCancellation = cancellation;
        ToastText = message;
        IsToastError = error;
        _ = HideToastAsync(cancellation.Token, error ? 6000 : 3200);
    }

    public void SetIndexStatus(string text)
    {
        IndexStatusText = text;
    }

    public IReadOnlyList<string> SessionKeys() => Tabs.Select(tab => tab.Current.Key).ToList();

    public int SelectedIndex => SelectedTab is null ? 0 : Math.Max(0, Tabs.IndexOf(SelectedTab));

    public void Request(UiRequest request) => UiRequested?.Invoke(this, request);

    public void Dispose()
    {
        _services.Config.Changed -= OnConfigChanged;
        _services.Undo.Changed -= OnUndoChanged;
        Sidebar.Dispose();
        Preview.Dispose();
        foreach (var tab in Tabs)
        {
            tab.ErrorRaised -= OnTabError;
            tab.PropertyChanged -= OnTabPropertyChanged;
            tab.Dispose();
        }

        Tabs.Clear();
        _toastCancellation?.Cancel();
        _toastCancellation?.Dispose();
    }

    public void ZoomView(int direction)
    {
        if (SelectedTab is not { } tab || tab.IsSettings)
        {
            return;
        }

        var index = Array.IndexOf(ZoomOrder, tab.View);
        if (index < 0)
        {
            index = 1;
        }

        var next = Math.Clamp(index + direction, 0, ZoomOrder.Length - 1);
        tab.View = ZoomOrder[next];
    }

    public void SetView(ViewMode mode)
    {
        if (SelectedTab is { IsSettings: false } tab)
        {
            tab.View = mode;
        }
    }

    public void SetGroup(Core.Grouping.GroupKind group)
    {
        if (SelectedTab is { IsSettings: false } tab)
        {
            tab.Group = group;
        }
    }

    public void SetSort(SortColumn column)
    {
        SelectedTab?.SetSort(column);
    }

    partial void OnSelectedTabChanged(TabViewModel? value)
    {
        Preview.Track(value);
        Sidebar.SyncSelection(value?.Current);
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnIsPreviewVisibleChanged(bool value)
    {
        if (_services.Config.Current.Behavior.PreviewPane != value)
        {
            _services.Config.Update(config => config.Behavior.PreviewPane = value);
        }

        Preview.IsActive = value;
    }

    private void OnTabPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not TabViewModel tab)
        {
            return;
        }

        if (e.PropertyName == nameof(TabViewModel.Current))
        {
            if (ReferenceEquals(tab, SelectedTab))
            {
                Sidebar.SyncSelection(tab.Current);
            }

            SessionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnTabError(object? sender, string message)
    {
        ShowToast(message, error: true);
    }

    private void OnConfigChanged(object? sender, EventArgs e)
    {
        var preview = _services.Config.Current.Behavior.PreviewPane;
        if (preview != IsPreviewVisible)
        {
            IsPreviewVisible = preview;
        }
    }

    private void OnUndoChanged(object? sender, EventArgs e)
    {
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => CanUndo = _services.Undo.CanUndo);
    }

    private async Task HideToastAsync(CancellationToken cancellationToken, int milliseconds)
    {
        try
        {
            await Task.Delay(milliseconds, cancellationToken).ConfigureAwait(true);
            ToastText = null;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Register(AppCommand command) => _commands[command.Id] = command;

    private bool HasTab(object? parameter) => SelectedTab is not null;

    private bool HasSelection(object? parameter) => SelectedTab is { Selection.Count: > 0 };

    private bool HasFileSystemSelection(object? parameter) => SelectedTab is { Selection.Count: > 0 } tab && tab.Selection.All(item => item.IsFileSystem);

    private bool CanWrite(object? parameter) => SelectedTab is { CanWriteHere: true };

    private void RegisterCommands()
    {
        Register(new AppCommand("nav.back", "Cmd_Back", "Alt+Left", "IconBack", _ => _ = SelectedTab?.GoBackAsync(), _ => SelectedTab?.CanGoBack == true));
        Register(new AppCommand("nav.forward", "Cmd_Forward", "Alt+Right", "IconForward", _ => _ = SelectedTab?.GoForwardAsync(), _ => SelectedTab?.CanGoForward == true));
        Register(new AppCommand("nav.up", "Cmd_Up", "Alt+Up", "IconUp", _ => _ = SelectedTab?.GoUpAsync(), _ => SelectedTab?.CanGoUp == true));
        Register(new AppCommand("nav.refresh", "Cmd_Refresh", "F5", "IconRefresh", _ => _ = SelectedTab?.RefreshAsync(), HasTab));
        Register(new AppCommand("nav.home", "Cmd_GoHome", null, "IconHome", _ => _ = NavigateAsync(Location.Home)));
        Register(new AppCommand("nav.thispc", "Cmd_GoThisPC", null, "IconThisPC", _ => _ = NavigateAsync(Location.ThisPC)));
        Register(new AppCommand("nav.downloads", "Cmd_GoDownloads", null, "IconDownload", _ =>
        {
            if (KnownFolders.GetPath(KnownFolders.Downloads) is { } downloads)
            {
                _ = NavigateAsync(Location.FileSystem(downloads));
            }
        }));
        Register(new AppCommand("nav.recyclebin", "Cmd_GoRecycleBin", null, "IconRecycleBin", _ => _ = NavigateAsync(Location.RecycleBin)));
        Register(new AppCommand("nav.settings", "Cmd_Settings", "Ctrl+Comma", "IconSettings", _ => OpenSettings()));
        Register(new AppCommand("nav.address", "Cmd_FocusAddress", "Alt+D", "IconLink", _ => Request(UiRequest.FocusAddress)));
        Register(new AppCommand("search.folder", "Cmd_SearchFolder", "Ctrl+F", "IconSearch", _ => Request(UiRequest.FocusSearch)));
        Register(new AppCommand("search.global", "Cmd_SearchGlobal", "Ctrl+Shift+F", "IconSearch", _ => Request(UiRequest.FocusGlobalSearch)));

        Register(new AppCommand("tab.new", "Cmd_NewTab", "Ctrl+T", "IconNewTab", _ => AddTab(StartLocation())));
        Register(new AppCommand("tab.close", "Cmd_CloseTab", "Ctrl+W", "IconClose", parameter => CloseTab(parameter as TabViewModel ?? SelectedTab!), _ => SelectedTab is not null));
        Register(new AppCommand("tab.duplicate", "Cmd_DuplicateTab", null, "IconCopy", parameter =>
        {
            if ((parameter as TabViewModel ?? SelectedTab) is { } tab)
            {
                AddTab(tab.Current, true, Tabs.IndexOf(tab) + 1);
            }
        }, HasTab));
        Register(new AppCommand("tab.closeothers", "Cmd_CloseOtherTabs", null, null, parameter =>
        {
            var keep = parameter as TabViewModel ?? SelectedTab;
            foreach (var tab in Tabs.Where(tab => !ReferenceEquals(tab, keep)).ToList())
            {
                CloseTab(tab);
            }
        }, _ => Tabs.Count > 1));
        Register(new AppCommand("tab.next", "Cmd_NextTab", "Ctrl+Tab", null, _ => CycleTab(1), _ => Tabs.Count > 1));
        Register(new AppCommand("tab.previous", "Cmd_PreviousTab", "Ctrl+Shift+Tab", null, _ => CycleTab(-1), _ => Tabs.Count > 1));
        Register(new AppCommand("window.new", "Cmd_NewWindow", "Ctrl+N", "IconOpen", _ => Request(UiRequest.NewWindow)));
        Register(new AppCommand("window.fullscreen", "Cmd_FullScreen", "F11", "IconMaximize", _ => Request(UiRequest.ToggleFullScreen)));
        Register(new AppCommand("palette.open", "Cmd_CommandPalette", "Ctrl+K", "IconCommand", _ => Request(UiRequest.OpenPalette), inPalette: false));

        Register(new AppCommand("view.preview", "Cmd_TogglePreview", "Alt+P", "IconPreview", _ => IsPreviewVisible = !IsPreviewVisible));
        Register(new AppCommand("view.hidden", "Cmd_ToggleHidden", null, "IconView", _ => ToggleBehavior(behavior => behavior.ShowHidden = !behavior.ShowHidden)));
        Register(new AppCommand("view.extensions", "Cmd_ToggleExtensions", null, "IconFile", _ => ToggleBehavior(behavior => behavior.ShowExtensions = !behavior.ShowExtensions)));
        Register(new AppCommand("view.details", "View_Details", "Ctrl+Shift+6", "IconDetails", _ => SetView(ViewMode.Details)));
        Register(new AppCommand("view.list", "View_List", "Ctrl+Shift+5", "IconList", _ => SetView(ViewMode.List)));
        Register(new AppCommand("view.tiles", "View_Tiles", "Ctrl+Shift+7", "IconTiles", _ => SetView(ViewMode.Tiles)));
        Register(new AppCommand("view.iconssmall", "View_IconsSmall", "Ctrl+Shift+4", "IconView", _ => SetView(ViewMode.IconsSmall)));
        Register(new AppCommand("view.iconsmedium", "View_IconsMedium", "Ctrl+Shift+3", "IconView", _ => SetView(ViewMode.IconsMedium)));
        Register(new AppCommand("view.iconslarge", "View_IconsLarge", "Ctrl+Shift+2", "IconGallery", _ => SetView(ViewMode.IconsLarge)));
        Register(new AppCommand("view.iconsxl", "View_IconsExtraLarge", "Ctrl+Shift+1", "IconGallery", _ => SetView(ViewMode.IconsExtraLarge)));
        Register(new AppCommand("view.zoomin", "Cmd_ZoomIn", "Ctrl+Wheel", null, _ => ZoomView(1), inPalette: false));
        Register(new AppCommand("view.zoomout", "Cmd_ZoomOut", "Ctrl+Wheel", null, _ => ZoomView(-1), inPalette: false));

        RegisterFileCommands();
    }

    private void CycleTab(int direction)
    {
        if (Tabs.Count == 0)
        {
            return;
        }

        var index = SelectedTab is null ? 0 : Tabs.IndexOf(SelectedTab);
        SelectedTab = Tabs[(index + direction + Tabs.Count) % Tabs.Count];
    }

    private void ToggleBehavior(Action<BehaviorSettings> toggle)
    {
        _services.Config.Update(config => toggle(config.Behavior));
    }

    public void OpenSettings()
    {
        var existing = Tabs.FirstOrDefault(tab => tab.IsSettings);
        if (existing is not null)
        {
            SelectedTab = existing;
            return;
        }

        AddTab(Location.Settings);
    }

    public Location StartLocation() => StartLocationFor(_services.Config.Current);

    public static Location StartLocationFor(AppConfig config)
    {
        var behavior = config.Behavior;
        switch (behavior.StartLocation)
        {
            case StartLocationKind.ThisPC:
                return Location.ThisPC;
            case StartLocationKind.Downloads:
                return KnownFolders.GetPath(KnownFolders.Downloads) is { } downloads ? Location.FileSystem(downloads) : Location.Home;
            case StartLocationKind.Custom when behavior.CustomStartPath is { Length: > 0 } custom:
                var expanded = Environment.ExpandEnvironmentVariables(custom);
                return Directory.Exists(expanded) ? Location.FileSystem(expanded) : Location.Home;
            default:
                return Location.Home;
        }
    }

    internal static string ParentOf(string path) => PathText.GetParent(path) ?? path;
}
