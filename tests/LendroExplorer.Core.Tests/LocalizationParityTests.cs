using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace LendroExplorer.Core.Tests;

public sealed partial class LocalizationParityTests
{
    private static readonly string LocalizationDirectory = Path.Combine(FindRepositoryRoot(), "src", "LendroExplorer", "Localization");

    [Fact]
    public void SpanishAndEnglishHaveTheSameKeys()
    {
        var spanish = Load("Strings.resx");
        var english = Load("Strings.en.resx");

        Assert.Empty(spanish.Keys.Except(english.Keys));
        Assert.Empty(english.Keys.Except(spanish.Keys));
    }

    [Fact]
    public void EveryStringHasTextAndMatchingPlaceholders()
    {
        var spanish = Load("Strings.resx");
        var english = Load("Strings.en.resx");

        foreach (var (key, value) in spanish)
        {
            Assert.False(string.IsNullOrWhiteSpace(value), key);
            Assert.False(string.IsNullOrWhiteSpace(english[key]), key);
            Assert.Equal(Placeholders(value), Placeholders(english[key]));
        }
    }

    private static Dictionary<string, string> Load(string fileName)
    {
        var document = XDocument.Load(Path.Combine(LocalizationDirectory, fileName));
        return document.Root!
            .Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string?)element.Element("value") ?? string.Empty, StringComparer.Ordinal);
    }

    private static string[] Placeholders(string text)
    {
        return [.. PlaceholderPattern().Matches(text).Select(match => match.Groups[1].Value).Distinct().Order(StringComparer.Ordinal)];
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LendroExplorer.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException(AppContext.BaseDirectory);
    }

    [GeneratedRegex(@"\{(\d+)(?:[^}]*)\}")]
    private static partial Regex PlaceholderPattern();
}
