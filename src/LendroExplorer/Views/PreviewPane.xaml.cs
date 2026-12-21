using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views;

public sealed partial class PreviewPane : UserControl
{
    private PreviewViewModel? _model;

    public PreviewPane()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (_model is not null)
            {
                _model.PropertyChanged -= OnModelChanged;
            }

            _model = e.NewValue as PreviewViewModel;
            if (_model is not null)
            {
                _model.PropertyChanged += OnModelChanged;
            }

            Update();
        };
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PreviewViewModel.Kind) or nameof(PreviewViewModel.Image))
        {
            Update();
        }
    }

    private void Update()
    {
        var kind = _model?.Kind ?? PreviewKind.Empty;
        TextView.Visibility = kind == PreviewKind.Text ? Visibility.Visible : Visibility.Collapsed;
        ImageFrame.Visibility = kind != PreviewKind.Text && _model?.Image is not null ? Visibility.Visible : Visibility.Collapsed;
        if (kind == PreviewKind.Text)
        {
            TextView.ScrollToHome();
        }
    }
}
