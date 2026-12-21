using LendroExplorer.Core.Search;

namespace LendroExplorer.Core.Tests;

public sealed class QueryEvaluatorTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 15, 0, 0);

    private static QueryEvaluator Create(string text) => new(QueryParser.Parse(text, Now, DayOfWeek.Monday));

    [Fact]
    public void CombinesFilters()
    {
        var evaluator = Create("informe ext:pdf size:>1KB");
        Assert.True(evaluator.Matches("Informe-2026.pdf", false, 5000, Now));
        Assert.False(evaluator.Matches("Informe-2026.docx", false, 5000, Now));
        Assert.False(evaluator.Matches("Informe-2026.pdf", false, 100, Now));
        Assert.False(evaluator.Matches("Informe-2026.pdf", true, 5000, Now));
        Assert.False(evaluator.Matches("Factura.pdf", false, 5000, Now));
    }

    [Fact]
    public void MatchesWithoutAccents()
    {
        Assert.True(Create("cancion").Matches("Canción favorita.mp3", false, 10, Now));
        Assert.True(Create("canción").Matches("CANCION.mp3", false, 10, Now));
    }

    [Fact]
    public void ExcludesTerms()
    {
        var evaluator = Create("informe -borrador");
        Assert.True(evaluator.Matches("informe final.docx", false, 1, Now));
        Assert.False(evaluator.Matches("informe borrador.docx", false, 1, Now));
    }

    [Fact]
    public void FiltersFoldersAndKinds()
    {
        Assert.True(Create("type:carpeta").Matches("Proyectos", true, 0, Now));
        Assert.False(Create("type:carpeta").Matches("foto.jpg", false, 0, Now));
        Assert.True(Create("type:imagen").Matches("foto.JPG", false, 0, Now));
        Assert.False(Create("type:imagen").Matches("notas.txt", false, 0, Now));
    }

    [Fact]
    public void AppliesWildcardsAndDates()
    {
        var evaluator = Create("*.log modified:today");
        Assert.True(evaluator.Matches("servicio.log", false, 1, Now.AddHours(-2)));
        Assert.False(evaluator.Matches("servicio.log", false, 1, Now.AddDays(-2)));
        Assert.False(evaluator.Matches("servicio.txt", false, 1, Now));
    }

    [Fact]
    public void AppliesRegex()
    {
        var evaluator = Create("re:^IMG_\\d{4}\\.jpg$");
        Assert.True(evaluator.Matches("IMG_1234.jpg", false, 1, Now));
        Assert.False(evaluator.Matches("IMG_12.jpg", false, 1, Now));
    }

    [Fact]
    public void RejectsInvalidRegex()
    {
        Assert.False(QueryEvaluator.TryCreate(new SearchQuery { RegexPattern = "([" }, out var evaluator));
        Assert.Null(evaluator);
    }
}
