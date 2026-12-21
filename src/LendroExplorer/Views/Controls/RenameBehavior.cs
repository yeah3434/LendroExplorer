using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LendroExplorer.Core.Paths;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views.Controls;

public sealed class RenameCommittedEventArgs : RoutedEventArgs
{
    public RenameCommittedEventArgs(RoutedEvent routedEvent, FileItem item, string newName)
        : base(routedEvent)
    {
        Item = item;
        NewName = newName;
    }

    public FileItem Item { get; }

    public string NewName { get; }
}

public static class RenameBehavior
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.RegisterAttached(
        "Item", typeof(FileItem), typeof(RenameBehavior), new PropertyMetadata(null, OnItemChanged));

    public static readonly RoutedEvent CommittedEvent = EventManager.RegisterRoutedEvent(
        "Committed", RoutingStrategy.Bubble, typeof(EventHandler<RenameCommittedEventArgs>), typeof(RenameBehavior));

    private static readonly DependencyProperty DoneProperty = DependencyProperty.RegisterAttached(
        "Done", typeof(bool), typeof(RenameBehavior), new PropertyMetadata(false));

    public static FileItem? GetItem(DependencyObject element) => (FileItem?)element.GetValue(ItemProperty);

    public static void SetItem(DependencyObject element, FileItem? value) => element.SetValue(ItemProperty, value);

    public static void AddCommittedHandler(DependencyObject element, EventHandler<RenameCommittedEventArgs> handler)
    {
        if (element is UIElement target)
        {
            target.AddHandler(CommittedEvent, handler);
        }
    }

    public static void RemoveCommittedHandler(DependencyObject element, EventHandler<RenameCommittedEventArgs> handler)
    {
        if (element is UIElement target)
        {
            target.RemoveHandler(CommittedEvent, handler);
        }
    }

    private static void OnItemChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not TextBox box)
        {
            return;
        }

        if (e.OldValue is null && e.NewValue is not null)
        {
            box.IsVisibleChanged += OnVisibleChanged;
            box.PreviewKeyDown += OnKeyDown;
            box.LostKeyboardFocus += OnLostFocus;
        }
        else if (e.NewValue is null)
        {
            box.IsVisibleChanged -= OnVisibleChanged;
            box.PreviewKeyDown -= OnKeyDown;
            box.LostKeyboardFocus -= OnLostFocus;
        }
    }

    private static void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox box || e.NewValue is not true || GetItem(box) is not { } item)
        {
            return;
        }

        box.SetValue(DoneProperty, false);
        box.Text = item.Name;
        box.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!box.IsVisible)
            {
                return;
            }

            box.Focus();
            Keyboard.Focus(box);
            var length = PathText.RenameSelectionLength(item.Name, item.IsFolder);
            box.Select(0, Math.Clamp(length, 0, box.Text.Length));
        });
    }

    private static void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box || GetItem(box) is not { } item)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                Finish(box, item, commit: true);
                break;
            case Key.Escape:
                e.Handled = true;
                Finish(box, item, commit: false);
                break;
            case Key.F2:
                e.Handled = true;
                CycleSelection(box, item);
                break;
        }
    }

    private static void CycleSelection(TextBox box, FileItem item)
    {
        var stem = PathText.RenameSelectionLength(box.Text, item.IsFolder);
        if (box.SelectionStart == 0 && box.SelectionLength == stem && stem < box.Text.Length)
        {
            box.SelectAll();
        }
        else
        {
            box.Select(0, stem);
        }
    }

    private static void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox box && GetItem(box) is { } item && box.IsVisible)
        {
            Finish(box, item, commit: true);
        }
    }

    private static void Finish(TextBox box, FileItem item, bool commit)
    {
        if ((bool)box.GetValue(DoneProperty))
        {
            return;
        }

        box.SetValue(DoneProperty, true);
        if (!commit)
        {
            item.IsRenaming = false;
            return;
        }

        box.RaiseEvent(new RenameCommittedEventArgs(CommittedEvent, item, box.Text));
    }
}
