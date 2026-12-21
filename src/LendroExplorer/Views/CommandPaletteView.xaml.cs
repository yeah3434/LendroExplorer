using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using LendroExplorer.Themes;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views;

public sealed partial class CommandPaletteView : UserControl
{
    private CommandPaletteViewModel? _model;

    public CommandPaletteView()
    {
        InitializeComponent();
        Visibility = Visibility.Collapsed;
        DataContextChanged += (_, e) =>
        {
            if (_model is not null)
            {
                _model.PropertyChanged -= OnModelChanged;
            }

            _model = e.NewValue as CommandPaletteViewModel;
            if (_model is not null)
            {
                _model.PropertyChanged += OnModelChanged;
            }
        };
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_model is null)
        {
            return;
        }

        if (e.PropertyName == nameof(CommandPaletteViewModel.IsOpen))
        {
            if (_model.IsOpen)
            {
                Visibility = Visibility.Visible;
                Animate();
                Dispatcher.InvokeAsync(() =>
                {
                    QueryBox.Focus();
                    Keyboard.Focus(QueryBox);
                    QueryBox.SelectAll();
                }, System.Windows.Threading.DispatcherPriority.Input);
            }
            else
            {
                Visibility = Visibility.Collapsed;
            }
        }
        else if (e.PropertyName == nameof(CommandPaletteViewModel.SelectedIndex) && _model.SelectedIndex >= 0 && _model.SelectedIndex < Results.Items.Count)
        {
            Results.ScrollIntoView(Results.Items[_model.SelectedIndex]);
        }
    }

    private void Animate()
    {
        if (!ThemeService.AnimationsEnabled)
        {
            Panel.Opacity = 1;
            Slide.Y = 0;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(160);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        Slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(-4, 0, duration) { EasingFunction = ease });
    }

    private void OnQueryKeyDown(object sender, KeyEventArgs e)
    {
        if (_model is null)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down:
                e.Handled = true;
                _model.Move(1);
                break;
            case Key.Up:
                e.Handled = true;
                _model.Move(-1);
                break;
            case Key.PageDown:
                e.Handled = true;
                _model.Move(8);
                break;
            case Key.PageUp:
                e.Handled = true;
                _model.Move(-8);
                break;
            case Key.Enter:
                e.Handled = true;
                _model.Execute();
                break;
            case Key.Escape:
                e.Handled = true;
                _model.Close();
                break;
        }
    }

    private void OnResultClick(object sender, MouseButtonEventArgs e)
    {
        if (_model is not null && (e.OriginalSource as DependencyObject) is { } source && ItemsControl.ContainerFromElement(Results, source) is ListBoxItem { DataContext: PaletteEntry entry })
        {
            _model.Execute(entry);
        }
    }

    private void OnBackdropClick(object sender, MouseButtonEventArgs e)
    {
        _model?.Close();
    }

    private void OnPanelClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }
}
