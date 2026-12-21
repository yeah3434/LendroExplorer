namespace LendroExplorer.Core.Grouping;

public enum GroupKind
{
    None,
    Date,
    Type,
    Size
}

public enum DateGroup
{
    Future,
    Today,
    Yesterday,
    EarlierThisWeek,
    LastWeek,
    EarlierThisMonth,
    LastMonth,
    Older
}

public enum SizeGroup
{
    Folders,
    Empty,
    Tiny,
    Small,
    Medium,
    Large,
    Huge,
    Gigantic
}

public static class DateGrouper
{
    public static DateGroup GetGroup(DateTime localTime, DateTime now, DayOfWeek firstDayOfWeek)
    {
        var today = now.Date;
        if (localTime >= today.AddDays(1))
        {
            return DateGroup.Future;
        }

        if (localTime >= today)
        {
            return DateGroup.Today;
        }

        if (localTime >= today.AddDays(-1))
        {
            return DateGroup.Yesterday;
        }

        var weekStart = StartOfWeek(today, firstDayOfWeek);
        if (localTime >= weekStart)
        {
            return DateGroup.EarlierThisWeek;
        }

        if (localTime >= weekStart.AddDays(-7))
        {
            return DateGroup.LastWeek;
        }

        var monthStart = new DateTime(today.Year, today.Month, 1, 0, 0, 0, today.Kind);
        if (localTime >= monthStart)
        {
            return DateGroup.EarlierThisMonth;
        }

        if (localTime >= monthStart.AddMonths(-1))
        {
            return DateGroup.LastMonth;
        }

        return DateGroup.Older;
    }

    public static DateTime StartOfWeek(DateTime date, DayOfWeek firstDayOfWeek)
    {
        var offset = ((int)date.DayOfWeek - (int)firstDayOfWeek + 7) % 7;
        return date.Date.AddDays(-offset);
    }
}

public static class SizeGrouper
{
    private const long Kilobyte = 1024;
    private const long Megabyte = Kilobyte * 1024;
    private const long Gigabyte = Megabyte * 1024;

    public static SizeGroup GetGroup(long bytes, bool isFolder)
    {
        if (isFolder)
        {
            return SizeGroup.Folders;
        }

        return bytes switch
        {
            <= 0 => SizeGroup.Empty,
            < 16 * Kilobyte => SizeGroup.Tiny,
            < Megabyte => SizeGroup.Small,
            < 128 * Megabyte => SizeGroup.Medium,
            < Gigabyte => SizeGroup.Large,
            < 4 * Gigabyte => SizeGroup.Huge,
            _ => SizeGroup.Gigantic
        };
    }
}
