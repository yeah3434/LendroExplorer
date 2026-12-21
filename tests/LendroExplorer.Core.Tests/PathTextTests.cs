using LendroExplorer.Core.Paths;

namespace LendroExplorer.Core.Tests;

public sealed class PathTextTests
{
    [Theory]
    [InlineData("c:/Users/", @"C:\Users")]
    [InlineData("c:", @"C:\")]
    [InlineData(@"d:\", @"D:\")]
    [InlineData(@"\\?\C:\Datos\Proyecto", @"C:\Datos\Proyecto")]
    [InlineData(@"\\servidor\recurso\\carpeta\", @"\\servidor\recurso\carpeta")]
    [InlineData(@"\\?\UNC\servidor\recurso", @"\\servidor\recurso")]
    public void Normalizes(string input, string expected)
    {
        Assert.Equal(expected, PathText.Normalize(input));
    }

    [Theory]
    [InlineData(@"C:\a\b", @"C:\a")]
    [InlineData(@"C:\a", @"C:\")]
    [InlineData(@"\\srv\share\dir", @"\\srv\share")]
    public void GetsParent(string path, string expected)
    {
        Assert.Equal(expected, PathText.GetParent(path));
    }

    [Fact]
    public void DriveRootHasNoParent()
    {
        Assert.Null(PathText.GetParent(@"C:\"));
    }

    [Fact]
    public void GetsNames()
    {
        Assert.Equal("b.txt", PathText.GetName(@"C:\a\b.txt"));
        Assert.Equal(@"C:\", PathText.GetName(@"C:\"));
        Assert.Equal("Python proyectos", PathText.GetName(@"E:\Python proyectos\"));
    }

    [Fact]
    public void SplitsSegmentsForBreadcrumbs()
    {
        Assert.Equal([@"E:\", @"E:\Python proyectos", @"E:\Python proyectos\lendroexplorer"], PathText.GetSegments(@"E:\Python proyectos\lendroexplorer"));
        Assert.Equal([@"\\srv", @"\\srv\share", @"\\srv\share\d"], PathText.GetSegments(@"\\srv\share\d"));
    }

    [Theory]
    [InlineData("informe.final.pdf", false, 13)]
    [InlineData(".gitignore", false, 10)]
    [InlineData("sin_extension", false, 13)]
    [InlineData("carpeta.v2", true, 10)]
    public void RenameSelectsNameWithoutExtension(string name, bool isFolder, int expected)
    {
        Assert.Equal(expected, PathText.RenameSelectionLength(name, isFolder));
    }

    [Fact]
    public void DetectsChildren()
    {
        Assert.True(PathText.IsSameOrChild(@"C:\a", @"C:\a\b"));
        Assert.True(PathText.IsSameOrChild(@"C:\a\", @"c:\A"));
        Assert.False(PathText.IsSameOrChild(@"C:\a", @"C:\ab"));
    }

    [Theory]
    [InlineData("a:b", true)]
    [InlineData("nota?.txt", true)]
    [InlineData("termina.", true)]
    [InlineData("termina ", true)]
    [InlineData("..", true)]
    [InlineData("   ", true)]
    [InlineData("Canción Ñandú.mp3", false)]
    [InlineData("informe final.pdf", false)]
    public void ValidatesNames(string name, bool invalid)
    {
        Assert.Equal(invalid, PathText.HasInvalidNameCharacters(name));
    }

    [Fact]
    public void AddsLongPathPrefixOnlyWhenNeeded()
    {
        var shortPath = @"C:\corto\archivo.txt";
        Assert.Equal(shortPath, PathText.ToLongPath(shortPath));

        var longPath = @"C:\" + string.Join('\\', Enumerable.Repeat("segmento_largo", 20));
        Assert.Equal(@"\\?\" + longPath, PathText.ToLongPath(longPath));

        var longUnc = @"\\srv\share\" + string.Join('\\', Enumerable.Repeat("segmento_largo", 20));
        Assert.StartsWith(@"\\?\UNC\srv\share\", PathText.ToLongPath(longUnc), StringComparison.Ordinal);
        Assert.Equal(longUnc, PathText.StripLongPrefix(PathText.ToLongPath(longUnc)));
    }

    [Fact]
    public void CombinesPaths()
    {
        Assert.Equal(@"C:\a", PathText.Combine(@"C:\", "a"));
        Assert.Equal(@"C:\x\a", PathText.Combine(@"C:\x", "a"));
    }
}
