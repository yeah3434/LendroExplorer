using System.Globalization;
using LendroExplorer.Core.Grouping;
using LendroExplorer.Core.Search;
using LendroExplorer.Core.Settings;
using LendroExplorer.Core.Text;
using LendroExplorer.Localization;

namespace LendroExplorer.ViewModels;

public sealed record DisplayOptions(SortColumn Sort, bool Descending, GroupKind Group, string Filter, DateTime Now, DayOfWeek FirstDayOfWeek);

public sealed record DisplayResult(IReadOnlyList<IDisplayEntry> Entries, IReadOnlyDictionary<GroupHeader, int> Counts, int VisibleItemCount);

public sealed class DisplayListBuilder
{
    private readonly Dictionary<string, GroupHeader> _headers = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public void ResetHeaders()
    {
        lock (_gate)
        {
            _headers.Clear();
        }
    }

    public DisplayResult Build(IReadOnlyList<FileItem> items, DisplayOptions options, CancellationToken cancellationToken)
    {
        var filter = options.Filter.Trim();
        var matches = new List<(FileItem Item, IReadOnlyList<TextRange>? Ranges)>(items.Count);
        foreach (var item in items)
        {
            if (filter.Length == 0)
            {
                matches.Add((item, null));
                continue;
            }

            var match = FuzzyMatcher.Match(item.DisplayName, filter);
            if (match is not null)
            {
                matches.Add((item, match.Ranges));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        var comparer = CreateComparer(options.Sort, options.Descending, CultureInfo.CurrentCulture);
        var sorted = matches.ToArray();
        Array.Sort(sorted, (left, right) => comparer.Compare(left.Item, right.Item));
        cancellationToken.ThrowIfCancellationRequested();

        var useCategories = items.Count > 0 && items.Any(item => item.Category is not null);
        var entries = new List<IDisplayEntry>(sorted.Length + 8);
        var counts = new Dictionary<GroupHeader, int>();

        if (!useCategories && options.Group == GroupKind.None)
        {
            foreach (var (item, ranges) in sorted)
            {
                item.PendingHighlights = ranges;
                entries.Add(item);
            }

            return new DisplayResult(entries, counts, sorted.Length);
        }

        var groups = new Dictionary<GroupHeader, List<FileItem>>();
        foreach (var (item, ranges) in sorted)
        {
            item.PendingHighlights = ranges;
            var header = useCategories ? CategoryHeader(item) : GroupFor(item, options);
            if (!groups.TryGetValue(header, out var list))
            {
                list = [];
                groups[header] = list;
            }

            list.Add(item);
        }

        var ordered = groups.Keys
            .OrderBy(header => header.Order)
            .ThenBy(header => header.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        foreach (var header in ordered)
        {
            var list = groups[header];
            counts[header] = list.Count;
            entries.Add(header);
            if (header.IsCollapsed)
            {
                continue;
            }

            entries.AddRange(list);
        }

        return new DisplayResult(entries, counts, sorted.Length);
    }

    public static IComparer<FileItem> CreateComparer(SortColumn sort, bool descending, CultureInfo culture)
    {
        var natural = new NaturalStringComparer(culture);
        Comparison<FileItem> byName = (left, right) => natural.Compare(left.DisplayName, right.DisplayName);

        Comparison<FileItem> primary = sort switch
        {
            SortColumn.Modified => (left, right) => left.ModifiedFileTime.CompareTo(right.ModifiedFileTime),
            SortColumn.Created => (left, right) => left.CreatedFileTime.CompareTo(right.CreatedFileTime),
            SortColumn.Size => (left, right) => left.Size.CompareTo(right.Size),
            SortColumn.Type => (left, right) => string.Compare(left.TypeName, right.TypeName, culture, CompareOptions.IgnoreCase),
            SortColumn.Location => (left, right) => natural.Compare(left.FolderText, right.FolderText),
            SortColumn.Relevance => (left, right) => right.Score.CompareTo(left.Score),
            _ => byName
        };

        return Comparer<FileItem>.Create((left, right) =>
        {
            var folderOrder = FolderRank(left).CompareTo(FolderRank(right));
            if (sort != SortColumn.Relevance && folderOrder != 0)
            {
                return descending && sort == SortColumn.Name ? -folderOrder : folderOrder;
            }

            var result = primary(left, right);
            if (result == 0 && !ReferenceEquals(primary, byName))
            {
                result = byName(left, right);
            }

            if (result == 0)
            {
                result = string.CompareOrdinal(left.Path, right.Path);
            }

            return descending && sort != SortColumn.Relevance ? -result : result;
        });
    }

    private static int FolderRank(FileItem item) => item.Kind switch
    {
        ItemKind.Drive => 0,
        ItemKind.Folder => 1,
        ItemKind.Virtual when item.IsContainer => 1,
        _ => 2
    };

    private GroupHeader CategoryHeader(FileItem item)
    {
        var title = item.Category ?? Loc.Get("Group_Unspecified");
        return GetHeader("category:" + title, title, item.CategoryOrder);
    }

    private GroupHeader GroupFor(FileItem item, DisplayOptions options)
    {
        switch (options.Group)
        {
            case GroupKind.Date:
            {
                if (item.Modified == DateTime.MinValue)
                {
                    return GetHeader("date:none", Loc.Get("Group_Unspecified"), 100);
                }

                var group = DateGrouper.GetGroup(item.Modified, options.Now, options.FirstDayOfWeek);
                var order = (int)group;
                if (options.Sort == SortColumn.Modified && !options.Descending)
                {
                    order = -order;
                }

                return GetHeader("date:" + group, Loc.Get("Date_" + group), order);
            }

            case GroupKind.Size:
            {
                var group = SizeGrouper.GetGroup(item.Size, item.IsFolder);
                return GetHeader("size:" + group, Loc.Get("Size_" + group), (int)group);
            }

            case GroupKind.Type:
            {
                var title = string.IsNullOrEmpty(item.TypeName) ? Loc.Get("Group_Unspecified") : item.TypeName;
                return GetHeader("type:" + title.ToUpperInvariant(), title, item.IsFolder ? 0 : 1);
            }

            default:
                return GetHeader("none", string.Empty, 0);
        }
    }

    private GroupHeader GetHeader(string key, string title, int order)
    {
        lock (_gate)
        {
            var fullKey = key + "|" + title;
            if (!_headers.TryGetValue(fullKey, out var header) || header.Order != order)
            {
                var collapsed = header?.IsCollapsed ?? false;
                header = new GroupHeader(key, title, order) { IsCollapsed = collapsed };
                _headers[fullKey] = header;
            }

            return header;
        }
    }
}
