using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LendroExplorer.Themes;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views;

public sealed partial class SetupWindow : Window
{
    private readonly SetupViewModel _vm;

    public SetupWindow(SetupViewModel viewModel, ThemeService theme)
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
        ShowStep(animate: false);
        ShowStage();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SetupViewModel.StepIndex):
                ShowStep(animate: true);
                break;
            case nameof(SetupViewModel.Stage):
                ShowStage();
                break;
        }
    }

    private void ShowStep(bool animate)
    {
        var templateKey = _vm.CurrentStep.TemplateKey;
        StepHost.ContentTemplate = (DataTemplate)FindResource(templateKey);
        StepHost.Content = templateKey == SetupViewModel.SummaryTemplateKey ? _vm : _vm.Preferences;
        var design = _vm.IsDesignStep;
        PreviewColumn.Width = design ? new GridLength(360) : new GridLength(0);
        PreviewCard.Visibility = design ? Visibility.Visible : Visibility.Collapsed;
        StepScroller.ScrollToTop();
        if (animate)
        {
            Animate(StepPage);
        }

        Dispatcher.BeginInvoke(() => PrimaryButton.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void ShowStage()
    {
        StepsPanel.Visibility = _vm.Stage == SetupStage.Steps ? Visibility.Visible : Visibility.Collapsed;
        WorkingPanel.Visibility = _vm.Stage == SetupStage.Working ? Visibility.Visible : Visibility.Collapsed;
        DonePanel.Visibility = _vm.Stage == SetupStage.Done ? Visibility.Visible : Visibility.Collapsed;
        FailedPanel.Visibility = _vm.Stage == SetupStage.Failed ? Visibility.Visible : Visibility.Collapsed;
        var visible = _vm.Stage switch
        {
            SetupStage.Working => WorkingPanel,
            SetupStage.Done => DonePanel,
            SetupStage.Failed => FailedPanel,
            _ => (FrameworkElement)StepsPanel
        };
        Animate(visible);
        if (_vm.Stage == SetupStage.Done)
        {
            Dispatcher.BeginInvoke(() => OpenNowButton.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private static void Animate(FrameworkElement element)
    {
        if (!ThemeService.AnimationsEnabled)
        {
            return;
        }

        var shift = new TranslateTransform(0, 4);
        element.RenderTransform = shift;
        var duration = new Duration(TimeSpan.FromMilliseconds(180));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(4, 0, duration) { EasingFunction = ease });
    }

    private void OnStepSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StepList.SelectedItem is not OptionItem { Value: int index } || index == _vm.StepIndex)
        {
            return;
        }

        _vm.GoToStepCommand.Execute(index);
        if (_vm.StepIndex != index)
        {
            StepList.SelectedIndex = _vm.StepIndex;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_vm.Stage == SetupStage.Working)
        {
            e.Cancel = true;
        }
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
