using LendroExplorer.Core.Search;

namespace LendroExplorer.Core.Tests;

public sealed class QueryParserTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 15, 0, 0);

    private static SearchQuery Parse(string text) => QueryParser.Parse(text, Now, DayOfWeek.Monday);

    [Fact]
    public void EmptyTextIsEmptyQuery()
    {
        Assert.True(Parse("   ").IsEmpty);
    }

    [Fact]
    public void FoldsTermsAndKeepsPhrases()
    {
        var query = Parse("Canción \"informe final\"");
        Assert.Equal(["cancion", "informe final"], query.Terms);
        Assert.Equal("informe final", query.PrimaryTerm);
    }

    [Fact]
    public void ParsesWildcardsAndExclusions()
    {
        var query = Parse("*.log -borrador !tmp");
        Assert.Equal(["*.log"], query.Wildcards);
        Assert.Equal(["borrador", "tmp"], query.ExcludedTerms);
        Assert.Empty(query.Terms);
    }

    [Fact]
    public void ParsesExtensionsAndTypes()
    {
        var query = Parse("ext:pdf,.DOCX type:imagen");
        Assert.Equal(["pdf", "docx"], query.Extensions);
        Assert.Equal(FileKind.Image, query.Kind);
    }

    [Fact]
    public void ParsesSizeComparisons()
    {
        var greater = Assert.Single(Parse("size:>10MB").Sizes);
        Assert.Equal(new SizeConstraint(ComparisonOperator.Greater, 10L * 1024 * 1024), greater);

        var exact = Parse("tamaño:10MB").Sizes;
        Assert.Equal(2, exact.Count);
        Assert.True(exact.All(constraint => constraint.IsSatisfiedBy(10L * 1024 * 1024 + 5)));
        Assert.False(exact.All(constraint => constraint.IsSatisfiedBy(11L * 1024 * 1024)));

        var keyword = Parse("size:grande").Sizes;
        Assert.True(keyword.All(constraint => constraint.IsSatisfiedBy(200L * 1024 * 1024)));
        Assert.False(keyword.All(constraint => constraint.IsSatisfiedBy(5L * 1024 * 1024)));
    }

    [Fact]
    public void ParsesRelativeDates()
    {
        Assert.Equal(new DateRange(Now.Date, Now.Date.AddDays(1)), Parse("modified:today").Modified);
        Assert.Equal(new DateRange(new DateTime(2026, 12, 14), Now.Date.AddDays(1)), Parse("modified:week").Modified);
        Assert.Equal(new DateRange(new DateTime(2026, 12, 1), new DateTime(2027, 1, 1)), Parse("modified:2026-12").Modified);
        Assert.Equal(new DateRange(new DateTime(2026, 12, 18), new DateTime(2026, 12, 19)), Parse("modificado:ayer").Modified);
    }

    [Fact]
    public void ParsesDateComparisons()
    {
        var range = Parse("modified:>2026-11").Modified;
        Assert.NotNull(range);
        Assert.True(range.Value.Contains(new DateTime(2026, 12, 2)));
        Assert.False(range.Value.Contains(new DateTime(2026, 11, 30)));
    }

    [Fact]
    public void ParsesQuotedFolderFilter()
    {
        var query = Parse("in:\"E:\\Python proyectos\\\" factura");
        Assert.Equal(@"E:\Python proyectos", query.InFolder);
        Assert.Equal(["factura"], query.Terms);
    }

    [Fact]
    public void ParsesRegex()
    {
        Assert.Equal("^a.*z$", Parse("re:^a.*z$").RegexPattern);
        Assert.Equal("\\d+", Parse("informe re:\\d+").RegexPattern);
    }

    [Fact]
    public void UnknownFilterStaysAsTerm()
    {
        Assert.Equal(["autor:ana"], Parse("autor:ana").Terms);
    }
}
