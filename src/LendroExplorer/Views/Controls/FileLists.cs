using System.Collections;
using System.Windows;
using System.Windows.Controls;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Views.Controls;

public sealed class FileListView : ListView
{
    public bool ReplaceSelection(IEnumerable items) => SetSelectedItems(items);
}

public sealed class FileListBox : ListBox
{
    public bool ReplaceSelection(IEnumerable items) => SetSelectedItems(items);
}

public sealed class EntryContainerStyleSelector : StyleSelector
{
    public Style? ItemStyle { get; set; }

    public Style? HeaderStyle { get; set; }

    public override Style? SelectStyle(object item, DependencyObject container)
    {
        return item is GroupHeader ? HeaderStyle : ItemStyle;
    }
}

public sealed class EntryTemplateSelector : DataTemplateSelector
{
    public DataTemplate? ItemTemplate { get; set; }

    public DataTemplate? HeaderTemplate { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container)
    {
        return item is GroupHeader ? HeaderTemplate : ItemTemplate;
    }
}
