using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using LendroExplorer.Core.Paths;
using LendroExplorer.Core.Settings;
using LendroExplorer.FileOps;
using LendroExplorer.Localization;
using LendroExplorer.Services;
using LendroExplorer.Shell;
using LendroExplorer.ViewModels;
using LendroExplorer.Views.Controls;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace LendroExplorer.Views;

public sealed partial class FolderView : UserControl
{
    public static readonly DependencyProperty ItemWidthProperty = DependencyProperty.Register(
        nameof(ItemWidth), typeof(double), typeof(FolderView), new PropertyMetadata(260d));

    public static readonly DependencyProperty ItemHeightProperty = DependencyProperty.Register(
        nameof(ItemHeight), typeof(double), typeof(FolderView), new PropertyMetadata(28d));

    private static readonly ColumnDefinitionInfo[] ColumnCatalog =
    [
        new("name", "Column_Name", "CellName", 320, SortColumn.Name),
        new("location", "Column_Location", "CellLocation", 260, SortColumn.Location),
        new("modified", "Column_Modified", "CellModified", 170, SortColumn.Modified),
        new("type", "Column_Type", "CellType", 170, SortColumn.Type),
        new("size", "Column_Size", "CellSize", 100, SortColumn.Size),
        new("created", "Column_Created", "CellCreated", 170, SortColumn.Created),
        new("attributes", "Column_Attributes", "CellAttributes", 90, null)
    ];

    private static readonly string[] DefaultColumnOrder = ["name", "modified", "type", "size"];

    private readonly Dictionary<GridViewColumn, ColumnDefinitionInfo> _columns = [];
    private readonly DebouncedAction _saveColumns;
    private TabViewModel? _tab;
    private ListBox? _active;
    private VirtualizingWrapPanel? _wrapPanel;
    private bool _restoringSelection;
    private bool _rebuildingColumns;
    private string? _lastLocationKey;
    private Point _dragStart;
    private bool _dragArmed;
    private FileItem? _deferredSelect;
    private ListBoxItem? _dropContainer;
    private int _anchorIndex = -1;
    private bool _columnsShowLocation;

    public FolderView()
    {
        InitializeComponent();
        _saveColumns = new DebouncedAction(TimeSpan.FromMilliseconds(700), () => Dispatcher.InvokeAsync(SaveColumns));
        DataContextChanged += OnDataContextChanged;
        Unloaded += (_, _) => _saveColumns.Cancel();
        foreach (var list in new ListBox[] { DetailsList, WrapList })
        {
            list.SelectionChanged += OnSelectionChanged;
            list.MouseDoubleClick += OnDoubleClick;
            list.PreviewMouseLeftButtonDown += OnPreviewLeftDown;
            list.PreviewMouseLeftButtonUp += OnPreviewLeftUp;
            list.PreviewMouseMove += OnPreviewMouseMove;
            list.PreviewMouseDown += OnPreviewMouseDown;
            list.PreviewKeyDown += OnListKeyDown;
            list.PreviewMouseWheel += OnPreviewWheel;
            list.ContextMenuOpening += OnContextMenuOpening;
            list.DragEnter += OnDragOver;
            list.DragOver += OnDragOver;
            list.DragLeave += OnDragLeave;
            list.Drop += OnDrop;
            RenameBehavior.AddCommittedHandler(list, OnRenameCommitted);
        }

        DetailsList.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(OnHeaderClick));
        DetailsGrid.Columns.CollectionChanged += OnColumnsChanged;
    }

    public double ItemWidth
    {
        get => (double)GetValue(ItemWidthProperty);
        set => SetValue(ItemWidthProperty, value);
    }

    public double ItemHeight
    {
        get => (double)GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    public MainViewModel? Main { get; set; }

    public void FocusList()
    {
        if (_active is null)
        {
            return;
        }

        var target = _active.SelectedItem ?? (_active.Items.Count > 0 ? FirstFileItem() : null);
        if (target is not null && FocusContainer(target))
        {
            return;
        }

        _active.Focus();
    }

    public void SelectAll()
    {
        if (_tab is null || _active is null)
        {
            return;
        }

        ReplaceSelection(_tab.Entries.OfType<FileItem>().ToList());
    }

    public void SelectNone()
    {
        ReplaceSelection([]);
    }

    public void InvertSelection()
    {
        if (_tab is null || _active is null)
        {
            return;
        }

        var selected = new HashSet<FileItem>(_active.SelectedItems.OfType<FileItem>());
        ReplaceSelection(_tab.Entries.OfType<FileItem>().Where(item => !selected.Contains(item)).ToList());
    }

    public void RevealRename()
    {
        if (_tab?.Selection is [{ } item])
        {
            _active?.ScrollIntoView(item);
        }
    }

    private object? FirstFileItem() => _active?.Items.OfType<FileItem>().FirstOrDefault();

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_tab is not null)
        {
            _tab.PropertyChanged -= OnTabPropertyChanged;
            _tab.EntriesReset -= OnEntriesReset;
            _tab.SelectPathRequested -= OnSelectPathRequested;
        }

        _tab = e.NewValue as TabViewModel;
        if (_tab is not null)
        {
            _tab.PropertyChanged += OnTabPropertyChanged;
            _tab.EntriesReset += OnEntriesReset;
            _tab.SelectPathRequested += OnSelectPathRequested;
        }

        ApplyView();
    }

    private void OnTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TabViewModel.View):
                ApplyView();
                break;
            case nameof(TabViewModel.Sort):
            case nameof(TabViewModel.Descending):
                UpdateHeaders();
                break;
            case nameof(TabViewModel.Current):
                if (_tab is not null && _tab.ShowLocationColumn != _columnsShowLocation && _tab.View == ViewMode.Details)
                {
                    BuildColumns();
                }

                UpdateMessageIcon();
                break;
        }
    }

    private void UpdateMessageIcon()
    {
        if (_tab is null)
        {
            return;
        }

        var key = _tab.IsError ? "IconInfo" : _tab.IsSearch ? "IconSearch" : "IconFolder";
        if (TryFindResource(key) is Geometry geometry)
        {
            MessageIcon.Data = geometry;
        }
    }

    private void ApplyView()
    {
        if (_tab is null)
        {
            DetailsList.ItemsSource = null;
            WrapList.ItemsSource = null;
            _active = null;
            return;
        }

        var keepFocus = _active?.IsKeyboardFocusWithin == true;
        var selection = _tab.Selection.ToList();
        if (_tab.View == ViewMode.Details)
        {
            WrapList.ItemsSource = null;
            WrapList.Visibility = Visibility.Collapsed;
            if (_columns.Count == 0 || _tab.ShowLocationColumn != _columnsShowLocation)
            {
                BuildColumns();
            }

            DetailsList.ItemsSource = _tab.Entries;
            DetailsList.Visibility = Visibility.Visible;
            _active = DetailsList;
        }
        else
        {
            DetailsList.ItemsSource = null;
            DetailsList.Visibility = Visibility.Collapsed;
            var (width, height, template) = _tab.View switch
            {
                ViewMode.List => (260d, 28d, "ListTemplate"),
                ViewMode.Tiles => (300d, 70d, "TilesTemplate"),
                ViewMode.IconsSmall => (230d, 28d, "IconsSmallTemplate"),
                ViewMode.IconsMedium => (108d, 120d, "IconsMediumTemplate"),
                ViewMode.IconsLarge => (136d, 160d, "IconsLargeTemplate"),
                _ => (276d, 300d, "IconsExtraLargeTemplate")
            };
            ItemWidth = width;
            ItemHeight = height;
            WrapList.ItemTemplate = (DataTemplate)FindResource(template);
            WrapList.ItemsSource = _tab.Entries;
            WrapList.Visibility = Visibility.Visible;
            _active = WrapList;
            _wrapPanel = null;
        }

        UpdateMessageIcon();
        _lastLocationKey = _tab.Current.Key;
        RestoreSelection(selection);
        if (keepFocus)
        {
            Dispatcher.InvokeAsync(FocusList, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void OnEntriesReset(object? sender, EventArgs e)
    {
        if (_tab is null || _active is null)
        {
            return;
        }

        var key = _tab.Current.Key;
        if (!string.Equals(key, _lastLocationKey, StringComparison.OrdinalIgnoreCase))
        {
            _lastLocationKey = key;
            _anchorIndex = -1;
            ScrollToTop();
            return;
        }

        if (_tab.Selection.Count > 0 && _active.SelectedItems.Count != _tab.Selection.Count)
        {
            RestoreSelection(_tab.Selection.ToList());
        }
    }

    private void ScrollToTop()
    {
        if (_active is not null && FindDescendant<ScrollViewer>(_active) is { } viewer)
        {
            viewer.ScrollToTop();
            viewer.ScrollToLeftEnd();
        }
    }

    private void RestoreSelection(IReadOnlyList<FileItem> previous)
    {
        if (_tab is null || _active is null || previous.Count == 0)
        {
            return;
        }

        var current = previous.Select(item => _tab.FindItem(item.Path)).OfType<FileItem>().ToList();
        if (current.Count == 0)
        {
            return;
        }

        _restoringSelection = true;
        try
        {
            ReplaceSelection(current);
        }
        finally
        {
            _restoringSelection = false;
        }
    }

    private void ReplaceSelection(IReadOnlyList<FileItem> items)
    {
        switch (_active)
        {
            case FileListView details:
                details.ReplaceSelection(items);
                break;
            case FileListBox wrap:
                wrap.ReplaceSelection(items);
                break;
        }

        if (!_restoringSelection)
        {
            PushSelection();
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _active) || _restoringSelection)
        {
            return;
        }

        PushSelection();
    }

    private void PushSelection()
    {
        if (_tab is null || _active is null)
        {
            return;
        }

        var selection = new List<FileItem>(_active.SelectedItems.Count);
        foreach (var item in _active.SelectedItems)
        {
            if (item is FileItem file)
            {
                selection.Add(file);
            }
        }

        _tab.UpdateSelection(selection);
    }

    private void OnSelectPathRequested(object? sender, string path)
    {
        if (_tab?.FindItem(path) is not { } item || _active is null)
        {
            return;
        }

        if (_tab.Entries.Contains(item))
        {
            ReplaceSelection([item]);
            _anchorIndex = _active.Items.IndexOf(item);
            _active.ScrollIntoView(item);
            Dispatcher.InvokeAsync(() => FocusContainer(item), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        if (string.Equals(_tab.PendingRenamePath, path, StringComparison.OrdinalIgnoreCase))
        {
            _tab.PendingRenamePath = null;
            item.IsRenaming = true;
        }
    }

    private bool FocusContainer(object item)
    {
        if (_active is null)
        {
            return false;
        }

        if (_active.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem container)
        {
            _active.ScrollIntoView(item);
            _active.UpdateLayout();
            container = (_active.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem)!;
        }

        return container is not null && container.Focus();
    }

    private void OnRetry(object sender, RoutedEventArgs e)
    {
        _ = _tab?.RefreshAsync();
    }

    private void OnRenameCommitted(object? sender, RenameCommittedEventArgs e)
    {
        e.Handled = true;
        if (Main is { } main)
        {
            _ = main.CommitRenameAsync(e.Item, e.NewName);
        }

        Dispatcher.InvokeAsync(() => FocusContainer(e.Item), System.Windows.Threading.DispatcherPriority.Input);
    }

    private static T? FindAncestor<T>(DependencyObject? element)
        where T : DependencyObject
    {
        while (element is not null)
        {
            if (element is T match)
            {
                return match;
            }

            element = element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }

        return null;
    }

    private static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                return match;
            }

            var nested = FindDescendant<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private ListBoxItem? ContainerAt(DependencyObject? source)
    {
        var container = FindAncestor<ListBoxItem>(source);
        return container is not null && ReferenceEquals(ItemsControl.ItemsControlFromItemContainer(container), _active) ? container : null;
    }

    private FileItem? ItemAt(DependencyObject? source)
    {
        return ContainerAt(source) is { } container && _active?.ItemContainerGenerator.ItemFromContainer(container) is FileItem item ? item : null;
    }

    private static bool IsInScrollBar(DependencyObject? source) => FindAncestor<ScrollBar>(source) is not null;

    private static bool IsInHeader(DependencyObject? source) => FindAncestor<GridViewColumnHeader>(source) is not null || FindAncestor<GridViewHeaderRowPresenter>(source) is not null;

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || Main is null || _tab is null)
        {
            return;
        }

        if (ItemAt(e.OriginalSource as DependencyObject) is { } item && MainViewModel.LocationForItem(item, _tab.Current) is { } location)
        {
            e.Handled = true;
            _ = Main.NavigateAsync(location, newTab: true);
        }
    }

    private void OnPreviewLeftDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        _dragArmed = false;
        _deferredSelect = null;
        if (_active is null || IsInScrollBar(source) || IsInHeader(source) || FindAncestor<TextBox>(source) is not null)
        {
            return;
        }

        var container = ContainerAt(source);
        if (container is null)
        {
            if (Keyboard.Modifiers == ModifierKeys.None)
            {
                ReplaceSelection([]);
            }

            _active.Focus();
            return;
        }

        if (_active.ItemContainerGenerator.ItemFromContainer(container) is GroupHeader header)
        {
            e.Handled = true;
            _tab?.ToggleGroup(header);
            return;
        }

        if (_active.ItemContainerGenerator.ItemFromContainer(container) is not FileItem item)
        {
            return;
        }

        _dragStart = e.GetPosition(_active);
        _dragArmed = true;
        if (Keyboard.Modifiers == ModifierKeys.None && container.IsSelected && _active.SelectedItems.Count > 1 && e.ClickCount == 1)
        {
            _deferredSelect = item;
            container.Focus();
            e.Handled = true;
        }

        if (Keyboard.Modifiers != ModifierKeys.Shift)
        {
            _anchorIndex = _active.Items.IndexOf(item);
        }
    }

    private void OnPreviewLeftUp(object sender, MouseButtonEventArgs e)
    {
        _dragArmed = false;
        if (_deferredSelect is { } item)
        {
            _deferredSelect = null;
            ReplaceSelection([item]);
        }
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragArmed || e.LeftButton != MouseButtonState.Pressed || _active is null || _tab is null)
        {
            return;
        }

        var position = e.GetPosition(_active);
        if (Math.Abs(position.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(position.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragArmed = false;
        _deferredSelect = null;
        var paths = _tab.Selection.Where(item => item.IsFileSystem && item.Kind != ItemKind.Drive).Select(item => item.Path).ToList();
        if (paths.Count == 0 || _tab.Selection.Any(item => item.IsRenaming))
        {
            return;
        }

        var allowed = _tab.CanWriteHere ? DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link : DragDropEffects.Copy | DragDropEffects.Link;
        var data = ClipboardService.CreateDataObject(paths, (int)allowed);
        try
        {
            DragDrop.DoDragDrop(_active, data, allowed);
        }
        catch (COMException exception)
        {
            AppLog.Warn("Error durante el arrastre", exception);
        }
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || Main is null)
        {
            return;
        }

        if (ItemAt(e.OriginalSource as DependencyObject) is { IsRenaming: false } item)
        {
            e.Handled = true;
            var newTab = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            _ = Main.OpenItemAsync(item, newTab);
        }
    }

    private void OnPreviewWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && Main is not null)
        {
            e.Handled = true;
            Main.ZoomView(e.Delta > 0 ? 1 : -1);
        }
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (Main is null || _tab is null || _active is null || e.OriginalSource is TextBox)
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        switch (e.Key)
        {
            case Key.Enter when modifiers is ModifierKeys.None or ModifierKeys.Control:
                e.Handled = true;
                if (_tab.Selection.Count > 0)
                {
                    if (modifiers == ModifierKeys.Control)
                    {
                        Main.Command("file.opennewtab").Execute(null);
                    }
                    else
                    {
                        Main.Command("file.open").Execute(null);
                    }
                }

                return;
            case Key.Back when modifiers == ModifierKeys.None:
                e.Handled = true;
                _ = _tab.GoBackAsync();
                return;
            case Key.Escape when modifiers == ModifierKeys.None:
                if (_tab.FilterText.Length > 0)
                {
                    e.Handled = true;
                    _tab.FilterText = string.Empty;
                }

                return;
        }

        if (ReferenceEquals(_active, WrapList) && e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            e.Handled = true;
            NavigateWrap(e.Key, modifiers);
        }
    }

    private void NavigateWrap(Key key, ModifierKeys modifiers)
    {
        _wrapPanel ??= FindDescendant<VirtualizingWrapPanel>(WrapList);
        if (_wrapPanel is null || WrapList.Items.Count == 0)
        {
            return;
        }

        var current = Keyboard.FocusedElement is ListBoxItem focused ? WrapList.ItemContainerGenerator.IndexFromContainer(focused) : -1;
        if (current < 0)
        {
            current = WrapList.SelectedIndex;
        }

        var next = current < 0 ? FirstItemIndex() : _wrapPanel.Navigate(current, key);
        if (next < 0 || next >= WrapList.Items.Count)
        {
            return;
        }

        var item = WrapList.Items[next];
        if (item is not FileItem file)
        {
            return;
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            var anchor = _anchorIndex >= 0 ? _anchorIndex : Math.Max(current, 0);
            var start = Math.Min(anchor, next);
            var end = Math.Max(anchor, next);
            var range = new List<FileItem>(end - start + 1);
            for (var index = start; index <= end; index++)
            {
                if (WrapList.Items[index] is FileItem candidate)
                {
                    range.Add(candidate);
                }
            }

            ReplaceSelection(range);
        }
        else if (!modifiers.HasFlag(ModifierKeys.Control))
        {
            ReplaceSelection([file]);
            _anchorIndex = next;
        }

        WrapList.ScrollIntoView(file);
        FocusContainer(file);
    }

    private int FirstItemIndex()
    {
        for (var index = 0; index < WrapList.Items.Count; index++)
        {
            if (WrapList.Items[index] is FileItem)
            {
                return index;
            }
        }

        return -1;
    }

    private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (Main is null || _tab is null || _active is null)
        {
            return;
        }

        var source = e.OriginalSource as DependencyObject;
        if (IsInHeader(source))
        {
            ShowColumnChooser();
            return;
        }

        if (IsInScrollBar(source))
        {
            return;
        }

        var keyboard = e.CursorLeft < 0 && e.CursorTop < 0;
        FileItem? item;
        if (keyboard)
        {
            item = Keyboard.FocusedElement is ListBoxItem focused && _active.ItemContainerGenerator.ItemFromContainer(focused) is FileItem focusedItem ? focusedItem : _tab.Selection.FirstOrDefault();
        }
        else
        {
            item = ItemAt(source);
        }

        if (item is not null && !_active.SelectedItems.Contains(item))
        {
            ReplaceSelection([item]);
        }
        else if (item is null)
        {
            ReplaceSelection([]);
        }

        var window = Window.GetWindow(this);
        var screenPoint = ScreenPoint(keyboard, item);
        var extended = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        if (item is not null)
        {
            var paths = NativePaths();
            void ShowNative()
            {
                if (window is not null && paths.Count > 0)
                {
                    ShellContextMenu.ShowForItems(window, paths, screenPoint, extended, InterceptItemVerb);
                }
            }

            if (extended && !keyboard)
            {
                ShowNative();
                return;
            }

            Open(MenuFactory.ForItems(Main, ShowNative), keyboard, item);
            return;
        }

        Action? showBackground = null;
        if (_tab.FileSystemFolder is { } folder && window is not null)
        {
            showBackground = () => ShellContextMenu.ShowForBackground(window, folder, screenPoint, extended, InterceptBackgroundVerb);
        }

        if (extended && !keyboard && showBackground is not null)
        {
            showBackground();
            return;
        }

        Open(MenuFactory.ForBackground(Main, showBackground), keyboard, null);
    }

    private List<string> NativePaths()
    {
        return _tab?.Selection.Select(item => item.IsFileSystem ? item.Path : item.ParsingName).OfType<string>().ToList() ?? [];
    }

    private Point ScreenPoint(bool keyboard, FileItem? item)
    {
        if (!keyboard)
        {
            return NativeMethodsCursor();
        }

        if (item is not null && _active?.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container && PresentationSource.FromVisual(container) is not null)
        {
            return container.PointToScreen(new Point(24, container.ActualHeight / 2));
        }

        return _active is not null && PresentationSource.FromVisual(_active) is not null ? _active.PointToScreen(new Point(24, 24)) : new Point(0, 0);
    }

    private static Point NativeMethodsCursor()
    {
        return Shell.Interop.NativeMethods.GetCursorPos(out var point) ? new Point(point.X, point.Y) : new Point(0, 0);
    }

    private void Open(ContextMenu menu, bool keyboard, FileItem? item)
    {
        if (menu.Items.Count == 0 || _active is null)
        {
            return;
        }

        if (keyboard && item is not null && _active.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container)
        {
            menu.PlacementTarget = container;
            menu.Placement = PlacementMode.Bottom;
        }
        else
        {
            menu.PlacementTarget = _active;
            menu.Placement = keyboard ? PlacementMode.Center : PlacementMode.MousePoint;
        }

        menu.IsOpen = true;
    }

    private bool InterceptItemVerb(string verb)
    {
        if (Main is null || _tab is null)
        {
            return false;
        }

        switch (verb.ToLowerInvariant())
        {
            case "rename":
                Main.Command("file.rename").Execute(null);
                return true;
            case "open" or "explore" when _tab.Selection is [{ } item] && MainViewModel.LocationForItem(item, _tab.Current) is not null:
                _ = Main.OpenItemAsync(item, false);
                return true;
            case "opennewwindow" or "opennewprocess" or "opennewtab" when _tab.Selection is [{ } folder] && MainViewModel.LocationForItem(folder, _tab.Current) is not null:
                _ = Main.OpenItemAsync(folder, true);
                return true;
            case "pintohome":
                Main.Command("file.pin").Execute(null);
                return true;
            case "copyaspath":
                Main.Command("file.copypath").Execute(null);
                return true;
            default:
                return false;
        }
    }

    private bool InterceptBackgroundVerb(string verb)
    {
        if (Main is null)
        {
            return false;
        }

        switch (verb.ToLowerInvariant())
        {
            case "refresh":
                Main.Command("nav.refresh").Execute(null);
                return true;
            case "newfolder":
                Main.Command("file.newfolder").Execute(null);
                return true;
            case "pintohome":
                Main.Command("file.pin").Execute(null);
                return true;
            default:
                return false;
        }
    }

    private string? DropTargetFolder(DragEventArgs e, out ListBoxItem? container)
    {
        container = null;
        if (_tab is null || _active is null)
        {
            return null;
        }

        var hit = ContainerAt(e.OriginalSource as DependencyObject);
        if (hit is not null && _active.ItemContainerGenerator.ItemFromContainer(hit) is FileItem { IsFileSystem: true, IsFolder: true } folder)
        {
            container = hit;
            return folder.Path;
        }

        return _tab.FileSystemFolder;
    }

    private static string[]? DroppedPaths(IDataObject data)
    {
        return data.GetDataPresent(DataFormats.FileDrop) ? data.GetData(DataFormats.FileDrop) as string[] : null;
    }

    private static bool HasVirtualContent(IDataObject data)
    {
        return data.GetDataPresent("FileGroupDescriptorW") || data.GetDataPresent("Shell IDList Array");
    }

    private static DragDropEffects ChooseEffect(DragEventArgs e, IReadOnlyList<string>? sources, string target)
    {
        var allowed = e.AllowedEffects;
        DragDropEffects wanted;
        if (e.KeyStates.HasFlag(DragDropKeyStates.ControlKey))
        {
            wanted = DragDropEffects.Copy;
        }
        else if (e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey))
        {
            wanted = DragDropEffects.Move;
        }
        else if (sources is { Count: > 0 } && SameVolume(sources[0], target))
        {
            wanted = DragDropEffects.Move;
        }
        else
        {
            wanted = DragDropEffects.Copy;
        }

        if ((allowed & wanted) == 0)
        {
            wanted = (allowed & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : (allowed & DragDropEffects.Move) != 0 ? DragDropEffects.Move : DragDropEffects.None;
        }

        if (sources is not null && wanted == DragDropEffects.Move && sources.All(source => string.Equals(PathText.GetParent(source), target, StringComparison.OrdinalIgnoreCase)))
        {
            return DragDropEffects.None;
        }

        if (sources is not null && sources.Any(source => PathText.IsSameOrChild(source, target)))
        {
            return DragDropEffects.None;
        }

        return wanted;
    }

    private static bool SameVolume(string first, string second)
    {
        var a = System.IO.Path.GetPathRoot(first);
        var b = System.IO.Path.GetPathRoot(second);
        return a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private void SetDropContainer(ListBoxItem? container)
    {
        if (ReferenceEquals(container, _dropContainer))
        {
            return;
        }

        if (_dropContainer is not null)
        {
            _dropContainer.Tag = null;
        }

        _dropContainer = container;
        if (container is not null)
        {
            container.Tag = "Drop";
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var target = DropTargetFolder(e, out var container);
        var sources = DroppedPaths(e.Data);
        if (target is null || (sources is null && !HasVirtualContent(e.Data)))
        {
            e.Effects = DragDropEffects.None;
            SetDropContainer(null);
            return;
        }

        e.Effects = ChooseEffect(e, sources, target);
        SetDropContainer(e.Effects == DragDropEffects.None ? null : container);
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        SetDropContainer(null);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        SetDropContainer(null);
        if (Main is null)
        {
            return;
        }

        var target = DropTargetFolder(e, out _);
        if (target is null)
        {
            return;
        }

        var sources = DroppedPaths(e.Data);
        var effect = ChooseEffect(e, sources, target);
        if (effect == DragDropEffects.None)
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        var move = effect == DragDropEffects.Move;
        e.Effects = effect;
        if (sources is { Length: > 0 })
        {
            _ = Main.DropAsync(sources, target, move);
            return;
        }

        if (e.Data is ComDataObject com)
        {
            var pointer = Marshal.GetComInterfaceForObject<ComDataObject, ComDataObject>(com);
            try
            {
                var marshaled = FileOperationService.MarshalDataObject(pointer);
                if (marshaled != 0)
                {
                    _ = Main.DropDataObjectAsync(marshaled, target, move);
                }
            }
            finally
            {
                Marshal.Release(pointer);
            }
        }
    }

    private void BuildColumns()
    {
        if (_tab is null)
        {
            return;
        }

        _rebuildingColumns = true;
        try
        {
            foreach (var column in _columns.Keys)
            {
                ((INotifyPropertyChanged)column).PropertyChanged -= OnColumnPropertyChanged;
            }

            _columns.Clear();
            DetailsGrid.Columns.Clear();
            var settings = Main?.Services.Config.Current.Columns ?? new DetailsColumnSettings();
            _columnsShowLocation = _tab.ShowLocationColumn;
            foreach (var id in VisibleColumnIds(settings, _columnsShowLocation))
            {
                var definition = ColumnCatalog.First(candidate => candidate.Id == id);
                var width = settings.Widths.TryGetValue(id, out var stored) && stored >= 40 && stored <= 2000 ? stored : definition.DefaultWidth;
                var column = new GridViewColumn
                {
                    Width = width,
                    CellTemplate = (DataTemplate)FindResource(definition.CellTemplate)
                };
                _columns[column] = definition;
                ((INotifyPropertyChanged)column).PropertyChanged += OnColumnPropertyChanged;
                DetailsGrid.Columns.Add(column);
            }

            UpdateHeaders();
        }
        finally
        {
            _rebuildingColumns = false;
        }
    }

    private static List<string> VisibleColumnIds(DetailsColumnSettings settings, bool showLocation)
    {
        var order = settings.Order.Where(id => ColumnCatalog.Any(definition => definition.Id == id)).Distinct(StringComparer.Ordinal).ToList();
        if (order.Count == 0)
        {
            order = [.. DefaultColumnOrder];
        }

        var visible = order.Where(id => id == "name" || !settings.Hidden.Contains(id)).Where(id => id != "location").ToList();
        if (!visible.Contains("name"))
        {
            visible.Insert(0, "name");
        }

        if (showLocation)
        {
            visible.Insert(visible.IndexOf("name") + 1, "location");
        }

        return visible;
    }

    private void UpdateHeaders()
    {
        if (_tab is null)
        {
            return;
        }

        foreach (var (column, definition) in _columns)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(new TextBlock { Text = Loc.Get(definition.TitleKey), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            if (definition.Sort is { } sort && sort == _tab.Sort && TryFindResource(_tab.Descending ? "IconChevronDown" : "IconChevronUp") is Geometry arrow)
            {
                panel.Children.Add(new IconGlyph { Data = arrow, Width = 10, Height = 10, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            }

            column.Header = panel;
        }
    }

    private void OnHeaderClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is GridViewColumnHeader { Column: { } column, Role: GridViewColumnHeaderRole.Normal } && _columns.TryGetValue(column, out var definition) && definition.Sort is { } sort)
        {
            _tab?.SetSort(sort);
        }
    }

    private void ShowColumnChooser()
    {
        if (Main is null)
        {
            return;
        }

        var settings = Main.Services.Config.Current.Columns;
        var visible = VisibleColumnIds(settings, false);
        var menu = new ContextMenu();
        foreach (var definition in ColumnCatalog)
        {
            if (definition.Id is "name" or "location")
            {
                continue;
            }

            var id = definition.Id;
            var item = MenuFactory.Toggle(Loc.Get(definition.TitleKey), visible.Contains(id), () => ToggleColumn(id));
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(MenuFactory.Action(Loc.Get("Common_Reset"), null, "IconUndo", ResetColumns));
        menu.PlacementTarget = DetailsList;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private void ToggleColumn(string id)
    {
        Main?.Services.Config.Update(config =>
        {
            var columns = config.Columns;
            if (columns.Order.Count == 0)
            {
                columns.Order.AddRange(DefaultColumnOrder);
            }

            var visible = VisibleColumnIds(columns, false);
            if (visible.Contains(id))
            {
                if (!columns.Hidden.Contains(id))
                {
                    columns.Hidden.Add(id);
                }
            }
            else
            {
                columns.Hidden.Remove(id);
                if (!columns.Order.Contains(id))
                {
                    columns.Order.Add(id);
                }
            }
        });
        BuildColumns();
    }

    private void ResetColumns()
    {
        Main?.Services.Config.Update(config => config.Columns = new DetailsColumnSettings());
        BuildColumns();
    }

    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_rebuildingColumns && e.Action == NotifyCollectionChangedAction.Move)
        {
            _saveColumns.Trigger();
        }
    }

    private void OnColumnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_rebuildingColumns && e.PropertyName == nameof(GridViewColumn.Width))
        {
            _saveColumns.Trigger();
        }
    }

    private void SaveColumns()
    {
        if (Main is null || _columns.Count == 0)
        {
            return;
        }

        var ordered = DetailsGrid.Columns.Where(_columns.ContainsKey).Select(column => (_columns[column].Id, Width: column.ActualWidth > 0 ? column.ActualWidth : column.Width)).ToList();
        Main.Services.Config.Update(config =>
        {
            var columns = config.Columns;
            var hiddenOrder = (columns.Order.Count == 0 ? [.. DefaultColumnOrder] : columns.Order).Where(id => ordered.All(entry => entry.Id != id) && id != "location").ToList();
            columns.Order = [.. ordered.Where(entry => entry.Id != "location").Select(entry => entry.Id), .. hiddenOrder];
            foreach (var (id, width) in ordered)
            {
                if (!double.IsNaN(width) && width >= 40)
                {
                    columns.Widths[id] = Math.Round(width);
                }
            }
        });
    }

    private sealed record ColumnDefinitionInfo(string Id, string TitleKey, string CellTemplate, double DefaultWidth, SortColumn? Sort);
}
