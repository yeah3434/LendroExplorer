using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using LendroExplorer.Themes;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views;

public sealed partial class MaintenanceWindow : Window
{
    private readonly MaintenanceViewModel _vm;

    public MaintenanceWindow(MaintenanceViewModel viewModel, ThemeService theme)
    {
        _vm = viewModel;
        InitializeComponent();
        DataContext = _vm;
        SourceInitialized += (_, _) =>
        {
            WindowChromeHelper.Attach(this, RootBorder);
            theme.Attach(this);
        };
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            _vm.Release();
        };
        ShowStage();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MaintenanceViewModel.Stage) or nameof(MaintenanceViewModel.ResultSuccess))
        {
            ShowStage();
        }
    }

    private void ShowStage()
    {
        MenuPanel.Visibility = _vm.Stage == MaintenanceStage.Menu ? Visibility.Visible : Visibility.Collapsed;
        ConfirmPanel.Visibility = _vm.Stage == MaintenanceStage.ConfirmUninstall ? Visibility.Visible : Visibility.Collapsed;
        WorkingPanel.Visibility = _vm.Stage == MaintenanceStage.Working ? Visibility.Visible : Visibility.Collapsed;
        ResultPanel.Visibility = _vm.Stage == MaintenanceStage.Result ? Visibility.Visible : Visibility.Collapsed;
        ResultIcon.Data = (Geometry)FindResource(_vm.ResultSuccess ? "IconCheck" : "IconInfo");
        ResultBadge.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, _vm.ResultSuccess ? "AccentGradientBrush" : "DangerSoftBrush");
        ResultIcon.SetResourceReference(ForegroundProperty, _vm.ResultSuccess ? "OnAccentBrush" : "DangerBrush");
        if (_vm.Stage == MaintenanceStage.ConfirmUninstall)
        {
            Dispatcher.BeginInvoke(() => CancelUninstallButton.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_vm.Stage == MaintenanceStage.Working)
        {
            e.Cancel = true;
        }
    }
}
