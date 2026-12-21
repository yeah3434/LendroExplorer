using System.Globalization;
using System.Text;

namespace LendroExplorer.Core.Text;

public static class TextFolding
{
    private const int TableSize = 0x250;
    private static readonly char[] FoldTable = BuildTable();

    public static char Fold(char value)
    {
        if (value < TableSize)
        {
            return FoldTable[value];
        }

        return char.ToLowerInvariant(value);
    }

    public static string Fold(string value)
    {
        return string.Create(value.Length, value, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = Fold(source[i]);
            }
        });
    }

    private static char[] BuildTable()
    {
        var table = new char[TableSize];
        for (var i = 0; i < TableSize; i++)
        {
            var character = (char)i;
            table[i] = char.ToLowerInvariant(StripDiacritic(character));
        }

        return table;
    }

    private static char StripDiacritic(char value)
    {
        if (value < 0x80 || char.IsSurrogate(value))
        {
            return value;
        }

        var decomposed = value.ToString().Normalize(NormalizationForm.FormD);
        foreach (var candidate in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(candidate) != UnicodeCategory.NonSpacingMark)
            {
                return candidate;
            }
        }

        return value;
    }
}
