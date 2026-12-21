using LendroExplorer.Core.Search;

namespace LendroExplorer.Core.Tests;

public sealed class SearchSqlBuilderTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 15, 0, 0);

    [Fact]
    public void LongTermUsesPrefixThenTrigramIndex()
    {
        var stages = SearchSqlBuilder.Build(QueryParser.Parse("informe", Now, DayOfWeek.Monday), 50);

        Assert.Equal([SqlStageKind.Prefix, SqlStageKind.Contains], stages.Select(stage => stage.Kind));
        Assert.Equal("informe", stages[0].Parameters["@p"]);
        Assert.Equal("\"informe\"", stages[1].Parameters["@fts"]);
        Assert.Contains("files_fts MATCH @fts", stages[1].Sql, StringComparison.Ordinal);
        Assert.All(stages, stage => Assert.Contains("LIMIT", stage.Sql, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ShortTermFallsBackToInstr()
    {
        var stages = SearchSqlBuilder.Build(QueryParser.Parse("ab", Now, DayOfWeek.Monday), 50);
        Assert.DoesNotContain("@fts", stages[1].Parameters.Keys);
        Assert.Contains("instr(f.name_lower, @p)", stages[1].Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void FilterOnlyQueryUsesSingleStage()
    {
        var stage = Assert.Single(SearchSqlBuilder.Build(QueryParser.Parse("ext:pdf modified:today", Now, DayOfWeek.Monday), 50));
        Assert.Equal(SqlStageKind.Filtered, stage.Kind);
        Assert.Contains("ORDER BY f.mtime DESC", stage.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void EscapesFtsQuotes()
    {
        Assert.Equal("\"di\"\"go\"", SearchSqlBuilder.ToFtsPhrase("di\"go"));
    }

    [Fact]
    public void UsesParametersInsteadOfInlinedText()
    {
        var stages = SearchSqlBuilder.Build(QueryParser.Parse("x'; DROP TABLE files; --", Now, DayOfWeek.Monday), 10);
        Assert.All(stages, stage => Assert.DoesNotContain("DROP TABLE", stage.Sql, StringComparison.OrdinalIgnoreCase));
    }
}
