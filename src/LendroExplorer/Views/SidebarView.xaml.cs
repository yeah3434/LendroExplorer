using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using LendroExplorer.Core.Paths;
using LendroExplorer.Localization;
using LendroExplorer.Services;
using LendroExplorer.Shell;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views;

public sealed partial class SidebarView : UserControl
{
    private const string PinFormat = "LendroExplorer.Pin";
    private readonly DebouncedAction _keyboardNavigate;
    private SidebarNode? _pressed;
    private Point _pressPoint;
    private SidebarNode? _dropNode;

    public SidebarView()
    {
        InitializeComponent();
        _keyboardNavigate = new DebouncedAction(TimeSpan.FromMilliseconds(350), () => Dispatcher.InvokeAsync(NavigateToSelected));
        Tree.PreviewMouseLeftButtonDown += OnPreviewLeftDown;
        Tree.PreviewMouseLeftButtonUp += OnPreviewLeftUp;
        Tree.PreviewMouseMove += OnPreviewMouseMove;
        Tree.PreviewMouseDown += OnPreviewMouseDown;
        Tree.PreviewKeyDown += OnKeyDown;
        Tree.ContextMenuOpening += OnContextMenuOpening;
        Tree.DragEnter += OnDragOver;
        Tree.DragOver += OnDragOver;
        Tree.DragLeave += (_, _) => SetDropNode(null);
        Tree.Drop += OnDrop;
        Unloaded += (_, _) => _keyboardNavigate.Cancel();
    }

    private SidebarViewModel? Model => DataContext as SidebarViewModel;

    private MainViewModel? Main => Model?.Owner;

    private static T? FindAncestor<T>(DependencyObject? element)
        where T : DependencyObject
    {
        while (element is not null)
        {
            if (element is T match)
            {
                return match;
            }

            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }

        return null;
    }

    private static SidebarNode? NodeAt(DependencyObject? source)
    {
        return FindAncestor<TreeViewItem>(source)?.DataContext is SidebarNode { IsSeparator: false, IsPlaceholder: false } node ? node : null;
    }

    private void OnPreviewLeftDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (FindAncestor<ToggleButton>(source) is not null)
        {
            _pressed = null;
            return;
        }

        _pressed = NodeAt(source);
        _pressPoint = e.GetPosition(Tree);
    }

    private void OnPreviewLeftUp(object sender, MouseButtonEventArgs e)
    {
        var node = NodeAt(e.OriginalSource as DependencyObject);
        if (node is not null && ReferenceEquals(node, _pressed) && node.Target is { } target && Main is { } main)
        {
            var newTab = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            _ = main.NavigateAsync(target, newTab);
            if (!newTab)
            {
                node.IsSelected = true;
            }
        }

        _pressed = null;
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && NodeAt(e.OriginalSource as DependencyObject) is { Target: { } target } && Main is { } main)
        {
            e.Handled = true;
            _ = main.NavigateAsync(target, newTab: true);
        }
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed is not { } node || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var position = e.GetPosition(Tree);
        if (Math.Abs(position.X - _pressPoint.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(position.Y - _pressPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _pressed = null;
        if (node.FileSystemPath is not { } path || node.IsDrive)
        {
            return;
        }

        var data = FileOps.ClipboardService.CreateDataObject([path], (int)(DragDropEffects.Copy | DragDropEffects.Link));
        if (node.IsPinned)
        {
            data.SetData(PinFormat, path);
        }

        DragDrop.DoDragDrop(Tree, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (Tree.SelectedItem is not SidebarNode node || Main is not { } main)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                _keyboardNavigate.Cancel();
                if (node.Target is { } target)
                {
                    _ = main.NavigateAsync(target, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
                }

                break;
            case Key.Delete when node.IsPinned && node.FileSystemPath is { } path:
                e.Handled = true;
                main.Services.Pins.Unpin(path);
                break;
            case Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown:
                _keyboardNavigate.Trigger();
                break;
        }
    }

    private void NavigateToSelected()
    {
        if (Tree.IsKeyboardFocusWithin && Tree.SelectedItem is SidebarNode { Target: { } target, IsSeparator: false } && Main is { } main)
        {
            _ = main.NavigateAsync(target);
        }
    }

    private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        var node = e.CursorLeft < 0 ? Tree.SelectedItem as SidebarNode : NodeAt(e.OriginalSource as DependencyObject);
        if (node?.Target is not { } target || Main is not { } main)
        {
            return;
        }

        var menu = new ContextMenu();
        menu.Items.Add(MenuFactory.Action(Loc.Get("Cmd_Open"), null, "IconOpen", () => _ = main.NavigateAsync(target)));
        menu.Items.Add(MenuFactory.Action(Loc.Get("Cmd_OpenInNewTab"), null, "IconNewTab", () => _ = main.NavigateAsync(target, newTab: true)));
        if (node.FileSystemPath is { } path)
        {
            menu.Items.Add(new Separator());
            var pins = main.Services.Pins;
            if (pins.IsPinned(path))
            {
                menu.Items.Add(MenuFactory.Action(Loc.Get("Cmd_Unpin"), null, "IconPin", () => pins.Unpin(path)));
            }
            else if (!node.IsDrive)
            {
                menu.Items.Add(MenuFactory.Action(Loc.Get("Cmd_Pin"), null, "IconPin", () => pins.Pin(path)));
            }

            menu.Items.Add(MenuFactory.Action(Loc.Get("Cmd_CopyPath"), null, "IconLink", () => main.Services.Clipboard.SetText("\"" + path + "\"")));
            menu.Items.Add(MenuFactory.Action(Loc.Get("Cmd_OpenTerminal"), null, "IconTerminal", () => ShellLauncher.OpenTerminal(path)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuFactory.Action(Loc.Get("Cmd_Properties"), "Alt+Enter", "IconInfo", () => ShellLauncher.ShowProperties([path], main.Owner)));
            var window = Window.GetWindow(this);
            if (window is not null)
            {
                var point = Shell.Interop.NativeMethods.GetCursorPos(out var cursor) ? new Point(cursor.X, cursor.Y) : new Point(0, 0);
                menu.Items.Add(new Separator());
                menu.Items.Add(MenuFactory.Action(Loc.Get("Cmd_MoreOptions"), null, "IconMore", () => ShellContextMenu.ShowForItems(window, [path], point, false, verb => InterceptVerb(verb, target, main))));
            }
        }
        else if (target.Kind == LocationKind.ThisPC)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuFactory.Action(Loc.Get("Cmd_Refresh"), "F5", "IconRefresh", () => Model?.RefreshDrives()));
        }

        menu.PlacementTarget = Tree;
        menu.Placement = e.CursorLeft < 0 ? PlacementMode.Center : PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private static bool InterceptVerb(string verb, Location target, MainViewModel main)
    {
        switch (verb.ToLowerInvariant())
        {
            case "open" or "explore":
                _ = main.NavigateAsync(target);
                return true;
            case "opennewwindow" or "opennewprocess" or "opennewtab":
                _ = main.NavigateAsync(target, newTab: true);
                return true;
            case "pintohome":
                if (target.IsFileSystem)
                {
                    main.Services.Pins.Pin(target.Path);
                }

                return true;
            default:
                return false;
        }
    }

    private void SetDropNode(SidebarNode? node)
    {
        if (ReferenceEquals(node, _dropNode))
        {
            return;
        }

        if (_dropNode is not null)
        {
            _dropNode.IsDropTarget = false;
        }

        _dropNode = node;
        if (node is not null)
        {
            node.IsDropTarget = true;
        }
    }

    private int PinInsertIndex(DragEventArgs e, SidebarNode? node)
    {
        if (Model is not { } model)
        {
            return -1;
        }

        if (node is null)
        {
            return -1;
        }

        var index = model.PinIndexOf(node);
        if (index < 0)
        {
            return node.Kind == SidebarNodeKind.Location && node.Target?.Kind is LocationKind.Home ? 0 : -1;
        }

        var container = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
        if (container is not null && e.GetPosition(container).Y > container.ActualHeight / 2)
        {
            index++;
        }

        return index;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var node = NodeAt(e.OriginalSource as DependencyObject);
        if (e.Data.GetDataPresent(PinFormat))
        {
            e.Effects = PinInsertIndex(e, node) >= 0 ? DragDropEffects.Move : DragDropEffects.None;
            SetDropNode(e.Effects == DragDropEffects.None ? null : node);
            return;
        }

        var sources = e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
        if (sources is not { Length: > 0 } || node is null)
        {
            e.Effects = DragDropEffects.None;
            SetDropNode(null);
            return;
        }

        var pinIndex = PinInsertIndex(e, node);
        var onPin = Model?.PinIndexOf(node) >= 0;
        if (pinIndex >= 0 && (!onPin || e.KeyStates.HasFlag(DragDropKeyStates.AltKey)) && sources.All(System.IO.Directory.Exists))
        {
            e.Effects = DragDropEffects.Link;
            SetDropNode(node);
            return;
        }

        if (node.FileSystemPath is not { } target || sources.Any(source => PathText.IsSameOrChild(source, target)))
        {
            e.Effects = DragDropEffects.None;
            SetDropNode(null);
            return;
        }

        var sameRoot = string.Equals(System.IO.Path.GetPathRoot(sources[0]), System.IO.Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase);
        var move = e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey) || (sameRoot && !e.KeyStates.HasFlag(DragDropKeyStates.ControlKey));
        e.Effects = move && (e.AllowedEffects & DragDropEffects.Move) != 0 ? DragDropEffects.Move : DragDropEffects.Copy;
        SetDropNode(node);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var node = NodeAt(e.OriginalSource as DependencyObject);
        SetDropNode(null);
        if (Main is not { } main || node is null)
        {
            return;
        }

        var pins = main.Services.Pins;
        if (e.Data.GetData(PinFormat) is string pinned)
        {
            var index = PinInsertIndex(e, node);
            if (index >= 0)
            {
                var current = pins.Pins.ToList().FindIndex(path => string.Equals(path, pinned, StringComparison.OrdinalIgnoreCase));
                pins.Move(pinned, current >= 0 && current < index ? index - 1 : index);
            }

            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } sources)
        {
            return;
        }

        var pinIndex = PinInsertIndex(e, node);
        var onPin = Model?.PinIndexOf(node) >= 0;
        if (pinIndex >= 0 && (!onPin || e.KeyStates.HasFlag(DragDropKeyStates.AltKey)) && sources.All(System.IO.Directory.Exists))
        {
            foreach (var (path, offset) in sources.Select((path, offset) => (path, offset)))
            {
                pins.Pin(path, pinIndex + offset);
            }

            return;
        }

        if (node.FileSystemPath is { } target)
        {
            var sameRoot = string.Equals(System.IO.Path.GetPathRoot(sources[0]), System.IO.Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase);
            var move = e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey) || (sameRoot && !e.KeyStates.HasFlag(DragDropKeyStates.ControlKey));
            _ = main.DropAsync(sources, target, move && (e.AllowedEffects & DragDropEffects.Move) != 0);
        }
    }
}
