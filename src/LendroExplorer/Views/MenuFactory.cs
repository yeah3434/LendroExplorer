using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LendroExplorer.Core.Grouping;
using LendroExplorer.Core.Settings;
using LendroExplorer.Localization;
using LendroExplorer.ViewModels;
using LendroExplorer.Views.Controls;

namespace LendroExplorer.Views;

public static class MenuFactory
{
    private static readonly (ViewMode Mode, string Key, string Icon)[] ViewModes =
    [
        (ViewMode.IconsExtraLarge, "View_IconsExtraLarge", "IconGallery"),
        (ViewMode.IconsLarge, "View_IconsLarge", "IconGallery"),
        (ViewMode.IconsMedium, "View_IconsMedium", "IconView"),
        (ViewMode.IconsSmall, "View_IconsSmall", "IconView"),
        (ViewMode.List, "View_List", "IconList"),
        (ViewMode.Details, "View_Details", "IconDetails"),
        (ViewMode.Tiles, "View_Tiles", "IconTiles")
    ];

    public static ContextMenu ForItems(MainViewModel vm, Action showNative)
    {
        var menu = new ContextMenu();
        var tab = vm.SelectedTab;
        var selection = tab?.Selection ?? [];
        var single = selection.Count == 1 ? selection[0] : null;
        var container = single is not null && tab is not null && MainViewModel.LocationForItem(single, tab.Current) is not null;

        Add(menu, Command(vm, "file.open", bold: true));
        if (container)
        {
            Add(menu, Command(vm, "file.opennewtab"));
        }

        Add(menu, Command(vm, "file.openwith"));
        Add(menu, Command(vm, "file.runas"));
        Add(menu, Command(vm, "file.openlocation"));
        Separator(menu);
        Add(menu, Command(vm, "file.cut"));
        Add(menu, Command(vm, "file.copy"));
        Add(menu, Command(vm, "file.rename"));
        Add(menu, Command(vm, "file.delete"));
        Separator(menu);
        Add(menu, Command(vm, "file.copypath"));
        Add(menu, Command(vm, "file.terminal"));
        Add(menu, Command(vm, "file.pin"));
        Add(menu, Command(vm, "file.unpin"));
        Add(menu, Command(vm, "file.extract"));
        Add(menu, Command(vm, "file.compress"));
        Separator(menu);
        Add(menu, Command(vm, "file.properties"));
        if (selection.Any(item => item.IsFileSystem) || selection.Any(item => item.ParsingName is not null))
        {
            Separator(menu);
            menu.Items.Add(Action(Loc.Get("Cmd_MoreOptions"), GestureText.Format("Shift+F10"), "IconMore", showNative));
        }

        Trim(menu);
        return menu;
    }

    public static ContextMenu ForBackground(MainViewModel vm, Action? showNative)
    {
        var menu = new ContextMenu();
        var tab = vm.SelectedTab;
        if (tab is null)
        {
            return menu;
        }

        menu.Items.Add(ViewMenu(vm));
        menu.Items.Add(SortMenu(vm));
        menu.Items.Add(GroupMenu(vm));
        Add(menu, Command(vm, "nav.refresh"));
        Separator(menu);
        Add(menu, Command(vm, "file.paste"));
        Add(menu, Command(vm, "file.undo"));
        if (tab.CanWriteHere)
        {
            menu.Items.Add(NewMenu(vm));
        }

        Separator(menu);
        Add(menu, Command(vm, "file.selectall"));
        Add(menu, Command(vm, "file.copypath"));
        Add(menu, Command(vm, "file.terminal"));
        Add(menu, Command(vm, "file.pin"));
        Add(menu, Command(vm, "file.unpin"));
        Add(menu, Command(vm, "file.properties"));
        if (showNative is not null && tab.FileSystemFolder is not null)
        {
            Separator(menu);
            menu.Items.Add(Action(Loc.Get("Cmd_MoreOptions"), GestureText.Format("Shift+F10"), "IconMore", showNative));
        }

        Trim(menu);
        return menu;
    }

    public static MenuItem ViewMenu(MainViewModel vm)
    {
        var parent = Submenu(Loc.Get("View_Menu"), "IconView");
        var current = vm.SelectedTab?.View;
        foreach (var (mode, key, icon) in ViewModes)
        {
            var target = mode;
            parent.Items.Add(Choice(Loc.Get(key), icon, current == mode, () => vm.SetView(target)));
        }

        parent.Items.Add(new Separator());
        var behavior = vm.Services.Config.Current.Behavior;
        parent.Items.Add(Toggle(Loc.Get("View_PreviewPane"), vm.IsPreviewVisible, () => vm.Command("view.preview").Execute(null), "Alt+P"));
        parent.Items.Add(Toggle(Loc.Get("View_HiddenItems"), behavior.ShowHidden, () => vm.Command("view.hidden").Execute(null)));
        parent.Items.Add(Toggle(Loc.Get("View_Extensions"), behavior.ShowExtensions, () => vm.Command("view.extensions").Execute(null)));
        return parent;
    }

    public static MenuItem SortMenu(MainViewModel vm)
    {
        var parent = Submenu(Loc.Get("Sort_Menu"), "IconSort");
        if (vm.SelectedTab is not { } tab)
        {
            return parent;
        }

        var columns = new List<(SortColumn Column, string Key)>
        {
            (SortColumn.Name, "Column_Name"),
            (SortColumn.Modified, "Column_Modified"),
            (SortColumn.Type, "Column_Type"),
            (SortColumn.Size, "Column_Size"),
            (SortColumn.Created, "Column_Created")
        };
        if (tab.ShowLocationColumn)
        {
            columns.Add((SortColumn.Location, "Column_Location"));
        }

        if (tab.IsSearch)
        {
            columns.Add((SortColumn.Relevance, "Column_Relevance"));
        }

        foreach (var (column, key) in columns)
        {
            var target = column;
            parent.Items.Add(Choice(Loc.Get(key), null, tab.Sort == column, () =>
            {
                if (tab.Sort != target)
                {
                    tab.Sort = target;
                }
            }));
        }

        parent.Items.Add(new Separator());
        parent.Items.Add(Choice(Loc.Get("Sort_Ascending"), null, !tab.Descending, () => tab.Descending = false));
        parent.Items.Add(Choice(Loc.Get("Sort_Descending"), null, tab.Descending, () => tab.Descending = true));
        return parent;
    }

    public static MenuItem GroupMenu(MainViewModel vm)
    {
        var parent = Submenu(Loc.Get("GroupBy_Menu"), "IconFilter");
        if (vm.SelectedTab is not { } tab)
        {
            return parent;
        }

        foreach (var (group, key) in new[] { (GroupKind.None, "GroupBy_None"), (GroupKind.Date, "GroupBy_Date"), (GroupKind.Type, "GroupBy_Type"), (GroupKind.Size, "GroupBy_Size") })
        {
            var target = group;
            parent.Items.Add(Choice(Loc.Get(key), null, tab.Group == group, () => vm.SetGroup(target)));
        }

        return parent;
    }

    public static MenuItem NewMenu(MainViewModel vm)
    {
        var parent = Submenu(Loc.Get("Cmd_New"), "IconPlus");
        parent.Items.Add(Command(vm, "file.newfolder"));
        parent.Items.Add(new Separator());
        parent.Items.Add(Command(vm, "file.newtext"));
        foreach (var entry in vm.Services.ShellNew.GetEntries())
        {
            if (entry.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var target = entry;
            parent.Items.Add(Action(entry.FriendlyName, null, "IconFile", () => _ = vm.NewFileAsync(target)));
        }

        return parent;
    }

    public static MenuItem Command(MainViewModel vm, string id, object? parameter = null, bool bold = false)
    {
        var command = vm.Command(id);
        var item = new MenuItem
        {
            Header = command.Title,
            Command = command,
            CommandParameter = parameter,
            InputGestureText = command.GestureDisplay,
            Icon = Icon(command.IconKey)
        };
        if (bold)
        {
            item.FontWeight = FontWeights.SemiBold;
        }

        return item;
    }

    public static MenuItem Action(string title, string? gesture, string? iconKey, Action action)
    {
        var item = new MenuItem { Header = title, InputGestureText = gesture ?? string.Empty, Icon = Icon(iconKey) };
        item.Click += (_, _) => action();
        return item;
    }

    public static MenuItem Choice(string title, string? iconKey, bool isChecked, Action action)
    {
        var item = new MenuItem { Header = title, IsChecked = isChecked, Icon = Icon(iconKey) };
        item.Click += (_, _) => action();
        return item;
    }

    public static MenuItem Toggle(string title, bool isChecked, Action action, string? gesture = null)
    {
        var item = new MenuItem { Header = title, IsChecked = isChecked, InputGestureText = gesture ?? string.Empty };
        item.Click += (_, _) => action();
        return item;
    }

    public static MenuItem Submenu(string title, string? iconKey)
    {
        return new MenuItem { Header = title, Icon = Icon(iconKey) };
    }

    public static IconGlyph? Icon(string? key)
    {
        if (key is null || Application.Current?.TryFindResource(key) is not Geometry geometry)
        {
            return null;
        }

        return new IconGlyph { Data = geometry, Width = 16, Height = 16 };
    }

    private static void Add(ContextMenu menu, MenuItem item)
    {
        if (item.Command is AppCommand command && !command.CanExecute(item.CommandParameter))
        {
            return;
        }

        menu.Items.Add(item);
    }

    private static void Separator(ContextMenu menu)
    {
        menu.Items.Add(new Separator());
    }

    private static void Trim(ContextMenu menu)
    {
        for (var index = menu.Items.Count - 1; index >= 0; index--)
        {
            var isSeparator = menu.Items[index] is Separator;
            var previousIsSeparator = index > 0 && menu.Items[index - 1] is Separator;
            if (isSeparator && (index == 0 || index == menu.Items.Count - 1 || previousIsSeparator))
            {
                menu.Items.RemoveAt(index);
            }
        }

        while (menu.Items.Count > 0 && menu.Items[^1] is Separator)
        {
            menu.Items.RemoveAt(menu.Items.Count - 1);
        }

        while (menu.Items.Count > 0 && menu.Items[0] is Separator)
        {
            menu.Items.RemoveAt(0);
        }
    }
}
