using System.Text;
using System.Text.RegularExpressions;

namespace LendroExplorer.Core.Search;

public static class WildcardPattern
{
    public static bool ContainsWildcard(string text)
    {
        return text.Contains('*') || text.Contains('?');
    }

    public static Regex ToRegex(string pattern)
    {
        var builder = new StringBuilder("^");
        foreach (var character in pattern)
        {
            builder.Append(character switch
            {
                '*' => ".*",
                '?' => ".",
                _ => Regex.Escape(character.ToString())
            });
        }

        builder.Append('$');
        return new Regex(builder.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }

    public static string ToSqliteGlob(string pattern)
    {
        var builder = new StringBuilder(pattern.Length + 4);
        foreach (var character in pattern)
        {
            switch (character)
            {
                case '[':
                    builder.Append("[[]");
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        return builder.ToString();
    }

    public static bool IsMatch(string text, string pattern)
    {
        return MatchCore(text.AsSpan(), pattern.AsSpan());
    }

    private static bool MatchCore(ReadOnlySpan<char> text, ReadOnlySpan<char> pattern)
    {
        var textIndex = 0;
        var patternIndex = 0;
        var starPattern = -1;
        var starText = 0;

        while (textIndex < text.Length)
        {
            if (patternIndex < pattern.Length && (pattern[patternIndex] == '?' || char.ToLowerInvariant(pattern[patternIndex]) == char.ToLowerInvariant(text[textIndex])))
            {
                textIndex++;
                patternIndex++;
            }
            else if (patternIndex < pattern.Length && pattern[patternIndex] == '*')
            {
                starPattern = patternIndex++;
                starText = textIndex;
            }
            else if (starPattern >= 0)
            {
                patternIndex = starPattern + 1;
                textIndex = ++starText;
            }
            else
            {
                return false;
            }
        }

        while (patternIndex < pattern.Length && pattern[patternIndex] == '*')
        {
            patternIndex++;
        }

        return patternIndex == pattern.Length;
    }
}
