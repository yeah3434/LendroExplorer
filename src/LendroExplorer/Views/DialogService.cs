using System.Windows;
using System.Windows.Interop;
using LendroExplorer.Localization;
using LendroExplorer.Themes;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views;

public sealed class DialogService : IDialogService
{
    private readonly ThemeService _theme;

    public DialogService(ThemeService theme)
    {
        _theme = theme;
    }

    public DialogResult Show(nint owner, DialogRequest request)
    {
        var dialog = new MessageDialog(request);
        return Present(dialog, owner)
            ? new DialogResult(true, dialog.IsChecked)
            : new DialogResult(false, dialog.IsChecked);
    }

    public void ShowError(nint owner, string message)
    {
        var dialog = new MessageDialog(new DialogRequest(Loc.Get("Error_Title"), message, null, Loc.Get("Common_Ok"), DialogTone.Normal), showCancel: false);
        Present(dialog, owner);
    }

    private bool Present(MessageDialog dialog, nint owner)
    {
        var ownerWindow = Application.Current?.Windows.OfType<Window>().FirstOrDefault(window => new WindowInteropHelper(window).Handle == owner);
        if (ownerWindow is not null && ownerWindow.IsVisible)
        {
            dialog.Owner = ownerWindow;
        }
        else if (owner != 0)
        {
            new WindowInteropHelper(dialog).Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        _theme.Attach(dialog);
        return dialog.ShowDialog() == true;
    }
}
