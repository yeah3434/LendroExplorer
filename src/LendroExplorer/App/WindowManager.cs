using System.ComponentModel;
using System.IO;
using System.Windows;
using LendroExplorer.Core.Settings;
using LendroExplorer.Services;
using LendroExplorer.Settings;
using LendroExplorer.ViewModels;
using LendroExplorer.Views;

namespace LendroExplorer.App;

public sealed class WindowManager
{
    private readonly AppServices _services;
    private readonly SessionStore _sessions;
    private readonly List<MainWindow> _windows = [];
    private readonly DebouncedAction _saveDebounce;
    private MainWindow? _lastActive;

    public WindowManager(AppServices services, SessionStore sessions)
    {
        _services = services;
        _sessions = sessions;
        _saveDebounce = new DebouncedAction(TimeSpan.FromMilliseconds(900), () => Application.Current?.Dispatcher.InvokeAsync(SaveSession));
    }

    public event EventHandler? LastWindowClosed;

    public IReadOnlyList<MainWindow> Windows => _windows;

    public void RestoreOrCreate(string? path)
    {
        var session = _services.Config.Current.Behavior.RestoreSession ? _sessions.Load() : null;
        var tabs = session?.Tabs.Select(Location.FromKey).OfType<Location>().ToList() ?? [];
        if (tabs.Count == 0)
        {
            var window = OpenWindow(path is null ? [StartLocation()] : [], 0, session);
            if (path is not null)
            {
                OpenTarget(window.ViewModel, path);
            }

            return;
        }

        var restored = OpenWindow(tabs, Math.Clamp(session!.SelectedIndex, 0, tabs.Count - 1), session);
        if (path is not null)
        {
            OpenTarget(restored.ViewModel, path);
        }
    }

    public void OpenPath(string? path)
    {
        var window = _lastActive ?? _windows.LastOrDefault();
        if (window is null)
        {
            if (path is null)
            {
                RestoreOrCreate(null);
                return;
            }

            var created = OpenWindow([], 0, _sessions.Load());
            OpenTarget(created.ViewModel, path);
            return;
        }

        if (path is not null)
        {
            OpenTarget(window.ViewModel, path);
        }

        window.BringToFront();
    }

    public void ActivateOrCreate()
    {
        if ((_lastActive ?? _windows.LastOrDefault()) is { } window)
        {
            window.BringToFront();
            return;
        }

        RestoreOrCreate(null);
    }

    public MainWindow OpenWindow(IReadOnlyList<Location> tabs, int selectedIndex, SessionState? layout)
    {
        var viewModel = new MainViewModel(_services);
        foreach (var location in tabs)
        {
            viewModel.AddTab(location, select: false);
        }

        if (viewModel.Tabs.Count > 0)
        {
            viewModel.SelectedTab = viewModel.Tabs[Math.Clamp(selectedIndex, 0, viewModel.Tabs.Count - 1)];
        }

        var window = new MainWindow(viewModel);
        if (layout is not null)
        {
            window.ApplySession(layout);
            if (_windows.Count > 0)
            {
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = (double.IsNaN(_windows[^1].Left) ? 0 : _windows[^1].Left) + 28;
                window.Top = (double.IsNaN(_windows[^1].Top) ? 0 : _windows[^1].Top) + 28;
                window.WindowState = WindowState.Normal;
            }
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        window.NewWindowRequested += OnNewWindowRequested;
        window.WindowActivated += (_, _) =>
        {
            _lastActive = window;
            ScheduleSave();
        };
        window.LayoutChanged += (_, _) => ScheduleSave();
        viewModel.SessionChanged += (_, _) => ScheduleSave();
        window.Closing += OnWindowClosing;
        window.Closed += OnWindowClosed;
        _windows.Add(window);
        _lastActive = window;
        window.Show();
        window.Activate();
        return window;
    }

    public void SaveSession()
    {
        var window = _lastActive ?? _windows.LastOrDefault();
        if (window is null)
        {
            return;
        }

        var state = _sessions.Load() ?? new SessionState();
        window.CaptureSession(state);
        _sessions.Save(state);
    }

    public void CloseAll()
    {
        SaveSession();
        foreach (var window in _windows.ToList())
        {
            window.Closing -= OnWindowClosing;
            window.Close();
        }
    }

    public void ForEachViewModel(Action<MainViewModel> action)
    {
        foreach (var window in _windows)
        {
            action(window.ViewModel);
        }
    }

    private Location StartLocation() => MainViewModel.StartLocationFor(_services.Config.Current);

    private static void OpenTarget(MainViewModel viewModel, string path)
    {
        var text = path.Trim().Trim('"');
        var expanded = Environment.ExpandEnvironmentVariables(text);
        if (Path.IsPathFullyQualified(expanded) && !expanded.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            if (File.Exists(expanded) && !string.Equals(Path.GetExtension(expanded), ".zip", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(expanded) is { Length: > 0 } parent)
            {
                viewModel.AddTab(Location.FileSystem(parent)).RequestSelect(expanded);
                return;
            }

            viewModel.AddTab(File.Exists(expanded) ? Location.Zip(expanded, string.Empty) : Location.FileSystem(expanded));
            return;
        }

        var tab = viewModel.AddTab(Location.Home);
        _ = tab.NavigateToInputAsync(text);
    }

    private void OnNewWindowRequested(object? sender, EventArgs e)
    {
        var source = sender as MainWindow;
        var location = source?.ViewModel.SelectedTab?.Current ?? StartLocation();
        var state = new SessionState();
        source?.CaptureSession(state);
        OpenWindow([location], 0, state);
    }

    private void ScheduleSave() => _saveDebounce.Trigger();

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (sender is MainWindow window && _windows.Count == 1)
        {
            _lastActive = window;
            SaveSession();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is not MainWindow window)
        {
            return;
        }

        _windows.Remove(window);
        if (ReferenceEquals(_lastActive, window))
        {
            _lastActive = _windows.LastOrDefault();
        }

        if (_windows.Count == 0)
        {
            _saveDebounce.Cancel();
            LastWindowClosed?.Invoke(this, EventArgs.Empty);
        }
    }
}
