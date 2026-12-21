using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using LendroExplorer.Core.Paths;
using LendroExplorer.Core.Search;
using LendroExplorer.Localization;
using LendroExplorer.Services;
using LendroExplorer.Shell;
using MatchRange = LendroExplorer.Core.Search.TextRange;

namespace LendroExplorer.ViewModels;

public sealed class PaletteEntry
{
    public PaletteEntry(string title, string? detail, string? gesture, string iconKey, string section, Action run, int score, IReadOnlyList<MatchRange>? highlights)
    {
        Title = title;
        Detail = detail;
        Gesture = gesture;
        IconKey = iconKey;
        Section = section;
        Run = run;
        Score = score;
        Highlights = highlights;
    }

    public string Title { get; }

    public string? Detail { get; }

    public string? Gesture { get; }

    public string IconKey { get; }

    public string Section { get; }

    public Action Run { get; }

    public int Score { get; }

    public IReadOnlyList<MatchRange>? Highlights { get; }
}

public sealed partial class CommandPaletteViewModel : ObservableObject
{
    private const int MaxResults = 60;
    private readonly MainViewModel _owner;
    private readonly AppServices _services;

    public CommandPaletteViewModel(MainViewModel owner, AppServices services)
    {
        _owner = owner;
        _services = services;
    }

    public ObservableCollection<PaletteEntry> Results { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    public void Open()
    {
        Query = string.Empty;
        Rebuild();
        IsOpen = true;
    }

    public void Close()
    {
        IsOpen = false;
        _owner.Request(UiRequest.FocusList);
    }

    public void Move(int delta)
    {
        if (Results.Count == 0)
        {
            SelectedIndex = -1;
            return;
        }

        SelectedIndex = (Math.Max(0, SelectedIndex) + delta + Results.Count) % Results.Count;
    }

    public void Execute(PaletteEntry? entry = null)
    {
        entry ??= SelectedIndex >= 0 && SelectedIndex < Results.Count ? Results[SelectedIndex] : null;
        if (entry is null)
        {
            return;
        }

        IsOpen = false;
        entry.Run();
    }

    partial void OnQueryChanged(string value)
    {
        Rebuild();
    }

    private void Rebuild()
    {
        var query = Query.Trim();
        var entries = new List<PaletteEntry>();
        var commandSection = Loc.Get("Palette_Commands");
        var locationSection = Loc.Get("Palette_Locations");

        foreach (var command in _owner.Commands)
        {
            if (!command.InPalette || !command.CanExecute(null))
            {
                continue;
            }

            var title = command.Title;
            var match = query.Length == 0 ? null : FuzzyMatcher.Match(title, query);
            if (query.Length > 0 && match is null)
            {
                continue;
            }

            entries.Add(new PaletteEntry(title, null, command.Gesture.Length > 0 ? command.GestureDisplay : null, command.IconKey ?? "IconCommand", commandSection, () => command.Execute(null), match?.Score ?? 0, match?.Ranges));
        }

        foreach (var (title, location, icon) in Locations())
        {
            var match = query.Length == 0 ? null : FuzzyMatcher.Match(title, query);
            if (query.Length > 0 && match is null)
            {
                continue;
            }

            var target = location;
            entries.Add(new PaletteEntry(title, location.IsFileSystem ? location.Path : null, null, icon, locationSection, () => _ = _owner.NavigateAsync(target), (match?.Score ?? 0) - 1, match?.Ranges));
        }

        var ordered = query.Length == 0
            ? entries.OrderBy(entry => entry.Section == commandSection ? 0 : 1).ThenBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase).ToList()
            : entries.OrderByDescending(entry => entry.Score).ThenBy(entry => entry.Title.Length).ToList();

        if (query.Length > 0)
        {
            var expanded = Environment.ExpandEnvironmentVariables(query.Trim('"'));
            if (LooksLikePath(expanded))
            {
                ordered.Insert(0, new PaletteEntry(Loc.Format("Palette_GoTo", expanded), null, "Enter", "IconFolder", locationSection, () => _ = _owner.NavigateToInputAsync(query), int.MaxValue, null));
            }

            var scope = _owner.SelectedTab?.FileSystemFolder ?? string.Empty;
            ordered.Add(new PaletteEntry(Loc.Format("Palette_SearchFor", query), null, null, "IconSearch", commandSection, () => _ = _owner.NavigateAsync(Location.Search(string.Empty, query), newTab: false), int.MinValue, null));
            if (scope.Length > 0)
            {
                ordered.Add(new PaletteEntry(Loc.Format("Search_TabTitle", query), scope, null, "IconSearch", commandSection, () => _ = _owner.NavigateAsync(Location.Search(scope, query), newTab: false), int.MinValue, null));
            }
        }

        Results.Clear();
        foreach (var entry in ordered.Take(MaxResults))
        {
            Results.Add(entry);
        }

        SelectedIndex = Results.Count > 0 ? 0 : -1;
    }

    private IEnumerable<(string Title, Location Location, string Icon)> Locations()
    {
        yield return (Loc.Get("Nav_Home"), Location.Home, "IconHome");
        yield return (Loc.Get("Nav_Gallery"), Location.Gallery, "IconGallery");
        yield return (Loc.Get("Nav_ThisPC"), Location.ThisPC, "IconThisPC");
        yield return (Loc.Get("Nav_Network"), Location.Network, "IconNetwork");
        yield return (Loc.Get("Nav_RecycleBin"), Location.RecycleBin, "IconRecycleBin");
        foreach (var pin in _services.Pins.Pins)
        {
            yield return (KnownFolderNames.DisplayNameFor(pin) ?? PathText.GetName(pin), Location.FileSystem(pin), KnownFolderNames.IconKeyFor(pin));
        }

        foreach (var drive in DriveInfoSafe.GetFixedDrives())
        {
            yield return (drive, Location.FileSystem(drive), "IconDrive");
        }
    }

    private static bool LooksLikePath(string text)
    {
        if (text.StartsWith(@"\\", StringComparison.Ordinal) || text.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return text.Length >= 2 && char.IsLetter(text[0]) && text[1] == ':' && (text.Length == 2 || Directory.Exists(text) || File.Exists(text) || text[2] is '\\' or '/');
    }
}
