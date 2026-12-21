using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using LendroExplorer.Core.Paths;
using LendroExplorer.Core.Text;
using LendroExplorer.Services;
using LendroExplorer.Shell;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views;

public sealed partial class AddressBar : UserControl
{
    private static readonly string[] ShellNames =
    [
        "shell:appdata", "shell:cache", "shell:common startup", "shell:cookies", "shell:desktop", "shell:downloads", "shell:favorites",
        "shell:fonts", "shell:history", "shell:localappdata", "shell:mycomputerfolder", "shell:my music", "shell:my pictures", "shell:my video",
        "shell:networkplacesfolder", "shell:personal", "shell:profile", "shell:programfiles", "shell:programs", "shell:public", "shell:recent",
        "shell:recyclebinfolder", "shell:sendto", "shell:startmenu", "shell:startup", "shell:templates", "shell:userprofiles", "shell:windows"
    ];

    private readonly DebouncedAction _suggestDebounce;
    private CancellationTokenSource? _suggestCancellation;
    private bool _suppressTextChanged;
    private string _typedText = string.Empty;

    public AddressBar()
    {
        InitializeComponent();
        _suggestDebounce = new DebouncedAction(TimeSpan.FromMilliseconds(110), () => Dispatcher.InvokeAsync(RequestSuggestions));
        Unloaded += (_, _) =>
        {
            _suggestDebounce.Cancel();
            _suggestCancellation?.Cancel();
        };
    }

    public event EventHandler? EditFinished;

    public MainViewModel? Main { get; set; }

    public bool IsEditing => Editor.Visibility == Visibility.Visible;

    private TabViewModel? Tab => DataContext as TabViewModel;

    public void BeginEdit()
    {
        if (Tab is not { } tab || Main is null)
        {
            return;
        }

        _suppressTextChanged = true;
        Editor.Text = Main.Services.Resolver.GetEditableText(tab.Current);
        _suppressTextChanged = false;
        _typedText = Editor.Text;
        CrumbHost.Visibility = Visibility.Hidden;
        Editor.Visibility = Visibility.Visible;
        Frame.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        Dispatcher.InvokeAsync(() =>
        {
            Editor.Focus();
            Keyboard.Focus(Editor);
            Editor.SelectAll();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    public void EndEdit()
    {
        if (!IsEditing)
        {
            return;
        }

        _suggestDebounce.Cancel();
        _suggestCancellation?.Cancel();
        SuggestionPopup.IsOpen = false;
        Editor.Visibility = Visibility.Collapsed;
        CrumbHost.Visibility = Visibility.Visible;
        Frame.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        EditFinished?.Invoke(this, EventArgs.Empty);
    }

    private void OnCrumbAreaClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindAncestor<ButtonBase>(source) is null)
        {
            BeginEdit();
        }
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

            element = element is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }

        return null;
    }

    private void OnCrumbClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: BreadcrumbSegment segment } && Main is { } main)
        {
            _ = main.NavigateAsync(segment.Target, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        }
    }

    private void OnCrumbMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && sender is FrameworkElement { DataContext: BreadcrumbSegment segment } && Main is { } main)
        {
            e.Handled = true;
            _ = main.NavigateAsync(segment.Target, newTab: true);
        }
    }

    private void OnCrumbDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var valid = sender is FrameworkElement { DataContext: BreadcrumbSegment { Target.IsFileSystem: true } } && e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = valid ? (e.KeyStates.HasFlag(DragDropKeyStates.ControlKey) ? DragDropEffects.Copy : DragDropEffects.Move) & e.AllowedEffects : DragDropEffects.None;
    }

    private void OnCrumbDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: BreadcrumbSegment { Target: { IsFileSystem: true } target } } && Main is { } main && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } sources)
        {
            var move = !e.KeyStates.HasFlag(DragDropKeyStates.ControlKey) && (e.AllowedEffects & DragDropEffects.Move) != 0;
            _ = main.DropAsync(sources, target.Path, move);
        }
    }

    private async void OnChevronClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: BreadcrumbSegment segment } button || Main is not { } main)
        {
            return;
        }

        var children = await ChildrenAsync(segment.Target, main).ConfigureAwait(true);
        if (children.Count == 0)
        {
            return;
        }

        var current = Tab?.Current;
        var menu = new ContextMenu();
        foreach (var (title, target, icon) in children)
        {
            var isCurrentBranch = current is not null && target.IsFileSystem && current.IsFileSystem && PathText.IsSameOrChild(target.Path, current.Path);
            var item = MenuFactory.Action(title, null, icon, () => _ = main.NavigateAsync(target, Keyboard.Modifiers.HasFlag(ModifierKeys.Control)));
            if (isCurrentBranch)
            {
                item.FontWeight = FontWeights.SemiBold;
            }

            menu.Items.Add(item);
        }

        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private static async Task<List<(string Title, Location Target, string Icon)>> ChildrenAsync(Location location, MainViewModel main)
    {
        switch (location.Kind)
        {
            case LocationKind.FileSystem:
                var showHidden = main.Services.Config.Current.Behavior.ShowHidden;
                var path = location.Path;
                var names = await Task.Run(() =>
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                    try
                    {
                        return FileSystemEnumerator.Enumerate(path, timeout.Token)
                            .Where(raw => raw.IsDirectory && (showHidden || !raw.IsHidden))
                            .Select(raw => raw.Name)
                            .Take(500)
                            .ToList();
                    }
                    catch (OperationCanceledException)
                    {
                        return [];
                    }
                }).ConfigureAwait(true);
                names.Sort(new NaturalStringComparer(CultureInfo.CurrentCulture));
                return names.Select(name =>
                {
                    var child = PathText.Combine(path, name);
                    return (KnownFolderNames.DisplayNameFor(child) ?? name, Location.FileSystem(child), KnownFolderNames.IconKeyFor(child));
                }).ToList();
            case LocationKind.ThisPC:
                var drives = await Task.Run(DriveInfoSafe.GetDrives).ConfigureAwait(true);
                return drives.Select(drive =>
                {
                    var item = main.Services.Factory.CreateDrive(drive);
                    return (item.DisplayName, Location.FileSystem(item.Path), "IconDrive");
                }).ToList();
            case LocationKind.Home:
                return main.Services.Pins.Pins.Select(pin => (KnownFolderNames.DisplayNameFor(pin) ?? PathText.GetName(pin), Location.FileSystem(pin), KnownFolderNames.IconKeyFor(pin))).ToList();
            default:
                return [];
        }
    }

    private void OnClipHostSizeChanged(object sender, SizeChangedEventArgs e) => UpdateOverflow();

    private void OnCrumbsSizeChanged(object sender, SizeChangedEventArgs e) => UpdateOverflow();

    private void UpdateOverflow()
    {
        var overflow = Crumbs.ActualWidth - ClipHost.ActualWidth;
        Canvas.SetLeft(Crumbs, overflow > 0 ? -overflow : 0);
        OverflowButton.Visibility = overflow > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnOverflowClick(object sender, RoutedEventArgs e)
    {
        if (Tab is not { } tab || Main is not { } main)
        {
            return;
        }

        var menu = new ContextMenu();
        foreach (var segment in tab.Breadcrumbs.Take(Math.Max(0, tab.Breadcrumbs.Count - 1)).Reverse())
        {
            var target = segment.Target;
            menu.Items.Add(MenuFactory.Action(segment.Title, null, TabViewModel.IconKeyFor(target), () => _ = main.NavigateAsync(target)));
        }

        if (menu.Items.Count == 0)
        {
            return;
        }

        menu.PlacementTarget = OverflowButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnEditorKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                Commit(Editor.Text);
                break;
            case Key.Escape:
                e.Handled = true;
                if (SuggestionPopup.IsOpen)
                {
                    SuggestionPopup.IsOpen = false;
                    SetEditorText(_typedText);
                }
                else
                {
                    EndEdit();
                }

                break;
            case Key.Down when SuggestionPopup.IsOpen:
                e.Handled = true;
                MoveSuggestion(1);
                break;
            case Key.Up when SuggestionPopup.IsOpen:
                e.Handled = true;
                MoveSuggestion(-1);
                break;
            case Key.Tab when SuggestionPopup.IsOpen && SuggestionList.Items.Count > 0:
                e.Handled = true;
                var chosen = (SuggestionList.SelectedItem ?? SuggestionList.Items[0]) as string ?? string.Empty;
                var completed = chosen.EndsWith('\\') || chosen.EndsWith(':') ? chosen : chosen + "\\";
                _typedText = completed;
                SetEditorText(completed);
                RequestSuggestions();
                break;
        }
    }

    private void SetEditorText(string text)
    {
        _suppressTextChanged = true;
        Editor.Text = text;
        Editor.CaretIndex = text.Length;
        _suppressTextChanged = false;
    }

    private void MoveSuggestion(int delta)
    {
        var count = SuggestionList.Items.Count;
        if (count == 0)
        {
            return;
        }

        var index = SuggestionList.SelectedIndex < 0 ? (delta > 0 ? 0 : count - 1) : (SuggestionList.SelectedIndex + delta + count) % count;
        SuggestionList.SelectedIndex = index;
        SuggestionList.ScrollIntoView(SuggestionList.SelectedItem);
        if (SuggestionList.SelectedItem is string text)
        {
            SetEditorText(text);
        }
    }

    private void OnSuggestionClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(SuggestionList, source) is ListBoxItem { DataContext: string text })
        {
            e.Handled = true;
            Commit(text);
        }
    }

    private void Commit(string text)
    {
        var input = text.Trim();
        SuggestionPopup.IsOpen = false;
        if (input.Length == 0 || Main is not { } main)
        {
            EndEdit();
            return;
        }

        EndEdit();
        _ = main.NavigateToInputAsync(input);
    }

    private void OnEditorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressTextChanged || !IsEditing)
        {
            return;
        }

        _typedText = Editor.Text;
        _suggestDebounce.Trigger();
    }

    private void OnEditorLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is DependencyObject target && (IsAncestorOf(target) || SuggestionList.IsAncestorOf(target)))
        {
            return;
        }

        EndEdit();
    }

    private void RequestSuggestions()
    {
        if (!IsEditing || Main is not { } main)
        {
            return;
        }

        _suggestCancellation?.Cancel();
        _suggestCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _suggestCancellation = cancellation;
        var text = _typedText;
        var showHidden = main.Services.Config.Current.Behavior.ShowHidden;
        _ = Task.Run(() => ComputeSuggestions(text, showHidden, cancellation.Token), cancellation.Token).ContinueWith(task =>
        {
            if (cancellation.IsCancellationRequested || task.Status != TaskStatus.RanToCompletion || !IsEditing)
            {
                return;
            }

            var suggestions = task.Result;
            SuggestionList.ItemsSource = suggestions;
            SuggestionList.SelectedIndex = -1;
            SuggestionPopup.IsOpen = suggestions.Count > 0 && Editor.IsKeyboardFocused;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static List<string> ComputeSuggestions(string input, bool showHidden, CancellationToken cancellationToken)
    {
        var text = input.Trim().Trim('"');
        if (text.Length == 0)
        {
            return [];
        }

        if (text.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return ShellNames.Where(name => name.StartsWith(text, StringComparison.OrdinalIgnoreCase) && !name.Equals(text, StringComparison.OrdinalIgnoreCase)).Take(20).ToList();
        }

        if (text[0] == '%' && text.IndexOf('%', 1) < 0)
        {
            var prefix = text[1..];
            return Environment.GetEnvironmentVariables().Keys.OfType<string>()
                .Where(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase)
                .Take(20)
                .Select(name => "%" + name + "%")
                .ToList();
        }

        var expanded = Environment.ExpandEnvironmentVariables(text).Replace('/', '\\');
        if (expanded.Length <= 2 && char.IsLetter(expanded[0]) && (expanded.Length == 1 || expanded[1] == ':'))
        {
            return DriveInfoSafe.GetFixedDrives().Concat(DriveInfoSafe.GetDrives().Select(drive => drive.Root))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(root => root.StartsWith(expanded, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (!Path.IsPathRooted(expanded) || (PathText.IsUnc(expanded) && expanded.Count(character => character == '\\') < 4))
        {
            return [];
        }

        string? directory;
        string namePrefix;
        if (expanded.EndsWith('\\'))
        {
            directory = expanded;
            namePrefix = string.Empty;
        }
        else
        {
            directory = Path.GetDirectoryName(expanded);
            namePrefix = Path.GetFileName(expanded);
        }

        if (string.IsNullOrEmpty(directory))
        {
            return [];
        }

        try
        {
            var results = FileSystemEnumerator.Enumerate(directory, cancellationToken)
                .Where(raw => raw.IsDirectory && (showHidden || !raw.IsHidden) && raw.Name.StartsWith(namePrefix, StringComparison.OrdinalIgnoreCase))
                .Select(raw => raw.Name)
                .Take(60)
                .ToList();
            results.Sort(new NaturalStringComparer(CultureInfo.CurrentCulture));
            return results.Select(name => PathText.Combine(directory, name)).ToList();
        }
        catch (OperationCanceledException)
        {
            return [];
        }
    }
}
