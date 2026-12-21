using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Views;

public sealed class WindowChromeHelper
{
    private const int WmNcHitTest = 0x0084;
    private const int WmNcMouseLeave = 0x02A2;
    private const int WmNcLButtonDown = 0x00A1;
    private const int WmNcLButtonUp = 0x00A2;
    private const int HtMaxButton = 9;
    private const int SmCxFrame = 32;
    private const int SmCyFrame = 33;
    private const int SmCxPaddedBorder = 92;
    private const uint MonitorDefaultToNearest = 2;
    private const int GwlStyle = -16;
    private const nint WsSysMenu = 0x00080000;

    private readonly Window _window;
    private readonly FrameworkElement _root;
    private readonly Button? _maximizeButton;
    private Rect _restoreBounds;
    private WindowState _restoreState;

    private WindowChromeHelper(Window window, FrameworkElement root, Button? maximizeButton)
    {
        _window = window;
        _root = root;
        _maximizeButton = maximizeButton;
        window.StateChanged += (_, _) => UpdateMargin();
        window.DpiChanged += (_, _) => UpdateMargin();
        if (Handle != 0)
        {
            Initialize();
        }
        else
        {
            window.SourceInitialized += (_, _) => Initialize();
        }
    }

    public bool IsFullScreen { get; private set; }

    public event EventHandler? FullScreenChanged;

    private nint Handle => new WindowInteropHelper(_window).Handle;

    public static WindowChromeHelper Attach(Window window, FrameworkElement root, Button? maximizeButton = null)
    {
        return new WindowChromeHelper(window, root, maximizeButton);
    }

    public static void ToggleMaximize(Window window)
    {
        window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    public void ToggleFullScreen()
    {
        if (IsFullScreen)
        {
            IsFullScreen = false;
            _window.Topmost = false;
            _window.ResizeMode = ResizeMode.CanResize;
            _window.Left = _restoreBounds.Left;
            _window.Top = _restoreBounds.Top;
            _window.Width = _restoreBounds.Width;
            _window.Height = _restoreBounds.Height;
            _window.WindowState = _restoreState;
            UpdateMargin();
            FullScreenChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var monitor = NativeMethods.MonitorFromWindow(Handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            return;
        }

        _restoreState = _window.WindowState == WindowState.Minimized ? WindowState.Normal : _window.WindowState;
        _restoreBounds = _window.WindowState == WindowState.Normal ? new Rect(_window.Left, _window.Top, _window.Width, _window.Height) : _window.RestoreBounds;
        IsFullScreen = true;
        _window.WindowState = WindowState.Normal;
        _window.ResizeMode = ResizeMode.NoResize;
        var scale = Scale();
        _window.Left = info.Monitor.Left / scale;
        _window.Top = info.Monitor.Top / scale;
        _window.Width = (info.Monitor.Right - info.Monitor.Left) / scale;
        _window.Height = (info.Monitor.Bottom - info.Monitor.Top) / scale;
        _root.Margin = new Thickness(0);
        FullScreenChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Initialize()
    {
        var handle = Handle;
        var style = NativeMethods.GetWindowLongPtr(handle, GwlStyle);
        NativeMethods.SetWindowLongPtr(handle, GwlStyle, style & ~WsSysMenu);
        UpdateMargin();
        if (_maximizeButton is not null && HwndSource.FromHwnd(handle) is { } source)
        {
            source.AddHook(Hook);
        }
    }

    private double Scale()
    {
        var handle = Handle;
        var dpi = handle == 0 ? 96u : NativeMethods.GetDpiForWindow(handle);
        return (dpi == 0 ? 96u : dpi) / 96d;
    }

    private void UpdateMargin()
    {
        if (IsFullScreen)
        {
            _root.Margin = new Thickness(0);
            return;
        }

        if (_window.WindowState != WindowState.Maximized)
        {
            _root.Margin = new Thickness(0);
            return;
        }

        var handle = Handle;
        if (handle == 0)
        {
            return;
        }

        var dpi = NativeMethods.GetDpiForWindow(handle);
        if (dpi == 0)
        {
            dpi = 96;
        }

        var scale = dpi / 96d;
        var padded = NativeMethods.GetSystemMetricsForDpi(SmCxPaddedBorder, dpi);
        var horizontal = (NativeMethods.GetSystemMetricsForDpi(SmCxFrame, dpi) + padded) / scale;
        var vertical = (NativeMethods.GetSystemMetricsForDpi(SmCyFrame, dpi) + padded) / scale;
        _root.Margin = new Thickness(horizontal, vertical, horizontal, vertical);
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (_maximizeButton is null)
        {
            return 0;
        }

        switch (message)
        {
            case WmNcHitTest:
                if (IsOverMaximize(lParam))
                {
                    if (!Equals(_maximizeButton.Tag, "Pressed"))
                    {
                        _maximizeButton.Tag = "Hover";
                    }

                    handled = true;
                    return HtMaxButton;
                }

                ClearState();
                break;
            case WmNcMouseLeave:
                ClearState();
                break;
            case WmNcLButtonDown when wParam == HtMaxButton:
                _maximizeButton.Tag = "Pressed";
                handled = true;
                break;
            case WmNcLButtonUp when wParam == HtMaxButton:
                var wasPressed = Equals(_maximizeButton.Tag, "Pressed");
                _maximizeButton.Tag = null;
                handled = true;
                if (wasPressed)
                {
                    ToggleMaximize(_window);
                }

                break;
        }

        return 0;
    }

    private void ClearState()
    {
        if (_maximizeButton?.Tag is not null)
        {
            _maximizeButton.Tag = null;
        }
    }

    private bool IsOverMaximize(nint lParam)
    {
        if (_maximizeButton is not { IsVisible: true } button || PresentationSource.FromVisual(button) is null)
        {
            return false;
        }

        var x = unchecked((short)(lParam.ToInt64() & 0xFFFF));
        var y = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));
        var point = button.PointFromScreen(new Point(x, y));
        return point.X >= 0 && point.Y >= 0 && point.X < button.ActualWidth && point.Y < button.ActualHeight;
    }
}
