using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using LendroExplorer.Core.Settings;
using LendroExplorer.Core.Startup;
using LendroExplorer.FileOps;
using LendroExplorer.Localization;
using LendroExplorer.Search;
using LendroExplorer.Services;
using LendroExplorer.Settings;
using LendroExplorer.Setup;
using LendroExplorer.Shell;
using LendroExplorer.Themes;
using LendroExplorer.ViewModels;
using LendroExplorer.Views;
using LendroExplorer.Views.Controls;
using Microsoft.Extensions.DependencyInjection;

namespace LendroExplorer.App;

public sealed class AppHost : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly StartupRequest _request;
    private readonly bool _installed;
    private readonly LendroApplication _application;
    private SingleInstance? _instance;
    private BackgroundHost? _background;
    private WindowManager? _windows;
    private string _appearanceSignature = string.Empty;
    private string _behaviorSignature = string.Empty;
    private string _language = string.Empty;
    private DateTime _lastErrorShown = DateTime.MinValue;
    private bool _resident;
    private static readonly TimeSpan RepeatedErrorWindow = TimeSpan.FromSeconds(10);
    private bool _shuttingDown;
    private string? _lastErrorSignature;
    private DateTime _lastErrorAt;
    private int _suppressedErrors;

    private AppHost(StartupRequest request, bool installed, SingleInstance? instance)
    {
        _request = request;
        _installed = installed;
        _instance = instance;
        _application = new LendroApplication();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(_application.Dispatcher));
        _provider = BuildServices();
    }

    public static int Run(string[] args)
    {
        var manifest = InstallationState.Load();
        var installed = manifest is not null;
        if (installed)
        {
            AppLog.Directory = AppPaths.LogDirectory;
        }

        AppLog.Info("Inicio " + AppPaths.Version + " · " + string.Join(' ', args));
        var request = StartupModeResolver.Resolve(args, installed, AppPaths.CurrentExecutable, manifest?.ExecutablePath);
        SingleInstance? instance = null;
        if (request.Mode is StartupMode.Explorer or StartupMode.Background)
        {
            instance = SingleInstance.TryAcquire();
            if (instance is null)
            {
                var message = request.Mode == StartupMode.Background
                    ? null
                    : request.Path is null ? new InstanceMessage(SingleInstance.ActivateCommand, null) : new InstanceMessage(SingleInstance.OpenCommand, request.Path);
                if (message is null || SingleInstance.Send(message))
                {
                    return 0;
                }

                AppLog.Warn("La instancia existente no respondió; se abre una nueva");
            }
        }

        using var host = new AppHost(request, installed, instance);
        var code = host.Start();
        Installer.FlushPendingCleanup();
        return code;
    }

    public void Dispose()
    {
        _background?.Dispose();
        _instance?.Dispose();
        _provider.Dispose();
    }

    private static ServiceProvider BuildServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ConfigStore>();
        services.AddSingleton<ViewStateStore>();
        services.AddSingleton<SessionStore>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<ItemFactory>();
        services.AddSingleton<ZipService>();
        services.AddSingleton<LocationService>();
        services.AddSingleton<LocationResolver>();
        services.AddSingleton<FileOperationService>();
        services.AddSingleton<UndoService>();
        services.AddSingleton<ClipboardService>();
        services.AddSingleton<PinService>();
        services.AddSingleton<ShellImageService>();
        services.AddSingleton(_ => new IndexDatabase(AppPaths.IndexDatabase));
        services.AddSingleton<Indexer>();
        services.AddSingleton<SearchService>();
        services.AddSingleton<ShellNewProvider>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<AppServices>();
        services.AddSingleton<WindowManager>();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
    }

    private int Start()
    {
        InstallExceptionHandlers();
        var config = _provider.GetRequiredService<ConfigStore>();
        var persistent = _installed && _request.Mode is not StartupMode.Setup;
        config.PersistenceEnabled = persistent;
        _provider.GetRequiredService<SessionStore>().PersistenceEnabled = persistent;
        _provider.GetRequiredService<ViewStateStore>().PersistenceEnabled = persistent;
        var status = config.Load();
        if (status == ConfigLoadStatus.NewerSchema)
        {
            config.PersistenceEnabled = false;
        }

        if (!_installed && _request.Mode is StartupMode.Explorer or StartupMode.Background)
        {
            config.Current.Search.IndexingEnabled = false;
        }

        var theme = _provider.GetRequiredService<ThemeService>();
        Loc.Instance.SetLanguage(config.Current.Language);
        theme.Apply(config.Current.Appearance);
        RememberSignatures(config.Current);

        switch (_request.Mode)
        {
            case StartupMode.Setup:
                ShowSetup(reconfigure: false);
                break;
            case StartupMode.Reconfigure:
                ShowSetup(reconfigure: true);
                break;
            case StartupMode.Maintenance:
                ShowMaintenance(_installed ? MaintenanceStart.Menu : MaintenanceStart.Uninstall);
                break;
            case StartupMode.Repair:
                ShowMaintenance(MaintenanceStart.Repair);
                break;
            case StartupMode.Uninstall:
                ShowMaintenance(MaintenanceStart.Uninstall);
                break;
            default:
                StartExplorer(status);
                break;
        }

        var code = _application.Run();
        Shutdown();
        return code;
    }

    private void StartExplorer(ConfigLoadStatus status)
    {
        var services = _provider.GetRequiredService<AppServices>();
        var config = services.Config;
        services.Locations.PinsProvider = () => services.Pins.Pins;
        services.Images.ThumbnailsEnabled = config.Current.Behavior.ShowThumbnails;
        ShellImage.Service = services.Images;
        config.Changed += OnConfigChanged;

        _windows = _provider.GetRequiredService<WindowManager>();
        _windows.LastWindowClosed += OnLastWindowClosed;

        _background = new BackgroundHost();
        _background.OpenRequested += (_, _) => _windows.ActivateOrCreate();
        _background.MenuRequested += (_, _) => ShowTrayMenu();
        _resident = _request.Mode == StartupMode.Background || (_installed && config.Current.Integration.StartWithWindows);
        if (_installed)
        {
            _background.SetHotkey(config.Current.Integration.GlobalHotkey);
        }

        UpdateTray();

        if (_instance is not null)
        {
            _instance.MessageReceived += OnInstanceMessage;
            _instance.StartListening();
        }

        if (_request.Mode == StartupMode.Explorer)
        {
            _windows.RestoreOrCreate(_request.Path);
            if (status == ConfigLoadStatus.NewerSchema)
            {
                _windows.Windows.FirstOrDefault()?.ViewModel.ShowToast(Loc.Get("Error_NewerConfig"), error: true);
            }
        }

        var indexer = services.Indexer;
        indexer.StatusChanged += OnIndexStatusChanged;
        _application.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (_installed)
            {
                Task.Run(indexer.Start);
            }
            else
            {
                OnIndexStatusChanged(indexer, EventArgs.Empty);
            }
        });
    }

    private void ShowSetup(bool reconfigure)
    {
        var config = _provider.GetRequiredService<ConfigStore>();
        var theme = _provider.GetRequiredService<ThemeService>();
        var viewModel = new SetupViewModel(config, theme, reconfigure);
        var window = new SetupWindow(viewModel, theme);
        viewModel.Finished += (_, openNow) =>
        {
            if (openNow)
            {
                OpenInstalledCopy();
            }

            window.Close();
        };
        window.Closed += (_, _) => _application.Shutdown();
        window.Show();
    }

    private void ShowMaintenance(MaintenanceStart start)
    {
        var config = _provider.GetRequiredService<ConfigStore>();
        var theme = _provider.GetRequiredService<ThemeService>();
        var viewModel = new MaintenanceViewModel(config);
        var window = new MaintenanceWindow(viewModel, theme);
        var handedOff = false;
        viewModel.ActionRequested += (_, action) =>
        {
            switch (action)
            {
                case MaintenanceAction.Open:
                    OpenInstalledCopy();
                    window.Close();
                    break;
                case MaintenanceAction.Reconfigure:
                    handedOff = true;
                    ShowSetup(reconfigure: true);
                    window.Close();
                    break;
                default:
                    window.Close();
                    break;
            }
        };
        window.Closed += (_, _) =>
        {
            if (!handedOff)
            {
                _application.Shutdown();
            }
        };
        window.Show();
        switch (start)
        {
            case MaintenanceStart.Repair:
                viewModel.RepairCommand.Execute(null);
                break;
            case MaintenanceStart.Uninstall:
                viewModel.BeginUninstall();
                break;
        }
    }

    private static void OpenInstalledCopy()
    {
        if (SingleInstance.IsRunning() && SingleInstance.Send(new InstanceMessage(SingleInstance.ActivateCommand, null)))
        {
            return;
        }

        Installer.LaunchInstalled(null);
    }

    private void OnInstanceMessage(object? sender, InstanceMessage message)
    {
        _application.Dispatcher.InvokeAsync(() =>
        {
            if (_windows is null || _shuttingDown)
            {
                return;
            }

            switch (message.Command)
            {
                case SingleInstance.OpenCommand:
                    _windows.OpenPath(message.Argument);
                    break;
                case SingleInstance.ActivateCommand:
                    _windows.ActivateOrCreate();
                    break;
                case SingleInstance.ReloadCommand:
                    var config = _provider.GetRequiredService<ConfigStore>();
                    config.Load();
                    config.Replace(config.Current);
                    break;
                case SingleInstance.ExitCommand:
                    ExitApplication();
                    break;
            }
        });
    }

    private void OnConfigChanged(object? sender, EventArgs e)
    {
        if (!_application.Dispatcher.CheckAccess())
        {
            _application.Dispatcher.InvokeAsync(() => OnConfigChanged(sender, e));
            return;
        }

        var services = _provider.GetRequiredService<AppServices>();
        var current = services.Config.Current;
        if (!string.Equals(current.Language, _language, StringComparison.Ordinal))
        {
            Loc.Instance.SetLanguage(current.Language);
            UpdateTray();
        }

        var appearance = JsonSerializer.Serialize(current.Appearance, CoreJsonContext.Default.AppearanceSettings);
        if (!string.Equals(appearance, _appearanceSignature, StringComparison.Ordinal))
        {
            services.Theme.Apply(current.Appearance);
        }

        var behavior = BehaviorSignature(current.Behavior);
        if (!string.Equals(behavior, _behaviorSignature, StringComparison.Ordinal))
        {
            services.Images.ThumbnailsEnabled = current.Behavior.ShowThumbnails;
            _windows?.ForEachViewModel(viewModel =>
            {
                foreach (var tab in viewModel.Tabs.Where(tab => !tab.IsSettings))
                {
                    _ = tab.RefreshAsync();
                }
            });
        }

        if (_background is not null && _installed)
        {
            _background.SetHotkey(current.Integration.GlobalHotkey);
            _resident = _request.Mode == StartupMode.Background || current.Integration.StartWithWindows;
            UpdateTray();
        }

        RememberSignatures(current);
    }

    private void RememberSignatures(AppConfig config)
    {
        _language = config.Language;
        _appearanceSignature = JsonSerializer.Serialize(config.Appearance, CoreJsonContext.Default.AppearanceSettings);
        _behaviorSignature = BehaviorSignature(config.Behavior);
    }

    private static string BehaviorSignature(BehaviorSettings behavior)
    {
        return string.Concat(behavior.ShowHidden ? "1" : "0", behavior.ShowProtectedSystemFiles ? "1" : "0", behavior.ShowExtensions ? "1" : "0", behavior.ShowThumbnails ? "1" : "0");
    }

    private void OnIndexStatusChanged(object? sender, EventArgs e)
    {
        _application.Dispatcher.InvokeAsync(() =>
        {
            if (_windows is null)
            {
                return;
            }

            var indexer = _provider.GetRequiredService<Indexer>();
            var count = indexer.Count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
            var text = indexer.State switch
            {
                IndexState.Disabled => string.Empty,
                _ when indexer.IsComplete => Loc.Format("Status_IndexReady", count),
                _ => Loc.Format("Status_Indexing", count)
            };
            _windows.ForEachViewModel(viewModel => viewModel.SetIndexStatus(text));
        }, DispatcherPriority.Background);
    }

    private void UpdateTray()
    {
        if (_background is null)
        {
            return;
        }

        if (_resident)
        {
            _background.ShowTray(Loc.Get("App_Name"));
        }
        else
        {
            _background.HideTray();
        }
    }

    private void ShowTrayMenu()
    {
        if (_windows is null)
        {
            return;
        }

        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        menu.Items.Add(MenuFactory.Action(Loc.Get("Tray_Open"), null, "IconOpen", _windows.ActivateOrCreate));
        menu.Items.Add(MenuFactory.Action(Loc.Get("Cmd_NewWindow"), null, "IconNewTab", () => _windows.OpenWindow([MainViewModel.StartLocationFor(_provider.GetRequiredService<ConfigStore>().Current)], 0, _provider.GetRequiredService<SessionStore>().Load())));
        menu.Items.Add(MenuFactory.Action(Loc.Get("Nav_Settings"), null, "IconSettings", () =>
        {
            _windows.ActivateOrCreate();
            _windows.Windows.LastOrDefault()?.ViewModel.OpenSettings();
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuFactory.Action(Loc.Get("Tray_Exit"), null, "IconClose", ExitApplication));
        menu.IsOpen = true;
    }

    private void OnLastWindowClosed(object? sender, EventArgs e)
    {
        if (_resident && !_shuttingDown)
        {
            return;
        }

        ExitApplication();
    }

    private void ExitApplication()
    {
        if (_shuttingDown)
        {
            return;
        }

        _shuttingDown = true;
        _windows?.CloseAll();
        _application.Shutdown();
    }

    private void Shutdown()
    {
        _shuttingDown = true;
        try
        {
            if (_request.Mode is StartupMode.Explorer or StartupMode.Background)
            {
                _provider.GetRequiredService<Indexer>().Dispose();
                _provider.GetRequiredService<ViewStateStore>().Flush();
            }

            _provider.GetRequiredService<ConfigStore>().Flush();
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Error("Error al cerrar", exception);
        }

        IndexDatabase.ReleaseFileHandles();
        AppLog.Info("Fin");
    }

    private bool IsRepeatedError(Exception exception)
    {
        var frames = exception.StackTrace?.Split('\n', 3, StringSplitOptions.TrimEntries) ?? [];
        var signature = exception.GetType().FullName + "|" + exception.Message + "|" + string.Join('|', frames.Take(2));
        var now = DateTime.UtcNow;
        if (signature == _lastErrorSignature && now - _lastErrorAt < RepeatedErrorWindow)
        {
            _lastErrorAt = now;
            _suppressedErrors++;
            return true;
        }

        if (_suppressedErrors > 0)
        {
            AppLog.Warn($"Se omitieron {_suppressedErrors} repeticiones de la excepción anterior");
        }

        _lastErrorSignature = signature;
        _lastErrorAt = now;
        _suppressedErrors = 0;
        return false;
    }

    private void InstallExceptionHandlers()
    {
        _application.DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            if (IsRepeatedError(args.Exception))
            {
                return;
            }

            AppLog.Error("Excepción no controlada en la interfaz", args.Exception);
            TrySaveSession();
            NotifyUnexpected();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            AppLog.Error("Excepción no controlada" + (args.IsTerminating ? " (fatal)" : string.Empty), args.ExceptionObject as Exception);
            TrySaveSession();
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Tarea con excepción no observada", args.Exception);
            args.SetObserved();
        };
    }

    private void TrySaveSession()
    {
        try
        {
            if (_application.Dispatcher.CheckAccess())
            {
                _windows?.SaveSession();
            }
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Error("No se pudo guardar la sesión tras un error", exception);
        }
    }

    private void NotifyUnexpected()
    {
        if (DateTime.UtcNow - _lastErrorShown < TimeSpan.FromSeconds(5))
        {
            return;
        }

        _lastErrorShown = DateTime.UtcNow;
        var window = _windows?.Windows.LastOrDefault();
        if (window is not null)
        {
            window.ViewModel.ShowToast(Loc.Get("Error_Unexpected"), error: true);
            return;
        }

        var dialogs = _provider.GetRequiredService<IDialogService>();
        dialogs.ShowError(0, Loc.Get("Error_Unexpected"));
    }

    private enum MaintenanceStart
    {
        Menu,
        Repair,
        Uninstall
    }
}
