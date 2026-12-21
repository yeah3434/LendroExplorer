using System.Windows;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views;

public sealed partial class MessageDialog : Window
{
    public MessageDialog(DialogRequest request, bool showCancel = true)
    {
        InitializeComponent();
        Title = request.Title;
        TitleBlock.Text = request.Title;
        MessageBlock.Text = request.Message;
        DetailBlock.Text = request.Detail ?? string.Empty;
        DetailBlock.Visibility = string.IsNullOrEmpty(request.Detail) ? Visibility.Collapsed : Visibility.Visible;
        PrimaryButton.Content = request.PrimaryText;
        CancelButton.Visibility = showCancel ? Visibility.Visible : Visibility.Collapsed;
        if (request.CheckboxText is { } option)
        {
            OptionBox.Content = option;
            OptionBox.Visibility = Visibility.Visible;
        }

        if (request.Tone == DialogTone.Danger)
        {
            PrimaryButton.Style = (Style)FindResource("DangerButton");
            BadgeIcon.Data = (System.Windows.Media.Geometry)FindResource("IconDelete");
            BadgeIcon.SetResourceReference(Controls.IconGlyph.ForegroundProperty, "DangerBrush");
            Badge.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "DangerSoftBrush");
            PrimaryButton.IsDefault = false;
            CancelButton.IsDefault = true;
        }

        Loaded += (_, _) => (CancelButton.IsDefault ? CancelButton : PrimaryButton).Focus();
    }

    public bool IsChecked => OptionBox.IsChecked == true;

    private void OnPrimary(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
