using LendroExplorer.Core.Grouping;

namespace LendroExplorer.Core.Tests;

public sealed class GroupingTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 15, 0, 0);

    [Theory]
    [InlineData(2026, 12, 20, DateGroup.Future)]
    [InlineData(2026, 12, 19, DateGroup.Today)]
    [InlineData(2026, 12, 18, DateGroup.Yesterday)]
    [InlineData(2026, 12, 15, DateGroup.EarlierThisWeek)]
    [InlineData(2026, 12, 14, DateGroup.EarlierThisWeek)]
    [InlineData(2026, 12, 10, DateGroup.LastWeek)]
    [InlineData(2026, 12, 3, DateGroup.EarlierThisMonth)]
    [InlineData(2026, 11, 15, DateGroup.LastMonth)]
    [InlineData(2026, 10, 1, DateGroup.Older)]
    public void ClassifiesDatesLikeExplorer(int year, int month, int day, DateGroup expected)
    {
        var value = new DateTime(year, month, day, 9, 30, 0);
        Assert.Equal(expected, DateGrouper.GetGroup(value, Now, DayOfWeek.Monday));
    }

    [Fact]
    public void WeekStartFollowsCulture()
    {
        Assert.Equal(new DateTime(2026, 12, 14), DateGrouper.StartOfWeek(Now, DayOfWeek.Monday));
        Assert.Equal(new DateTime(2026, 12, 13), DateGrouper.StartOfWeek(Now, DayOfWeek.Sunday));
        Assert.Equal(DateGroup.EarlierThisWeek, DateGrouper.GetGroup(new DateTime(2026, 12, 13, 8, 0, 0), Now, DayOfWeek.Sunday));
        Assert.Equal(DateGroup.LastWeek, DateGrouper.GetGroup(new DateTime(2026, 12, 13, 8, 0, 0), Now, DayOfWeek.Monday));
    }

    [Theory]
    [InlineData(0L, false, SizeGroup.Empty)]
    [InlineData(10L * 1024, false, SizeGroup.Tiny)]
    [InlineData(500L * 1024, false, SizeGroup.Small)]
    [InlineData(5L * 1024 * 1024, false, SizeGroup.Medium)]
    [InlineData(200L * 1024 * 1024, false, SizeGroup.Large)]
    [InlineData(2L * 1024 * 1024 * 1024, false, SizeGroup.Huge)]
    [InlineData(5L * 1024 * 1024 * 1024, false, SizeGroup.Gigantic)]
    [InlineData(123L, true, SizeGroup.Folders)]
    public void ClassifiesSizes(long bytes, bool isFolder, SizeGroup expected)
    {
        Assert.Equal(expected, SizeGrouper.GetGroup(bytes, isFolder));
    }
}
