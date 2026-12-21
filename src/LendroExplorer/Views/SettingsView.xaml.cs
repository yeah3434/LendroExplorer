using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LendroExplorer.Services;
using LendroExplorer.Themes;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views;

public sealed partial class SettingsView : UserControl
{
    private readonly MainViewModel _main;
    private readonly PreferencesViewModel _preferences;
    private readonly List<OptionItem> _sections;

    public SettingsView(MainViewModel main)
    {
        _main = main;
        InitializeComponent();
        var services = main.Services;
        _preferences = new PreferencesViewModel(services.Config, services.Theme, null, services.Indexer, services.Indexer.Database);
        _preferences.LoadShortcuts(main.Commands);
        _preferences.Notification += OnNotification;
        _preferences.OpenFolderRequested += OnOpenFolder;
        DataContext = _preferences;

        _sections =
        [
            new OptionItem("PrefsLanguage", "Settings_General", iconKey: "IconLanguage"),
            new OptionItem("PrefsAppearance", "Settings_Appearance", iconKey: "IconBrush"),
            new OptionItem("PrefsBehavior", "Settings_Behavior", iconKey: "IconPointer"),
            new OptionItem("PrefsSearch", "Settings_Search", iconKey: "IconSearch"),
            new OptionItem("PrefsIntegration", "Settings_Integration", iconKey: "IconPlug"),
            new OptionItem("PrefsShortcuts", "Settings_Shortcuts", iconKey: "IconKeyboard"),
            new OptionItem("PrefsAbout", "Settings_About", iconKey: "IconInfo")
        ];
        Sections.ItemsSource = _sections;
        Sections.SelectedIndex = 0;
        Localization.Loc.Instance.LanguageChanged += OnLanguageChanged;
    }

    public void Release()
    {
        Localization.Loc.Instance.LanguageChanged -= OnLanguageChanged;
        _preferences.Notification -= OnNotification;
        _preferences.OpenFolderRequested -= OnOpenFolder;
        _preferences.Release();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        foreach (var section in _sections)
        {
            section.Refresh();
        }

        if (Sections.SelectedItem is OptionItem selected)
        {
            SectionTitle.Text = selected.Title;
        }
    }

    private void OnSectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Sections.SelectedItem is not OptionItem section)
        {
            return;
        }

        SectionTitle.Text = section.Title;
        SectionHost.ContentTemplate = (DataTemplate)FindResource((string)section.Value);
        SectionHost.Content = _preferences;
        Scroller.ScrollToTop();
        if (ThemeService.AnimationsEnabled)
        {
            var shift = new TranslateTransform(0, 4);
            PagePanel.RenderTransform = shift;
            var duration = new Duration(TimeSpan.FromMilliseconds(160));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            PagePanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(4, 0, duration) { EasingFunction = ease });
        }
    }

    private void OnNotification(object? sender, string message) => _main.ShowToast(message);

    private void OnOpenFolder(object? sender, string path)
    {
        if (System.IO.Directory.Exists(path))
        {
            _ = _main.NavigateAsync(Location.FileSystem(path), newTab: true);
        }
        else
        {
            _main.ShowToast(Localization.Loc.Format("Nav_NotFound", path), error: true);
        }
    }
}
