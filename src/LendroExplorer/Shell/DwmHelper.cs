using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using LendroExplorer.Core.Settings;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Shell;

public static class DwmHelper
{
    private const int BackdropNone = 1;
    private const int BackdropAcrylic = 3;
    private const int BackdropMicaAlt = 4;
    private const int CornerRound = 2;
    private const int AppModeAllowDark = 1;
    private const int AppModeForceLight = 3;

    public static bool SupportsBackdrop { get; } = Environment.OSVersion.Version.Build >= 22621;

    public static void Apply(Window window, BackdropKind backdrop, bool dark)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0)
        {
            return;
        }

        var darkValue = dark ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(handle, NativeMethods.DwmwaUseImmersiveDarkMode, ref darkValue, sizeof(int));

        var corner = CornerRound;
        NativeMethods.DwmSetWindowAttribute(handle, NativeMethods.DwmwaWindowCornerPreference, ref corner, sizeof(int));

        var source = HwndSource.FromHwnd(handle);
        var useBackdrop = SupportsBackdrop && backdrop != BackdropKind.Solid;
        if (source?.CompositionTarget is { } target)
        {
            target.BackgroundColor = useBackdrop ? Colors.Transparent : SystemColors.WindowColor;
        }

        var margins = useBackdrop
            ? new NativeMargins { Left = -1, Right = -1, Top = -1, Bottom = -1 }
            : new NativeMargins();
        NativeMethods.DwmExtendFrameIntoClientArea(handle, ref margins);

        var type = !SupportsBackdrop ? 0 : backdrop switch
        {
            BackdropKind.Mica => BackdropMicaAlt,
            BackdropKind.Acrylic => BackdropAcrylic,
            _ => BackdropNone
        };

        if (type != 0)
        {
            NativeMethods.DwmSetWindowAttribute(handle, NativeMethods.DwmwaSystemBackdropType, ref type, sizeof(int));
        }
    }

    public static void ApplyMenuTheme(bool dark)
    {
        try
        {
            NativeMethods.SetPreferredAppMode(dark ? AppModeAllowDark : AppModeForceLight);
            NativeMethods.FlushMenuThemes();
        }
        catch (EntryPointNotFoundException)
        {
        }
    }
}
