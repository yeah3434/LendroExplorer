using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using LendroExplorer.Localization;

namespace LendroExplorer.ViewModels;

public sealed record ThemePreview(Brush Background, Brush Sidebar, Brush Surface, Brush Accent, Brush Text, Brush Secondary);

public sealed class OptionItem : ObservableObject
{
    public OptionItem(object value, string titleKey, string? detailKey = null, ThemePreview? preview = null, Brush? swatch = null, bool localized = true, string? iconKey = null)
    {
        Value = value;
        IconKey = iconKey;
        TitleKey = titleKey;
        DetailKey = detailKey;
        Preview = preview;
        Swatch = swatch;
        Localized = localized;
    }

    public object Value { get; }

    public string TitleKey { get; }

    public string? DetailKey { get; }

    public bool Localized { get; }

    public string? IconKey { get; }

    public string Title => Localized ? Loc.Get(TitleKey) : TitleKey;

    public string? Detail => DetailKey is null ? null : Loc.Get(DetailKey);

    public ThemePreview? Preview { get; }

    public Brush? Swatch { get; }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Detail));
    }
}
