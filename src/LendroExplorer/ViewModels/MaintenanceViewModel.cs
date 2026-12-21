using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LendroExplorer.Core.Setup;
using LendroExplorer.Localization;
using LendroExplorer.Services;
using LendroExplorer.Settings;
using LendroExplorer.Setup;

namespace LendroExplorer.ViewModels;

public enum MaintenanceStage
{
    Menu,
    ConfirmUninstall,
    Working,
    Result
}

public enum MaintenanceAction
{
    Open,
    Reconfigure,
    Close
}

public sealed partial class MaintenanceViewModel : ObservableObject
{
    private readonly ConfigStore _config;
    private readonly InstallManifest? _manifest;

    public MaintenanceViewModel(ConfigStore config)
    {
        _config = config;
        _manifest = InstallationState.Load();
        Loc.Instance.LanguageChanged += OnLanguageChanged;
    }

    public event EventHandler<MaintenanceAction>? ActionRequested;

    public bool IsInstalled => _manifest is not null;

    public string LocationText => _manifest is null ? string.Empty : Loc.Format("Maint_Location", _manifest.InstallDirectory, _manifest.Version);

    [ObservableProperty]
    public partial MaintenanceStage Stage { get; private set; }

    [ObservableProperty]
    public partial bool KeepConfiguration { get; set; }

    [ObservableProperty]
    public partial string WorkingText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial string ResultTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ResultText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool ResultSuccess { get; private set; }

    [ObservableProperty]
    public partial bool CanOpenAfterResult { get; private set; }

    public void Release()
    {
        Loc.Instance.LanguageChanged -= OnLanguageChanged;
    }

    public void BeginUninstall()
    {
        if (!IsInstalled)
        {
            ShowResult(false, Loc.Get("Uninstall_Title"), Loc.Get("Uninstall_NotInstalled"), canOpen: false);
            return;
        }

        Stage = MaintenanceStage.ConfirmUninstall;
    }

    [RelayCommand]
    private void Open() => ActionRequested?.Invoke(this, MaintenanceAction.Open);

    [RelayCommand]
    private void Reconfigure() => ActionRequested?.Invoke(this, MaintenanceAction.Reconfigure);

    [RelayCommand]
    private void AskUninstall() => BeginUninstall();

    [RelayCommand]
    private void CancelUninstall()
    {
        Stage = IsInstalled ? MaintenanceStage.Menu : MaintenanceStage.Result;
    }

    [RelayCommand]
    private void Close() => ActionRequested?.Invoke(this, MaintenanceAction.Close);

    [RelayCommand]
    private async Task Repair()
    {
        if (!IsInstalled)
        {
            ShowResult(false, Loc.Get("Maint_Repair"), Loc.Get("Uninstall_NotInstalled"), canOpen: false);
            return;
        }

        Stage = MaintenanceStage.Working;
        WorkingText = Loc.Get("Maint_Repairing");
        Progress = 0;
        var progress = new Progress<InstallProgress>(report => Progress = report.Fraction);
        try
        {
            var manifest = await Installer.RepairAsync(ConfigStore.Clone(_config.Current), progress).ConfigureAwait(true);
            if (manifest is null)
            {
                ShowResult(false, Loc.Get("Maint_Repair"), Loc.Get("Uninstall_NotInstalled"), canOpen: false);
                return;
            }

            ShowResult(true, Loc.Get("Maint_Repair"), Loc.Get("Maint_RepairDone"), canOpen: true);
        }
        catch (Exception exception) when (Installer.IsExpectedFailure(exception))
        {
            AppLog.Error("La reparación falló", exception);
            ShowResult(false, Loc.Get("Maint_Repair"), Loc.Format("Maint_RepairFailed", exception.Message), canOpen: false);
        }
    }

    [RelayCommand]
    private async Task ConfirmUninstall()
    {
        Stage = MaintenanceStage.Working;
        WorkingText = Loc.Get("Uninstall_Running");
        Progress = 0;
        var progress = new Progress<InstallProgress>(report => Progress = report.Fraction);
        _config.PersistenceEnabled = false;
        try
        {
            var result = await Installer.UninstallAsync(KeepConfiguration, progress).ConfigureAwait(true);
            var text = result.Completed ? Loc.Get("Uninstall_Done") : Loc.Format("Uninstall_Partial", string.Join(", ", result.Leftovers));
            ShowResult(result.Completed, Loc.Get("Uninstall_Title"), text, canOpen: false);
        }
        catch (Exception exception) when (Installer.IsExpectedFailure(exception))
        {
            ShowResult(false, Loc.Get("Uninstall_Title"), Loc.Format("Uninstall_Partial", exception.Message), canOpen: false);
        }
    }

    private void ShowResult(bool success, string title, string text, bool canOpen)
    {
        ResultSuccess = success;
        ResultTitle = title;
        ResultText = text;
        CanOpenAfterResult = canOpen;
        Stage = MaintenanceStage.Result;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(LocationText));
    }
}
