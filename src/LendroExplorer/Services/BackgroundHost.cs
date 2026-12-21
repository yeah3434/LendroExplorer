using System.Windows.Interop;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Services;

public sealed unsafe class BackgroundHost : IDisposable
{
    private const int HotkeyId = 0x4C45;
    private const uint ModAlt = 0x1;
    private const uint ModControl = 0x2;
    private const uint ModNoRepeat = 0x4000;
    private const int WmHotkey = 0x0312;
    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDoubleClick = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmTray = 0x8000 + 0x2A;
    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NifMessage = 0x1;
    private const uint NifIcon = 0x2;
    private const uint NifTip = 0x4;

    private readonly HwndSource _source;
    private readonly uint _taskbarCreated;
    private nint _icon;
    private bool _trayVisible;
    private bool _hotkeyRegistered;
    private string _tooltip = "LendroExplorer";

    public BackgroundHost()
    {
        var parameters = new HwndSourceParameters("LendroExplorer.Background")
        {
            Width = 0,
            Height = 0,
            WindowStyle = unchecked((int)0x80000000),
            ExtendedWindowStyle = 0x00000080
        };
        _source = new HwndSource(parameters);
        _source.AddHook(Hook);
        _taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
    }

    public event EventHandler? OpenRequested;

    public event EventHandler? MenuRequested;

    public nint Handle => _source.Handle;

    public bool IsTrayVisible => _trayVisible;

    public void ShowTray(string tooltip)
    {
        _tooltip = tooltip;
        if (_icon == 0)
        {
            NativeMethods.ExtractIconEx(AppPaths.CurrentExecutable, 0, out var large, out var small, 1);
            if (large != 0)
            {
                NativeMethods.DestroyIcon(large);
            }

            _icon = small;
        }

        var data = CreateData(NifMessage | NifIcon | NifTip);
        _trayVisible = NativeMethods.ShellNotifyIcon(_trayVisible ? NimModify : NimAdd, ref data) || _trayVisible;
    }

    public void HideTray()
    {
        if (!_trayVisible)
        {
            return;
        }

        var data = CreateData(0);
        NativeMethods.ShellNotifyIcon(NimDelete, ref data);
        _trayVisible = false;
    }

    public bool SetHotkey(bool enabled)
    {
        if (enabled == _hotkeyRegistered)
        {
            return true;
        }

        if (enabled)
        {
            _hotkeyRegistered = NativeMethods.RegisterHotKey(Handle, HotkeyId, ModControl | ModAlt | ModNoRepeat, 'E');
            if (!_hotkeyRegistered)
            {
                AppLog.Info("El atajo Ctrl+Alt+E ya está en uso; se usa el del acceso directo del menú Inicio");
            }

            return _hotkeyRegistered;
        }

        NativeMethods.UnregisterHotKey(Handle, HotkeyId);
        _hotkeyRegistered = false;
        return true;
    }

    public void Dispose()
    {
        HideTray();
        SetHotkey(false);
        if (_icon != 0)
        {
            NativeMethods.DestroyIcon(_icon);
            _icon = 0;
        }

        _source.RemoveHook(Hook);
        _source.Dispose();
    }

    private NotifyIconData CreateData(uint flags)
    {
        var data = new NotifyIconData
        {
            Size = sizeof(NotifyIconData),
            Window = Handle,
            Id = 1,
            Flags = flags,
            CallbackMessage = WmTray,
            Icon = _icon
        };
        var tip = _tooltip.Length > 127 ? _tooltip[..127] : _tooltip;
        for (var index = 0; index < tip.Length; index++)
        {
            data.Tip[index] = tip[index];
        }

        data.Tip[tip.Length] = '\0';
        return data;
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmHotkey && wParam == HotkeyId)
        {
            handled = true;
            OpenRequested?.Invoke(this, EventArgs.Empty);
            return 0;
        }

        if (message == WmTray)
        {
            switch ((int)(lParam.ToInt64() & 0xFFFF))
            {
                case WmLButtonUp:
                case WmLButtonDoubleClick:
                    handled = true;
                    OpenRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case WmRButtonUp:
                    handled = true;
                    NativeMethods.SetForegroundWindow(Handle);
                    MenuRequested?.Invoke(this, EventArgs.Empty);
                    break;
            }

            return 0;
        }

        if (_taskbarCreated != 0 && message == (int)_taskbarCreated && _trayVisible)
        {
            _trayVisible = false;
            ShowTray(_tooltip);
        }

        return 0;
    }
}
