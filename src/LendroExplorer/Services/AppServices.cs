using LendroExplorer.FileOps;
using LendroExplorer.Search;
using LendroExplorer.Settings;
using LendroExplorer.Shell;
using LendroExplorer.Themes;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Services;

public sealed class AppServices
{
    public AppServices(
        ConfigStore config,
        ViewStateStore viewStates,
        SessionStore sessions,
        ThemeService theme,
        ItemFactory factory,
        LocationService locations,
        LocationResolver resolver,
        ZipService zip,
        FileOperationService operations,
        UndoService undo,
        ClipboardService clipboard,
        PinService pins,
        ShellImageService images,
        Indexer indexer,
        SearchService search,
        ShellNewProvider shellNew,
        IDialogService dialogs)
    {
        Config = config;
        ViewStates = viewStates;
        Sessions = sessions;
        Theme = theme;
        Factory = factory;
        Locations = locations;
        Resolver = resolver;
        Zip = zip;
        Operations = operations;
        Undo = undo;
        Clipboard = clipboard;
        Pins = pins;
        Images = images;
        Indexer = indexer;
        Search = search;
        ShellNew = shellNew;
        Dialogs = dialogs;
        TabServices = new TabServices(locations, resolver, factory, config, viewStates, search, clipboard, operations, pins);
    }

    public ConfigStore Config { get; }

    public ViewStateStore ViewStates { get; }

    public SessionStore Sessions { get; }

    public ThemeService Theme { get; }

    public ItemFactory Factory { get; }

    public LocationService Locations { get; }

    public LocationResolver Resolver { get; }

    public ZipService Zip { get; }

    public FileOperationService Operations { get; }

    public UndoService Undo { get; }

    public ClipboardService Clipboard { get; }

    public PinService Pins { get; }

    public ShellImageService Images { get; }

    public Indexer Indexer { get; }

    public SearchService Search { get; }

    public ShellNewProvider ShellNew { get; }

    public IDialogService Dialogs { get; }

    public TabServices TabServices { get; }
}
