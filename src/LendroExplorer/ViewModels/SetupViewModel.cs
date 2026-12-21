using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LendroExplorer.Core.Settings;
using LendroExplorer.Localization;
using LendroExplorer.Services;
using LendroExplorer.Settings;
using LendroExplorer.Setup;
using LendroExplorer.Shell;
using LendroExplorer.Themes;

namespace LendroExplorer.ViewModels;

public enum SetupStage
{
    Steps,
    Working,
    Done,
    Failed
}

public sealed record SetupStepInfo(string TemplateKey, string StepKey, string TitleKey, string HintKey);

public sealed record SummaryRow(string Label, string Value);

public sealed record PreviewFolder(string Name, string Modified, string IconKey);

public sealed partial class SetupViewModel : ObservableObject
{
    public const string SummaryTemplateKey = "SetupSummary";

    private static readonly SetupStepInfo[] StepDefinitions =
    [
        new("PrefsLanguage", "Setup_StepLanguage", "Setup_LanguageTitle", "Setup_LanguageHint"),
        new("PrefsAppearance", "Setup_StepDesign", "Setup_DesignTitle", "Setup_DesignHint"),
        new("PrefsBehavior", "Setup_StepBehavior", "Setup_BehaviorTitle", "Setup_BehaviorHint"),
        new("PrefsSearch", "Setup_StepSearch", "Setup_SearchTitle", "Setup_SearchHint"),
        new("PrefsIntegration", "Setup_StepIntegration", "Setup_IntegrationTitle", "Setup_IntegrationLead"),
        new(SummaryTemplateKey, "Setup_StepSummary", "Setup_SummaryTitle", "Setup_SummaryHint")
    ];

    private readonly ConfigStore _store;
    private readonly ThemeService _theme;

    public SetupViewModel(ConfigStore store, ThemeService theme, bool reconfigure)
    {
        _store = store;
        _theme = theme;
        Reconfigure = reconfigure;
        Draft = ConfigStore.Clone(store.Current);
        Preferences = new PreferencesViewModel(store, theme, Draft);
        Preferences.Changed += (_, _) => RefreshSummary();
        Steps = new ObservableCollection<OptionItem>(StepDefinitions.Select((step, index) => new OptionItem(index, step.StepKey)));
        PreviewFolders = new ObservableCollection<PreviewFolder>(BuildPreviewFolders());
        Loc.Instance.LanguageChanged += OnLanguageChanged;
        _theme.Apply(Draft.Appearance);
        Loc.Instance.SetLanguage(Draft.Language);
        RefreshSummary();
    }

    public event EventHandler<bool>? Finished;

    public bool Reconfigure { get; }

    public AppConfig Draft { get; }

    public PreferencesViewModel Preferences { get; }

    public ObservableCollection<OptionItem> Steps { get; }

    public ObservableCollection<SummaryRow> Summary { get; } = [];

    public ObservableCollection<PreviewFolder> PreviewFolders { get; }

    public string InstallLocation => AppPaths.InstallDirectory;

    public string WindowTitle => Loc.Get(Reconfigure ? "Setup_ReconfigureTitle" : "Setup_WindowTitle");

    public SetupStepInfo CurrentStep => StepDefinitions[StepIndex];

    public string StepTitle => Loc.Get(CurrentStep.TitleKey);

    public string StepHint => Loc.Get(CurrentStep.HintKey);

    public bool CanGoBack => StepIndex > 0 && Stage == SetupStage.Steps;

    public bool IsLastStep => StepIndex == StepDefinitions.Length - 1;

    public bool IsEditable => Stage == SetupStage.Steps;

    public string StepCounterText => Loc.Format("Setup_StepCounter", (StepIndex + 1).ToString(CultureInfo.CurrentCulture), StepDefinitions.Length.ToString(CultureInfo.CurrentCulture));

    public bool ShowQuick => !Reconfigure && Stage == SetupStage.Steps && !IsLastStep;

    public bool IsDesignStep => CurrentStep.TemplateKey == "PrefsAppearance";

    public string PrimaryText => IsLastStep ? Loc.Get(Reconfigure ? "Setup_ApplyChanges" : "Setup_Install") : Loc.Get("Common_Next");

    public string DoneTitle => Loc.Get(Reconfigure ? "Setup_Applied" : "Setup_Done");

    public string DoneHint => Reconfigure ? string.Empty : Loc.Get("Setup_DoneHint");

    public string WorkingTitle => Loc.Get(Reconfigure ? "Setup_Applying" : "Setup_Installing");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentStep), nameof(StepTitle), nameof(StepHint), nameof(CanGoBack), nameof(IsLastStep), nameof(ShowQuick), nameof(PrimaryText), nameof(IsDesignStep), nameof(StepCounterText))]
    public partial int StepIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack), nameof(ShowQuick), nameof(IsEditable))]
    public partial SetupStage Stage { get; set; }

    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial string ProgressText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ErrorText { get; private set; } = string.Empty;

    public void Release()
    {
        Loc.Instance.LanguageChanged -= OnLanguageChanged;
        Preferences.Release();
    }

    [RelayCommand]
    private async Task Next()
    {
        if (Stage != SetupStage.Steps)
        {
            return;
        }

        if (!IsLastStep)
        {
            StepIndex++;
            return;
        }

        await RunAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private void Back()
    {
        if (Stage == SetupStage.Failed)
        {
            Stage = SetupStage.Steps;
            return;
        }

        if (CanGoBack)
        {
            StepIndex--;
        }
    }

    [RelayCommand]
    private void GoToStep(int index)
    {
        if (Stage == SetupStage.Steps && index >= 0 && index < StepDefinitions.Length)
        {
            StepIndex = index;
        }
    }

    [RelayCommand]
    private async Task Quick()
    {
        if (Stage != SetupStage.Steps)
        {
            return;
        }

        StepIndex = StepDefinitions.Length - 1;
        await RunAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private void Finish(bool openNow)
    {
        Finished?.Invoke(this, openNow);
    }

    private async Task RunAsync()
    {
        Stage = SetupStage.Working;
        Progress = 0;
        ProgressText = WorkingTitle;
        ErrorText = string.Empty;
        var progress = new Progress<InstallProgress>(report =>
        {
            Progress = report.Fraction;
            ProgressText = report.Message;
        });

        try
        {
            if (Reconfigure)
            {
                await ApplyReconfigurationAsync(progress).ConfigureAwait(true);
            }
            else
            {
                await Installer.InstallAsync(ConfigStore.Clone(Draft), progress, CancellationToken.None).ConfigureAwait(true);
                _store.Replace(ConfigStore.Clone(Draft));
            }

            Progress = 1;
            Stage = SetupStage.Done;
        }
        catch (InstallFailedException exception)
        {
            ErrorText = Loc.Format("Setup_Failed", exception.Message) + (exception.RolledBack ? Environment.NewLine + Loc.Get("Setup_RolledBack") : string.Empty);
            Stage = SetupStage.Failed;
        }
        catch (Exception exception) when (Installer.IsExpectedFailure(exception))
        {
            AppLog.Error("La reconfiguración falló", exception);
            ErrorText = Loc.Format("Setup_Failed", exception.Message);
            Stage = SetupStage.Failed;
        }
    }

    private async Task ApplyReconfigurationAsync(IProgress<InstallProgress> progress)
    {
        progress.Report(new InstallProgress(0.2, Loc.Get("Setup_TaskConfig")));
        _store.Replace(ConfigStore.Clone(Draft));
        await Task.Run(_store.SaveNow).ConfigureAwait(true);
        progress.Report(new InstallProgress(0.6, Loc.Get("Setup_TaskIntegration")));
        var integration = ConfigStore.Clone(Draft).Integration;
        await Task.Run(() => Installer.ApplyIntegration(integration)).ConfigureAwait(true);
        progress.Report(new InstallProgress(0.9, Loc.Get("Setup_TaskManifest")));
        await Task.Run(() => SingleInstance.Send(new InstanceMessage(SingleInstance.ReloadCommand, null), 800)).ConfigureAwait(true);
        progress.Report(new InstallProgress(1, Loc.Get("Setup_TaskDone")));
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        foreach (var step in Steps)
        {
            step.Refresh();
        }

        OnPropertyChanged(string.Empty);
        RefreshSummary();
    }

    private void RefreshSummary()
    {
        var config = Draft;
        Summary.Clear();
        Summary.Add(new SummaryRow(Loc.Get("Summary_Language"), Loc.Get(config.Language == "en" ? "Lang_English" : "Lang_Spanish")));
        Summary.Add(new SummaryRow(Loc.Get("Summary_Theme"), Loc.Get("Theme_" + config.Appearance.Theme) + "  ·  " + Loc.Get("Backdrop_" + config.Appearance.Backdrop) + "  ·  " + Loc.Get("Density_" + config.Appearance.Density)));
        var start = config.Behavior.StartLocation == StartLocationKind.Custom && !string.IsNullOrEmpty(config.Behavior.CustomStartPath)
            ? config.Behavior.CustomStartPath
            : Loc.Get("Start_" + config.Behavior.StartLocation);
        Summary.Add(new SummaryRow(Loc.Get("Summary_Start"), start));
        Summary.Add(new SummaryRow(Loc.Get("Summary_View"), Loc.Get(ViewKey(config.Behavior.DefaultView))));
        Summary.Add(new SummaryRow(Loc.Get("Summary_Index"), config.Search.IndexingEnabled
            ? Loc.Format("Summary_IndexRoots", config.Search.Roots.Count.ToString(CultureInfo.CurrentCulture)) + "  ·  " + Loc.Get("Throttle_" + config.Search.Throttle)
            : Loc.Get("Common_Off")));
        var integration = new List<string>();
        if (config.Integration.StartMenuShortcut)
        {
            integration.Add(Loc.Get("Settings_StartMenu"));
        }

        if (config.Integration.DesktopShortcut)
        {
            integration.Add(Loc.Get("Settings_DesktopShortcut"));
        }

        if (config.Integration.FolderContextMenu)
        {
            integration.Add(Loc.Get("Integration_OpenWith"));
        }

        if (config.Integration.StartWithWindows)
        {
            integration.Add(Loc.Get("Settings_StartWithWindows"));
        }

        if (config.Integration.GlobalHotkey)
        {
            integration.Add("Ctrl+Alt+E");
        }

        if (config.Integration.DefaultFileManager)
        {
            integration.Add(Loc.Get("Settings_DefaultFileManagerShort"));
        }

        Summary.Add(new SummaryRow(Loc.Get("Summary_Integration"), integration.Count == 0 ? Loc.Get("Common_None") : string.Join(Environment.NewLine, integration)));
    }

    private static string ViewKey(ViewMode mode) => mode switch
    {
        ViewMode.IconsExtraLarge => "View_IconsExtraLarge",
        _ => "View_" + mode
    };

    private static IEnumerable<PreviewFolder> BuildPreviewFolders()
    {
        var folders = new[] { KnownFolders.Desktop, KnownFolders.Documents, KnownFolders.Downloads, KnownFolders.Pictures, KnownFolders.Music };
        foreach (var id in folders)
        {
            var path = KnownFolders.GetPath(id);
            if (path is null || !Directory.Exists(path))
            {
                continue;
            }

            var modified = string.Empty;
            try
            {
                modified = Directory.GetLastWriteTime(path).ToString("g", CultureInfo.CurrentCulture);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("No se pudo leer la fecha de " + path, exception);
            }

            yield return new PreviewFolder(KnownFolderNames.DisplayNameFor(path) ?? Path.GetFileName(path), modified, KnownFolderNames.IconKeyFor(path));
        }
    }
}
