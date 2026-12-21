using CommunityToolkit.Mvvm.ComponentModel;

namespace LendroExplorer.ViewModels;

public interface IDisplayEntry
{
    string DisplayName { get; }
}

public sealed partial class GroupHeader : ObservableObject, IDisplayEntry
{
    public GroupHeader(string key, string title, int order)
    {
        Key = key;
        Title = title;
        Order = order;
    }

    public string Key { get; }

    public string Title { get; }

    public int Order { get; }

    public string DisplayName => string.Empty;

    [ObservableProperty]
    public partial int Count { get; set; }

    [ObservableProperty]
    public partial bool IsCollapsed { get; set; }
}
