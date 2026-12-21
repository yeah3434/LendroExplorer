using System.Globalization;
using System.Text;
using LendroExplorer.Core.Text;

namespace LendroExplorer.Core.Search;

public static class QueryParser
{
    private const string RegexPrefix = "re:";

    private static readonly Dictionary<string, string> KeyAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ext"] = "ext",
        ["extension"] = "ext",
        ["extensión"] = "ext",
        ["type"] = "type",
        ["kind"] = "type",
        ["tipo"] = "type",
        ["size"] = "size",
        ["tamaño"] = "size",
        ["tam"] = "size",
        ["modified"] = "modified",
        ["datemodified"] = "modified",
        ["dm"] = "modified",
        ["modificado"] = "modified",
        ["fecha"] = "modified",
        ["in"] = "in",
        ["en"] = "in",
        ["path"] = "in",
        ["ruta"] = "in",
        ["re"] = "re",
        ["regex"] = "re"
    };

    private static readonly Dictionary<string, FileKind> KindAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image"] = FileKind.Image,
        ["images"] = FileKind.Image,
        ["picture"] = FileKind.Image,
        ["imagen"] = FileKind.Image,
        ["imagenes"] = FileKind.Image,
        ["imágenes"] = FileKind.Image,
        ["video"] = FileKind.Video,
        ["videos"] = FileKind.Video,
        ["vídeo"] = FileKind.Video,
        ["audio"] = FileKind.Audio,
        ["music"] = FileKind.Audio,
        ["musica"] = FileKind.Audio,
        ["música"] = FileKind.Audio,
        ["doc"] = FileKind.Document,
        ["docs"] = FileKind.Document,
        ["document"] = FileKind.Document,
        ["documento"] = FileKind.Document,
        ["code"] = FileKind.Code,
        ["codigo"] = FileKind.Code,
        ["código"] = FileKind.Code,
        ["archive"] = FileKind.Archive,
        ["zip"] = FileKind.Archive,
        ["comprimido"] = FileKind.Archive,
        ["folder"] = FileKind.Folder,
        ["folders"] = FileKind.Folder,
        ["dir"] = FileKind.Folder,
        ["carpeta"] = FileKind.Folder,
        ["carpetas"] = FileKind.Folder
    };

    private static readonly Dictionary<string, (long Min, long Max)> SizeKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["empty"] = (0, 0),
        ["vacio"] = (0, 0),
        ["vacío"] = (0, 0),
        ["tiny"] = (1, 16 * 1024 - 1),
        ["diminuto"] = (1, 16 * 1024 - 1),
        ["small"] = (16 * 1024, 1024 * 1024 - 1),
        ["pequeño"] = (16 * 1024, 1024 * 1024 - 1),
        ["medium"] = (1024 * 1024, 128L * 1024 * 1024 - 1),
        ["mediano"] = (1024 * 1024, 128L * 1024 * 1024 - 1),
        ["large"] = (128L * 1024 * 1024, 1024L * 1024 * 1024 - 1),
        ["grande"] = (128L * 1024 * 1024, 1024L * 1024 * 1024 - 1),
        ["huge"] = (1024L * 1024 * 1024, 4L * 1024 * 1024 * 1024 - 1),
        ["enorme"] = (1024L * 1024 * 1024, 4L * 1024 * 1024 * 1024 - 1),
        ["gigantic"] = (4L * 1024 * 1024 * 1024, long.MaxValue),
        ["gigantesco"] = (4L * 1024 * 1024 * 1024, long.MaxValue)
    };

    public static SearchQuery Parse(string? text, DateTime now, DayOfWeek firstDayOfWeek)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new SearchQuery();
        }

        var trimmed = text.Trim();
        if (trimmed.StartsWith(RegexPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var pattern = trimmed[RegexPrefix.Length..].Trim();
            return pattern.Length == 0 ? new SearchQuery() : new SearchQuery { RegexPattern = pattern };
        }

        var terms = new List<string>();
        var excluded = new List<string>();
        var wildcards = new List<string>();
        var extensions = new List<string>();
        var sizes = new List<SizeConstraint>();
        FileKind? kind = null;
        DateRange? modified = null;
        string? inFolder = null;
        string? regex = null;

        foreach (var token in Tokenize(trimmed))
        {
            if (!token.Quoted && TrySplitFilter(token.Text, out var key, out var value))
            {
                switch (key)
                {
                    case "ext":
                        extensions.AddRange(ParseExtensions(value));
                        continue;
                    case "type":
                        if (KindAliases.TryGetValue(value, out var parsedKind))
                        {
                            kind = parsedKind;
                        }

                        continue;
                    case "size":
                        sizes.AddRange(ParseSize(value));
                        continue;
                    case "modified":
                        modified = ParseDate(value, now, firstDayOfWeek) ?? modified;
                        continue;
                    case "in":
                        if (value.Length > 0)
                        {
                            inFolder = value.TrimEnd('\\', '/');
                            if (inFolder.Length == 2 && inFolder[1] == ':')
                            {
                                inFolder = inFolder.ToUpperInvariant();
                            }
                        }

                        continue;
                    case "re":
                        if (value.Length > 0)
                        {
                            regex = value;
                        }

                        continue;
                }
            }

            var textValue = token.Text;
            var isExcluded = !token.Quoted && textValue.Length > 1 && (textValue[0] == '-' || textValue[0] == '!');
            if (isExcluded)
            {
                excluded.Add(TextFolding.Fold(textValue[1..]));
                continue;
            }

            var lower = TextFolding.Fold(textValue);
            if (lower.Length == 0)
            {
                continue;
            }

            if (!token.Quoted && WildcardPattern.ContainsWildcard(lower))
            {
                wildcards.Add(lower);
            }
            else
            {
                terms.Add(lower);
            }
        }

        return new SearchQuery
        {
            Terms = terms,
            ExcludedTerms = excluded,
            Wildcards = wildcards,
            Extensions = extensions.Distinct(StringComparer.Ordinal).ToList(),
            Kind = kind,
            Sizes = sizes,
            Modified = modified,
            InFolder = inFolder,
            RegexPattern = regex
        };
    }

    internal readonly record struct Token(string Text, bool Quoted);

    internal static IEnumerable<Token> Tokenize(string text)
    {
        var builder = new StringBuilder();
        var inQuotes = false;
        var quotedToken = false;

        for (var i = 0; i < text.Length; i++)
        {
            var character = text[i];
            if (character == '"')
            {
                inQuotes = !inQuotes;
                if (builder.Length == 0)
                {
                    quotedToken = true;
                }

                continue;
            }

            if (char.IsWhiteSpace(character) && !inQuotes)
            {
                if (builder.Length > 0 || quotedToken)
                {
                    yield return new Token(builder.ToString(), quotedToken);
                }

                builder.Clear();
                quotedToken = false;
                continue;
            }

            builder.Append(character);
        }

        if (builder.Length > 0)
        {
            yield return new Token(builder.ToString(), quotedToken);
        }
    }

    private static bool TrySplitFilter(string token, out string key, out string value)
    {
        key = string.Empty;
        value = string.Empty;
        var colon = token.IndexOf(':');
        if (colon <= 0)
        {
            return false;
        }

        var candidate = token[..colon];
        if (!KeyAliases.TryGetValue(candidate, out var canonical))
        {
            return false;
        }

        key = canonical;
        value = token[(colon + 1)..].Trim();
        return true;
    }

    private static IEnumerable<string> ParseExtensions(string value)
    {
        foreach (var part in value.Split([';', ',', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var extension = part.TrimStart('*').TrimStart('.').ToLowerInvariant();
            if (extension.Length > 0)
            {
                yield return extension;
            }
        }
    }

    internal static IEnumerable<SizeConstraint> ParseSize(string value)
    {
        if (SizeKeywords.TryGetValue(value, out var keywordRange))
        {
            yield return new SizeConstraint(ComparisonOperator.GreaterOrEqual, keywordRange.Min);
            if (keywordRange.Max != long.MaxValue)
            {
                yield return new SizeConstraint(ComparisonOperator.LessOrEqual, keywordRange.Max);
            }

            yield break;
        }

        var rangeSeparator = value.IndexOf("..", StringComparison.Ordinal);
        if (rangeSeparator > 0)
        {
            if (TryParseBytes(value[..rangeSeparator], out var low, out _) && TryParseBytes(value[(rangeSeparator + 2)..], out var high, out _))
            {
                yield return new SizeConstraint(ComparisonOperator.GreaterOrEqual, low);
                yield return new SizeConstraint(ComparisonOperator.LessOrEqual, high);
            }

            yield break;
        }

        var (op, rest) = SplitOperator(value);
        if (!TryParseBytes(rest, out var bytes, out var unitSize))
        {
            yield break;
        }

        if (op == ComparisonOperator.Equal)
        {
            yield return new SizeConstraint(ComparisonOperator.GreaterOrEqual, bytes);
            yield return new SizeConstraint(ComparisonOperator.Less, bytes + Math.Max(1, unitSize));
            yield break;
        }

        yield return new SizeConstraint(op, bytes);
    }

    private static (ComparisonOperator Operator, string Remainder) SplitOperator(string value)
    {
        if (value.StartsWith(">=", StringComparison.Ordinal))
        {
            return (ComparisonOperator.GreaterOrEqual, value[2..]);
        }

        if (value.StartsWith("<=", StringComparison.Ordinal))
        {
            return (ComparisonOperator.LessOrEqual, value[2..]);
        }

        if (value.StartsWith('>'))
        {
            return (ComparisonOperator.Greater, value[1..]);
        }

        if (value.StartsWith('<'))
        {
            return (ComparisonOperator.Less, value[1..]);
        }

        if (value.StartsWith('='))
        {
            return (ComparisonOperator.Equal, value[1..]);
        }

        return (ComparisonOperator.Equal, value);
    }

    internal static bool TryParseBytes(string text, out long bytes, out long unitSize)
    {
        bytes = 0;
        unitSize = 1;
        var trimmed = text.Trim();
        var index = 0;
        while (index < trimmed.Length && (char.IsAsciiDigit(trimmed[index]) || trimmed[index] == '.' || trimmed[index] == ','))
        {
            index++;
        }

        if (index == 0)
        {
            return false;
        }

        var number = trimmed[..index].Replace(',', '.');
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount))
        {
            return false;
        }

        var unit = trimmed[index..].Trim().ToUpperInvariant();
        unitSize = unit switch
        {
            "" or "B" or "BYTES" => 1,
            "K" or "KB" or "KIB" => 1024L,
            "M" or "MB" or "MIB" => 1024L * 1024,
            "G" or "GB" or "GIB" => 1024L * 1024 * 1024,
            "T" or "TB" or "TIB" => 1024L * 1024 * 1024 * 1024,
            _ => -1
        };

        if (unitSize < 0)
        {
            unitSize = 1;
            return false;
        }

        bytes = (long)Math.Round(amount * unitSize);
        return true;
    }

    internal static DateRange? ParseDate(string value, DateTime now, DayOfWeek firstDayOfWeek)
    {
        var today = now.Date;
        switch (value.ToLowerInvariant())
        {
            case "today":
            case "hoy":
                return new DateRange(today, today.AddDays(1));
            case "yesterday":
            case "ayer":
                return new DateRange(today.AddDays(-1), today);
            case "week":
            case "thisweek":
            case "semana":
                var weekStart = Grouping.DateGrouper.StartOfWeek(today, firstDayOfWeek);
                return new DateRange(weekStart, today.AddDays(1));
            case "lastweek":
            case "semanapasada":
                var currentWeek = Grouping.DateGrouper.StartOfWeek(today, firstDayOfWeek);
                return new DateRange(currentWeek.AddDays(-7), currentWeek);
            case "month":
            case "thismonth":
            case "mes":
                var monthStart = new DateTime(today.Year, today.Month, 1);
                return new DateRange(monthStart, monthStart.AddMonths(1));
            case "lastmonth":
            case "mespasado":
                var previousMonth = new DateTime(today.Year, today.Month, 1).AddMonths(-1);
                return new DateRange(previousMonth, previousMonth.AddMonths(1));
            case "year":
            case "thisyear":
            case "año":
                return new DateRange(new DateTime(today.Year, 1, 1), new DateTime(today.Year + 1, 1, 1));
        }

        var rangeSeparator = value.IndexOf("..", StringComparison.Ordinal);
        if (rangeSeparator > 0)
        {
            var start = ParseDatePeriod(value[..rangeSeparator]);
            var end = ParseDatePeriod(value[(rangeSeparator + 2)..]);
            if (start is { } first && end is { } last)
            {
                return new DateRange(first.StartLocal, last.EndLocalExclusive);
            }

            return null;
        }

        var (op, rest) = SplitOperator(value);
        var period = ParseDatePeriod(rest);
        if (period is not { } range)
        {
            return null;
        }

        return op switch
        {
            ComparisonOperator.Greater => new DateRange(range.EndLocalExclusive, DateTime.MaxValue),
            ComparisonOperator.GreaterOrEqual => new DateRange(range.StartLocal, DateTime.MaxValue),
            ComparisonOperator.Less => new DateRange(DateTime.MinValue, range.StartLocal),
            ComparisonOperator.LessOrEqual => new DateRange(DateTime.MinValue, range.EndLocalExclusive),
            _ => range
        };
    }

    private static DateRange? ParseDatePeriod(string text)
    {
        var formats = new (string Format, Func<DateTime, DateTime> End)[]
        {
            ("yyyy-MM-dd", start => start.AddDays(1)),
            ("yyyy-M-d", start => start.AddDays(1)),
            ("dd/MM/yyyy", start => start.AddDays(1)),
            ("d/M/yyyy", start => start.AddDays(1)),
            ("yyyy-MM", start => start.AddMonths(1)),
            ("yyyy-M", start => start.AddMonths(1)),
            ("yyyy", start => start.AddYears(1))
        };

        foreach (var (format, end) in formats)
        {
            if (DateTime.TryParseExact(text.Trim(), format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
            {
                return new DateRange(start, end(start));
            }
        }

        return null;
    }
}
