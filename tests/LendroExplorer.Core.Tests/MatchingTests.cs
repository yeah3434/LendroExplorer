using System.Globalization;
using LendroExplorer.Core.Search;
using LendroExplorer.Core.Text;

namespace LendroExplorer.Core.Tests;

public sealed class MatchingTests
{
    [Theory]
    [InlineData("informe.pdf", "informe", MatchTier.Exact)]
    [InlineData("informe", "INFORME", MatchTier.Exact)]
    [InlineData("informes.pdf", "informe", MatchTier.Prefix)]
    [InlineData("mi informe.pdf", "informe", MatchTier.WordBoundary)]
    [InlineData("MiInforme.pdf", "informe", MatchTier.WordBoundary)]
    [InlineData("reporte2026.pdf", "2026", MatchTier.WordBoundary)]
    [InlineData("supportreport.txt", "report", MatchTier.Substring)]
    [InlineData("factura.pdf", "informe", MatchTier.None)]
    public void ClassifiesNameMatches(string name, string term, MatchTier expected)
    {
        Assert.Equal(expected, NameRanker.Classify(name, term));
    }

    [Fact]
    public void MultipleTermsUseWeakestTier()
    {
        Assert.Equal(MatchTier.WordBoundary, NameRanker.Classify("informe final.pdf", ["informe", "final"]));
        Assert.Equal(MatchTier.None, NameRanker.Classify("informe final.pdf", ["informe", "borrador"]));
    }

    [Fact]
    public void RankingPrefersTierThenRecency()
    {
        var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        var exactOld = NameRanker.Score(MatchTier.Exact, false, now.AddYears(-3), now, 10);
        var prefixNew = NameRanker.Score(MatchTier.Prefix, false, now, now, 10);
        var prefixOld = NameRanker.Score(MatchTier.Prefix, false, now.AddYears(-3), now, 10);
        Assert.True(exactOld > prefixNew);
        Assert.True(prefixNew > prefixOld);
        Assert.True(NameRanker.Score(MatchTier.Prefix, true, now, now, 10) > prefixNew);
    }

    [Fact]
    public void FuzzyFindsContiguousMatchesWithRanges()
    {
        var match = FuzzyMatcher.Match("Documentos", "doc");
        Assert.NotNull(match);
        Assert.Equal([new TextRange(0, 3)], match.Ranges);
    }

    [Fact]
    public void FuzzyIgnoresAccents()
    {
        var match = FuzzyMatcher.Match("Canción.mp3", "cancion");
        Assert.NotNull(match);
        Assert.Equal([new TextRange(0, 7)], match.Ranges);
    }

    [Fact]
    public void FuzzyFindsSubsequences()
    {
        Assert.NotNull(FuzzyMatcher.Match("LendroExplorer.exe", "lex"));
        Assert.Null(FuzzyMatcher.Match("abc", "xyz"));
    }

    [Fact]
    public void FuzzyPrefersPrefix()
    {
        var prefix = FuzzyMatcher.Match("informe.pdf", "inf");
        var inside = FuzzyMatcher.Match("mi_informe.pdf", "inf");
        Assert.NotNull(prefix);
        Assert.NotNull(inside);
        Assert.True(prefix.Score > inside.Score);
    }

    [Theory]
    [InlineData("informe.pdf", "*.pdf", true)]
    [InlineData("informe.pdf", "inf?rme.*", true)]
    [InlineData("INFORME.PDF", "*.pdf", true)]
    [InlineData("informe.pdf", "*.doc", false)]
    [InlineData("a", "?", true)]
    [InlineData("", "*", true)]
    public void MatchesWildcards(string text, string pattern, bool expected)
    {
        Assert.Equal(expected, WildcardPattern.IsMatch(text, pattern));
        Assert.Equal(expected, WildcardPattern.ToRegex(pattern).IsMatch(text));
    }

    [Fact]
    public void EscapesSqliteGlobBrackets()
    {
        Assert.Equal("a[[]1]*", WildcardPattern.ToSqliteGlob("a[1]*"));
    }

    [Fact]
    public void FoldsDiacritics()
    {
        Assert.Equal("aeiou n u", TextFolding.Fold("ÁÉÍÓÚ Ñ Ü"));
        Assert.Equal('c', TextFolding.Fold('Ç'));
    }

    [Fact]
    public void SortsNaturally()
    {
        var comparer = new NaturalStringComparer(CultureInfo.InvariantCulture);
        var items = new List<string> { "archivo10", "Archivo2", "archivo1", "archivo", "archivo02" };
        items.Sort(comparer);
        Assert.Equal(["archivo", "archivo1", "Archivo2", "archivo02", "archivo10"], items);
        Assert.True(comparer.Compare("a", "B") < 0);
        Assert.Equal(0, comparer.Compare(null, null));
    }

    [Fact]
    public void ClassifiesFileTypes()
    {
        Assert.Equal(FileKind.Image, FileTypeCatalog.Classify("png"));
        Assert.Equal(FileKind.Code, FileTypeCatalog.Classify("cs"));
        Assert.Null(FileTypeCatalog.Classify("xyz123"));
        Assert.Equal("pdf", FileTypeCatalog.ExtensionOf("Informe.PDF"));
        Assert.Equal(string.Empty, FileTypeCatalog.ExtensionOf(".gitignore"));
        Assert.Equal(string.Empty, FileTypeCatalog.ExtensionOf("archivo."));
        Assert.True(FileTypeCatalog.IsTextPreviewable("md"));
    }
}
