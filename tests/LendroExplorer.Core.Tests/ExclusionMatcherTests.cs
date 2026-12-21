using LendroExplorer.Core.Search;

namespace LendroExplorer.Core.Tests;

public sealed class ExclusionMatcherTests
{
    private static readonly ExclusionMatcher Matcher = new(
        [@"C:\Windows", @"*\node_modules", ".git", "*.tmp", @"%ROOT%\cache"],
        value => value.Replace("%ROOT%", @"D:\datos", StringComparison.Ordinal));

    [Theory]
    [InlineData(@"C:\Windows", "Windows", true)]
    [InlineData(@"C:\Windows\System32", "System32", true)]
    [InlineData(@"C:\Windowsx", "Windowsx", false)]
    [InlineData(@"D:\proyecto\node_modules", "node_modules", true)]
    [InlineData(@"D:\proyecto\.git", ".git", true)]
    [InlineData(@"D:\proyecto\copia.TMP", "copia.TMP", true)]
    [InlineData(@"D:\datos\cache\a", "a", true)]
    [InlineData(@"E:\$Recycle.Bin", "$Recycle.Bin", true)]
    [InlineData(@"E:\System Volume Information", "System Volume Information", true)]
    [InlineData(@"D:\proyecto\src", "src", false)]
    public void ExcludesConfiguredPaths(string path, string name, bool expected)
    {
        Assert.Equal(expected, Matcher.IsExcluded(path, name));
    }
}
