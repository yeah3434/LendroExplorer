using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LendroExplorer.Core.Settings;
using LendroExplorer.Localization;
using LendroExplorer.Services;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views;

public sealed partial class MainWindow : Window
{
    private static readonly (ModifierKeys Modifiers, Key Key, string Command)[] ExtraGlobalGestures =
    [
        (ModifierKeys.Control, Key.L, "nav.address"),
        (ModifierKeys.None, Key.F4, "nav.address"),
        (ModifierKeys.Control, Key.E, "search.folder"),
        (ModifierKeys.None, Key.F3, "search.folder"),
        (ModifierKeys.Control, Key.R, "nav.refresh"),
        (ModifierKeys.Control, Key.F4, "tab.close"),
        (ModifierKeys.Control, Key.PageDown, "tab.next"),
        (ModifierKeys.Control, Key.PageUp, "tab.previous"),
        (ModifierKeys.Control | ModifierKeys.Shift, Key.P, "palette.open"),
        (ModifierKeys.None, Key.BrowserBack, "nav.back"),
        (ModifierKeys.None, Key.BrowserForward, "nav.forward"),
        (ModifierKeys.None, Key.BrowserRefresh, "nav.refresh"),
        (ModifierKeys.None, Key.BrowserSearch, "search.global"),
        (ModifierKeys.None, Key.BrowserHome, "nav.home"),
        (ModifierKeys.Control, Key.OemPlus, "view.zoomin"),
        (ModifierKeys.Control, Key.Add, "view.zoomin"),
        (ModifierKeys.Control, Key.OemMinus, "view.zoomout"),
        (ModifierKeys.Control, Key.Subtract, "view.zoomout")
    ];

    private static readonly (ModifierKeys Modifiers, Key Key, string Command)[] ExtraListGestures =
    [
        (ModifierKeys.Control, Key.Insert, "file.copy"),
        (ModifierKeys.Shift, Key.Insert, "file.paste"),
        (ModifierKeys.Shift, Key.Delete, "file.deletepermanent"),
        (ModifierKeys.Control, Key.D, "file.delete")
    ];

    private static readonly HashSet<string> GlobalCommandPrefixes = ["nav.", "search.", "tab.", "window.", "palette.", "view."];

    private readonly MainViewModel _vm;
    private readonly Dictionary<TabViewModel, TabPage> _pages = [];
    private readonly Dictionary<(ModifierKeys, Key), AppCommand> _globalGestures = [];
    private readonly Dictionary<(ModifierKeys, Key), AppCommand> _listGestures = [];
    private readonly DispatcherTimer _tabHoverTimer;
    private WindowChromeHelper? _chrome;
    private TabViewModel? _observedTab;
    private TabViewModel? _dragTab;
    private TabViewModel? _hoverTab;
    private Point _dragStart;
    private bool _dragging;
    private bool _globalSearch;
    private bool _syncingSearch;
    private double _previewWidth = 320;

    public MainWindow(MainViewModel viewModel)
    {
        _vm = viewModel;
        InitializeComponent();
        DataContext = _vm;
        Address.Main = _vm;
        Address.EditFinished += (_, _) => FocusCurrentList();
        _tabHoverTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(550), DispatcherPriority.Input, OnTabHoverElapsed, Dispatcher);
        _tabHoverTimer.Stop();

        BuildGestureTables();
        _vm.Tabs.CollectionChanged += (_, _) => SyncPages();
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.UiRequested += OnUiRequested;
        Loc.Instance.LanguageChanged += OnLanguageChanged;

        TabStrip.PreviewMouseLeftButtonDown += OnTabStripMouseDown;
        TabStrip.PreviewMouseMove += OnTabStripMouseMove;
        TabStrip.PreviewMouseLeftButtonUp += OnTabStripMouseUp;
        TabStrip.LostMouseCapture += (_, _) => EndTabDrag();
        TabStrip.PreviewMouseDown += OnTabStripMiddleDown;
        TabStrip.ContextMenuOpening += OnTabContextMenu;
        TabStrip.ContextMenu = new ContextMenu();
        TabStrip.AllowDrop = true;
        TabStrip.DragOver += OnTabStripDragOver;
        TabStrip.DragLeave += (_, _) => CancelTabHover();
        TabStrip.Drop += (_, _) => CancelTabHover();

        BackButton.ContextMenu = new ContextMenu();
        ForwardButton.ContextMenu = new ContextMenu();

        PreviewKeyDown += OnPreviewKeyDown;
        KeyDown += OnKeyDown;
        PreviewMouseDown += OnWindowMouseDown;
        StateChanged += (_, _) => UpdateMaximizeGlyph();
        SourceInitialized += OnSourceInitialized;
        Activated += (_, _) => WindowActivated?.Invoke(this, EventArgs.Empty);
        Closed += OnClosed;

        SyncPages();
        ObserveTab(_vm.SelectedTab);
        ApplyPreviewVisibility();
        UpdateMaximizeGlyph();
        UpdateSearchPlaceholder();
        UpdateToastTone();
        UpdateTitle();
    }

    public event EventHandler? NewWindowRequested;

    public event EventHandler? WindowActivated;

    public event EventHandler? LayoutChanged;

    public MainViewModel ViewModel => _vm;

    public void ApplySession(SessionState state)
    {
        Width = Math.Max(MinWidth, state.Width);
        Height = Math.Max(MinHeight, state.Height);
        if (state.Left is { } left && state.Top is { } top && IsOnScreen(left, top, Width, Height))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        SidebarColumn.Width = new GridLength(Math.Clamp(state.SidebarWidth, SidebarColumn.MinWidth, SidebarColumn.MaxWidth));
        _previewWidth = Math.Clamp(state.PreviewWidth, PreviewColumn.MinWidth, PreviewColumn.MaxWidth);
        ApplyPreviewVisibility();
        if (state.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    public void CaptureSession(SessionState state)
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!bounds.IsEmpty && !double.IsNaN(bounds.Left))
        {
            state.Left = bounds.Left;
            state.Top = bounds.Top;
            state.Width = bounds.Width;
            state.Height = bounds.Height;
        }

        state.Maximized = WindowState == WindowState.Maximized;
        state.SidebarWidth = SidebarColumn.ActualWidth > 0 ? SidebarColumn.ActualWidth : SidebarColumn.Width.Value;
        state.PreviewWidth = _vm.IsPreviewVisible && PreviewColumn.ActualWidth > 0 ? PreviewColumn.ActualWidth : _previewWidth;
        state.Tabs = [.. _vm.SessionKeys()];
        state.SelectedIndex = _vm.SelectedIndex;
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
        Activate();
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != 0)
        {
            Shell.Interop.NativeMethods.SetForegroundWindow(handle);
        }

        FocusCurrentList();
    }

    private static bool IsOnScreen(double left, double top, double width, double height)
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var window = new Rect(left, top, width, Math.Min(height, 60));
        window.Intersect(screen);
        return !window.IsEmpty && window.Width >= 120;
    }

    private static TabViewModel? TabFromSource(object source)
    {
        var current = source as DependencyObject;
        while (current is not null)
        {
            if (current is ListBoxItem { DataContext: TabViewModel tab })
            {
                return tab;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private static bool IsTextInput(object? element)
    {
        return element is TextBoxBase or PasswordBox || (element is ComboBox { IsEditable: true });
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _vm.Owner = new WindowInteropHelper(this).Handle;
        _chrome = WindowChromeHelper.Attach(this, RootBorder, MaximizeButton);
        _chrome.FullScreenChanged += (_, _) => UpdateMaximizeGlyph();
        _vm.Services.Theme.Attach(this);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Loc.Instance.LanguageChanged -= OnLanguageChanged;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.UiRequested -= OnUiRequested;
        ObserveTab(null);
        foreach (var page in _pages.Values)
        {
            page.Dispose();
        }

        _pages.Clear();
        _vm.Dispose();
    }

    private void BuildGestureTables()
    {
        foreach (var command in _vm.Commands)
        {
            if (!GestureText.TryParse(command.Gesture, out var key, out var modifiers))
            {
                continue;
            }

            var global = GlobalCommandPrefixes.Any(prefix => command.Id.StartsWith(prefix, StringComparison.Ordinal));
            if (command.Id is "file.open" or "file.properties" && !global)
            {
                continue;
            }

            (global ? _globalGestures : _listGestures)[(modifiers, key)] = command;
        }

        foreach (var (modifiers, key, id) in ExtraGlobalGestures)
        {
            _globalGestures[(modifiers, key)] = _vm.Command(id);
        }

        foreach (var (modifiers, key, id) in ExtraListGestures)
        {
            _listGestures[(modifiers, key)] = _vm.Command(id);
        }

        _listGestures[(ModifierKeys.Alt, Key.Enter)] = _vm.Command("file.properties");
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm.Palette.IsOpen)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt);

        if (modifiers == ModifierKeys.Control && key is >= Key.D1 and <= Key.D9 && _vm.Tabs.Count > 0)
        {
            var index = key == Key.D9 ? _vm.Tabs.Count - 1 : Math.Min(_vm.Tabs.Count - 1, key - Key.D1);
            _vm.SelectedTab = _vm.Tabs[index];
            e.Handled = true;
            return;
        }

        if (key == Key.Escape && _chrome?.IsFullScreen == true && !IsTextInput(Keyboard.FocusedElement))
        {
            _chrome.ToggleFullScreen();
            e.Handled = true;
            return;
        }

        if (_globalGestures.TryGetValue((modifiers, key), out var command))
        {
            if (IsTextInput(Keyboard.FocusedElement) && command.Id is "view.zoomin" or "view.zoomout")
            {
                return;
            }

            command.TryExecute();
            e.Handled = true;
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || _vm.Palette.IsOpen || IsTextInput(Keyboard.FocusedElement) || _vm.SelectedTab is not { IsSettings: false })
        {
            return;
        }

        if (Keyboard.FocusedElement is DependencyObject focused && Sidebar.IsAncestorOf(focused))
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt);
        if (_listGestures.TryGetValue((modifiers, key), out var command))
        {
            command.TryExecute();
            e.Handled = true;
        }
    }

    private void OnWindowMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1)
        {
            _vm.Command("nav.back").TryExecute();
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.XButton2)
        {
            _vm.Command("nav.forward").TryExecute();
            e.Handled = true;
        }
    }

    private void OnUiRequested(object? sender, UiRequest request)
    {
        switch (request)
        {
            case UiRequest.FocusAddress:
                Address.BeginEdit();
                break;
            case UiRequest.FocusSearch:
                FocusSearch(false);
                break;
            case UiRequest.FocusGlobalSearch:
                FocusSearch(true);
                break;
            case UiRequest.FocusList:
                FocusCurrentList();
                break;
            case UiRequest.SelectAll:
                CurrentPage?.Folder.SelectAll();
                break;
            case UiRequest.SelectNone:
                CurrentPage?.Folder.SelectNone();
                break;
            case UiRequest.InvertSelection:
                CurrentPage?.Folder.InvertSelection();
                break;
            case UiRequest.ToggleFullScreen:
                _chrome?.ToggleFullScreen();
                break;
            case UiRequest.BeginRename:
                CurrentPage?.Folder.RevealRename();
                break;
            case UiRequest.OpenPalette:
                _vm.Palette.Open();
                break;
            case UiRequest.CloseWindow:
                Close();
                break;
            case UiRequest.NewWindow:
                NewWindowRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.SelectedTab):
                ObserveTab(_vm.SelectedTab);
                ShowCurrentPage();
                UpdateTitle();
                LayoutChanged?.Invoke(this, EventArgs.Empty);
                break;
            case nameof(MainViewModel.IsPreviewVisible):
                ApplyPreviewVisibility();
                break;
            case nameof(MainViewModel.IsToastError):
                UpdateToastTone();
                break;
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdateSearchPlaceholder();
        UpdateMaximizeGlyph();
        UpdateTitle();
    }

    private TabPage? CurrentPage => _vm.SelectedTab is { } tab && _pages.TryGetValue(tab, out var page) ? page : null;

    private void SyncPages()
    {
        foreach (var removed in _pages.Keys.Where(tab => !_vm.Tabs.Contains(tab)).ToList())
        {
            TabHost.Children.Remove(_pages[removed].Root);
            _pages[removed].Dispose();
            _pages.Remove(removed);
        }

        foreach (var tab in _vm.Tabs)
        {
            if (!_pages.ContainsKey(tab))
            {
                var page = new TabPage(tab, _vm);
                _pages[tab] = page;
                TabHost.Children.Add(page.Root);
            }
        }

        ShowCurrentPage();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowCurrentPage()
    {
        foreach (var (tab, page) in _pages)
        {
            var visible = ReferenceEquals(tab, _vm.SelectedTab);
            page.Root.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible)
            {
                page.UpdateMode();
            }
        }
    }

    private void FocusCurrentList()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (CurrentPage is { } page)
            {
                if (_vm.SelectedTab?.IsSettings == true)
                {
                    page.Settings?.Focus();
                }
                else
                {
                    page.Folder.FocusList();
                }
            }
        });
    }

    private void ObserveTab(TabViewModel? tab)
    {
        if (_observedTab is not null)
        {
            _observedTab.PropertyChanged -= OnTabPropertyChanged;
        }

        _observedTab = tab;
        if (tab is not null)
        {
            tab.PropertyChanged += OnTabPropertyChanged;
        }

        SyncSearchBox();
        UpdateSearchPlaceholder();
    }

    private void OnTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TabViewModel.Current):
                SyncSearchBox();
                UpdateSearchPlaceholder();
                CurrentPage?.UpdateMode();
                LayoutChanged?.Invoke(this, EventArgs.Empty);
                break;
            case nameof(TabViewModel.Title):
                UpdateTitle();
                UpdateSearchPlaceholder();
                break;
            case nameof(TabViewModel.FilterText):
                SyncSearchBox();
                break;
            case nameof(TabViewModel.IsSettings):
                CurrentPage?.UpdateMode();
                break;
        }
    }

    private void UpdateTitle()
    {
        var product = Loc.Get("App_Name");
        Title = _vm.SelectedTab is { } tab && !string.IsNullOrEmpty(tab.Title) ? tab.Title + " - " + product : product;
    }

    private void UpdateMaximizeGlyph()
    {
        var maximized = WindowState == WindowState.Maximized || _chrome?.IsFullScreen == true;
        MaximizeGlyph.Data = (Geometry)FindResource(maximized ? "IconRestore" : "IconMaximize");
        MaximizeButton.ToolTip = Loc.Get(maximized ? "Window_Restore" : "Window_Maximize");
    }

    private void UpdateToastTone()
    {
        ToastIcon.Data = (Geometry)FindResource(_vm.IsToastError ? "IconInfo" : "IconCheck");
        ToastIcon.SetResourceReference(ForegroundProperty, _vm.IsToastError ? "DangerBrush" : "SuccessBrush");
    }

    private void ApplyPreviewVisibility()
    {
        if (_vm.IsPreviewVisible)
        {
            PreviewColumn.MinWidth = 200;
            PreviewColumn.Width = new GridLength(_previewWidth);
            PreviewSplitterColumn.Width = new GridLength(5);
            PreviewHost.Visibility = Visibility.Visible;
            PreviewSplitter.Visibility = Visibility.Visible;
        }
        else
        {
            if (PreviewColumn.ActualWidth > 0)
            {
                _previewWidth = PreviewColumn.ActualWidth;
            }

            PreviewColumn.MinWidth = 0;
            PreviewColumn.Width = new GridLength(0);
            PreviewSplitterColumn.Width = new GridLength(0);
            PreviewHost.Visibility = Visibility.Collapsed;
            PreviewSplitter.Visibility = Visibility.Collapsed;
        }
    }

    private void OnSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_vm.IsPreviewVisible && PreviewColumn.ActualWidth > 0)
        {
            _previewWidth = PreviewColumn.ActualWidth;
        }

        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e)
    {
        if (_chrome?.IsFullScreen == true)
        {
            _chrome.ToggleFullScreen();
            return;
        }

        WindowChromeHelper.ToggleMaximize(this);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void FocusSearch(bool global)
    {
        _globalSearch = global || _vm.SelectedTab?.Current.Kind is not (LocationKind.FileSystem or LocationKind.Zip or LocationKind.Search);
        GlobalToggle.IsChecked = _globalSearch;
        UpdateSearchPlaceholder();
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void OnGlobalToggled(object sender, RoutedEventArgs e)
    {
        _globalSearch = GlobalToggle.IsChecked == true;
        GlobalGlyph.SetResourceReference(ForegroundProperty, _globalSearch ? "AccentBrush" : "TextSecondaryBrush");
        UpdateSearchPlaceholder();
        if (_globalSearch && _vm.SelectedTab is { IsSearch: false } tab && tab.FilterText.Length > 0)
        {
            tab.FilterText = string.Empty;
        }
    }

    private void OnSearchFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        SearchFrame.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
    }

    private void OnSearchBlur(object sender, KeyboardFocusChangedEventArgs e)
    {
        SearchFrame.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_syncingSearch || _globalSearch || _vm.SelectedTab is not { IsSettings: false } tab)
        {
            return;
        }

        tab.FilterText = SearchBox.Text;
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                SubmitSearch();
                break;
            case Key.Escape:
                e.Handled = true;
                _syncingSearch = true;
                SearchBox.Clear();
                _syncingSearch = false;
                if (_vm.SelectedTab is { } tab)
                {
                    tab.FilterText = string.Empty;
                }

                FocusCurrentList();
                break;
            case Key.Down:
                e.Handled = true;
                FocusCurrentList();
                break;
        }
    }

    private void SubmitSearch()
    {
        var query = SearchBox.Text.Trim();
        if (query.Length == 0 || _vm.SelectedTab is not { } tab)
        {
            return;
        }

        var scope = _globalSearch ? string.Empty : SearchScopeFor(tab.Current);
        _ = tab.NavigateAsync(Location.Search(scope, query));
        FocusCurrentList();
    }

    private static string SearchScopeFor(Location location)
    {
        return location.Kind switch
        {
            LocationKind.FileSystem => location.Path,
            LocationKind.Zip => location.Path,
            LocationKind.Search => location.Path,
            _ => string.Empty
        };
    }

    private void SyncSearchBox()
    {
        if (_vm.SelectedTab is not { } tab)
        {
            return;
        }

        string text;
        if (tab.IsSearch)
        {
            _globalSearch = string.IsNullOrEmpty(tab.Current.Path);
            text = tab.FilterText.Length > 0 ? tab.FilterText : tab.Current.Query;
        }
        else
        {
            text = tab.FilterText;
            if (tab.Current.Kind is not (LocationKind.FileSystem or LocationKind.Zip) && text.Length == 0)
            {
                _globalSearch = true;
            }
            else if (text.Length > 0)
            {
                _globalSearch = false;
            }
        }

        _syncingSearch = true;
        GlobalToggle.IsChecked = _globalSearch;
        if (!string.Equals(SearchBox.Text, text, StringComparison.Ordinal) && !(tab.IsSearch && SearchBox.IsKeyboardFocused))
        {
            SearchBox.Text = text;
        }

        _syncingSearch = false;
        SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateSearchPlaceholder()
    {
        var tab = _vm.SelectedTab;
        if (_globalSearch || tab is null)
        {
            SearchPlaceholder.Text = Loc.Get("Search_PlaceholderGlobal");
            return;
        }

        var scopeTitle = tab.IsSearch && tab.Current.Path.Length > 0 ? System.IO.Path.GetFileName(tab.Current.Path.TrimEnd('\\')) : tab.Title;
        SearchPlaceholder.Text = Loc.Format("Search_Placeholder", string.IsNullOrEmpty(scopeTitle) ? tab.Current.Path : scopeTitle);
    }

    private void OnNewMenu(object sender, RoutedEventArgs e)
    {
        var item = MenuFactory.NewMenu(_vm);
        OpenDropDown(NewButton, item);
    }

    private void OnSortMenu(object sender, RoutedEventArgs e) => OpenDropDown(SortButton, MenuFactory.SortMenu(_vm));

    private void OnViewMenu(object sender, RoutedEventArgs e) => OpenDropDown(ViewButton, MenuFactory.ViewMenu(_vm));

    private void OnGroupMenu(object sender, RoutedEventArgs e) => OpenDropDown(GroupButton, MenuFactory.GroupMenu(_vm));

    private void OnMoreMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        menu.Items.Add(MenuFactory.Command(_vm, "file.undo"));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuFactory.Command(_vm, "file.selectall"));
        menu.Items.Add(MenuFactory.Command(_vm, "file.selectnone"));
        menu.Items.Add(MenuFactory.Command(_vm, "file.invert"));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuFactory.Command(_vm, "file.copypath"));
        menu.Items.Add(MenuFactory.Command(_vm, "file.terminal"));
        menu.Items.Add(MenuFactory.Command(_vm, "file.properties"));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuFactory.Command(_vm, "window.new"));
        menu.Items.Add(MenuFactory.Command(_vm, "window.fullscreen"));
        menu.Items.Add(MenuFactory.Command(_vm, "nav.recyclebin"));
        menu.Items.Add(MenuFactory.Command(_vm, "nav.settings"));
        ShowMenu(MoreButton, menu);
    }

    private void OpenDropDown(FrameworkElement anchor, MenuItem source)
    {
        var menu = new ContextMenu();
        var children = source.Items.Cast<object>().ToList();
        source.Items.Clear();
        foreach (var child in children)
        {
            menu.Items.Add(child);
        }

        ShowMenu(anchor, menu);
    }

    private static void ShowMenu(FrameworkElement anchor, ContextMenu menu)
    {
        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Bottom;
        menu.VerticalOffset = 4;
        menu.IsOpen = true;
    }

    private void OnHistoryMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (sender is Button button)
        {
            OpenHistoryMenu(button);
        }
    }

    private bool OpenHistoryMenu(Button button)
    {
        if (_vm.SelectedTab is not { } tab)
        {
            return false;
        }

        var back = Equals(button.Tag, "back");
        var entries = (back ? tab.BackHistory : tab.ForwardHistory).Take(16).ToList();
        if (entries.Count == 0)
        {
            return false;
        }

        var menu = new ContextMenu();
        for (var index = 0; index < entries.Count; index++)
        {
            var steps = index + 1;
            var entry = entries[index];
            menu.Items.Add(MenuFactory.Action(_vm.Services.Resolver.GetTitle(entry.Location), null, null, () => _ = back ? tab.GoBackAsync(steps) : tab.GoForwardAsync(steps)));
        }

        ShowMenu(button, menu);
        return true;
    }

    private void OnTabStripMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindAncestor<ButtonBase>(source) is not null)
        {
            _dragTab = null;
            return;
        }

        _dragTab = TabFromSource(e.OriginalSource);
        _dragStart = e.GetPosition(TabStrip);
        _dragging = false;
        if (_dragTab is not null && e.ClickCount == 2)
        {
            _vm.Command("tab.duplicate").TryExecute(_dragTab);
            _dragTab = null;
            e.Handled = true;
        }
    }

    private void OnTabStripMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragTab is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var position = e.GetPosition(TabStrip);
        if (!_dragging)
        {
            if (Math.Abs(position.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance)
            {
                return;
            }

            _dragging = true;
            TabStrip.CaptureMouse();
        }

        var target = TabIndexAt(position.X);
        var current = _vm.Tabs.IndexOf(_dragTab);
        if (target >= 0 && current >= 0 && target != current)
        {
            _vm.MoveTab(_dragTab, target);
            _vm.SelectedTab = _dragTab;
        }
    }

    private void OnTabStripMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            e.Handled = true;
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }

        EndTabDrag();
    }

    private void EndTabDrag()
    {
        var wasDragging = _dragging;
        _dragging = false;
        _dragTab = null;
        if (wasDragging && TabStrip.IsMouseCaptured)
        {
            TabStrip.ReleaseMouseCapture();
        }
    }

    private int TabIndexAt(double x)
    {
        for (var index = 0; index < _vm.Tabs.Count; index++)
        {
            if (TabStrip.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement container)
            {
                continue;
            }

            var left = container.TranslatePoint(new Point(0, 0), TabStrip).X;
            if (x >= left && x < left + container.ActualWidth)
            {
                return index;
            }
        }

        return x < 0 ? 0 : _vm.Tabs.Count - 1;
    }

    private void OnTabStripMiddleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle)
        {
            return;
        }

        if (TabFromSource(e.OriginalSource) is { } tab)
        {
            _vm.CloseTab(tab);
            e.Handled = true;
        }
    }

    private void OnTabContextMenu(object sender, ContextMenuEventArgs e)
    {
        var tab = TabFromSource(e.OriginalSource);
        if (tab is null)
        {
            e.Handled = true;
            return;
        }

        var menu = TabStrip.ContextMenu!;
        menu.Items.Clear();
        menu.Items.Add(MenuFactory.Command(_vm, "tab.new"));
        menu.Items.Add(MenuFactory.Command(_vm, "tab.duplicate", tab));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuFactory.Command(_vm, "tab.close", tab));
        menu.Items.Add(MenuFactory.Command(_vm, "tab.closeothers", tab));
    }

    private void OnTabStripDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.None;
        e.Handled = true;
        var tab = TabFromSource(e.OriginalSource);
        if (tab is null || ReferenceEquals(tab, _vm.SelectedTab))
        {
            CancelTabHover();
            return;
        }

        if (!ReferenceEquals(tab, _hoverTab))
        {
            _hoverTab = tab;
            _tabHoverTimer.Stop();
            _tabHoverTimer.Start();
        }
    }

    private void OnTabHoverElapsed(object? sender, EventArgs e)
    {
        _tabHoverTimer.Stop();
        if (_hoverTab is not null && _vm.Tabs.Contains(_hoverTab))
        {
            _vm.SelectedTab = _hoverTab;
        }

        _hoverTab = null;
    }

    private void CancelTabHover()
    {
        _tabHoverTimer.Stop();
        _hoverTab = null;
    }

    private static T? FindAncestor<T>(DependencyObject source)
        where T : DependencyObject
    {
        var current = source;
        while (current is not null and not ListBoxItem)
        {
            if (current is T match)
            {
                return match;
            }

            current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private sealed class TabPage : IDisposable
    {
        private readonly TabViewModel _tab;
        private readonly MainViewModel _main;

        public TabPage(TabViewModel tab, MainViewModel main)
        {
            _tab = tab;
            _main = main;
            Folder = new FolderView { Main = main, DataContext = tab };
            Root = new Grid();
            Root.Children.Add(Folder);
            UpdateMode();
        }

        public Grid Root { get; }

        public FolderView Folder { get; }

        public SettingsView? Settings { get; private set; }

        public void UpdateMode()
        {
            if (_tab.IsSettings)
            {
                if (Settings is null)
                {
                    Settings = new SettingsView(_main);
                    Root.Children.Add(Settings);
                }

                Settings.Visibility = Visibility.Visible;
                Folder.Visibility = Visibility.Collapsed;
            }
            else
            {
                Folder.Visibility = Visibility.Visible;
                if (Settings is not null)
                {
                    Root.Children.Remove(Settings);
                    Settings.Release();
                    Settings = null;
                }
            }
        }

        public void Dispose()
        {
            Settings?.Release();
            Root.Children.Clear();
        }
    }
}
