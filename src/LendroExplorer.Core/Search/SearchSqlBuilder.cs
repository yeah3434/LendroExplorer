using System.Text;

namespace LendroExplorer.Core.Search;

public enum SqlStageKind
{
    Filtered,
    Prefix,
    Contains
}

public sealed record SqlStage(SqlStageKind Kind, string Sql, IReadOnlyDictionary<string, object> Parameters);

public static class SearchSqlBuilder
{
    public const int DirectoryAttribute = 16;
    public const int TrigramMinimumLength = 3;
    private const string PrefixUpperBoundSuffix = "\U0010FFFF";
    private const string SelectColumns = "SELECT f.id, f.name, d.path, f.size, f.mtime, f.attrs FROM files f JOIN dirs d ON d.id = f.dir_id";

    public static IReadOnlyList<SqlStage> Build(SearchQuery query, int limit)
    {
        var parameters = new Dictionary<string, object>(StringComparer.Ordinal);
        var filters = BuildFilters(query, parameters);
        var primary = query.PrimaryTerm;

        if (primary is null)
        {
            var sql = Compose(filters, "ORDER BY f.mtime DESC", limit);
            return [new SqlStage(SqlStageKind.Filtered, sql, parameters)];
        }

        var prefixParameters = new Dictionary<string, object>(parameters, StringComparer.Ordinal)
        {
            ["@p"] = primary,
            ["@pn"] = primary + PrefixUpperBoundSuffix
        };
        var prefixFilters = new List<string>(filters) { "f.name_lower >= @p AND f.name_lower < @pn" };
        var prefixStage = new SqlStage(SqlStageKind.Prefix, Compose(prefixFilters, "ORDER BY length(f.name_lower), f.mtime DESC", limit), prefixParameters);

        var containsParameters = new Dictionary<string, object>(prefixParameters, StringComparer.Ordinal);
        var containsFilters = new List<string>(filters);
        if (primary.Length >= TrigramMinimumLength)
        {
            containsParameters["@fts"] = ToFtsPhrase(primary);
            containsFilters.Insert(0, "f.id IN (SELECT rowid FROM files_fts WHERE files_fts MATCH @fts)");
        }
        else
        {
            containsFilters.Add("instr(f.name_lower, @p) > 0");
        }

        containsFilters.Add("NOT (f.name_lower >= @p AND f.name_lower < @pn)");
        var containsStage = new SqlStage(SqlStageKind.Contains, Compose(containsFilters, string.Empty, limit), containsParameters);

        return [prefixStage, containsStage];
    }

    public static string ToFtsPhrase(string term)
    {
        return "\"" + term.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    public static long ToFileTimeUtc(DateTime local)
    {
        if (local <= new DateTime(1601, 1, 2))
        {
            return 0;
        }

        if (local >= new DateTime(9999, 1, 1))
        {
            return long.MaxValue;
        }

        return DateTime.SpecifyKind(local, DateTimeKind.Local).ToFileTimeUtc();
    }

    private static List<string> BuildFilters(SearchQuery query, Dictionary<string, object> parameters)
    {
        var filters = new List<string>();
        var primary = query.PrimaryTerm;
        var termIndex = 0;

        foreach (var term in query.Terms)
        {
            if (ReferenceEquals(term, primary))
            {
                continue;
            }

            var name = "@t" + termIndex++;
            parameters[name] = term;
            filters.Add($"instr(f.name_lower, {name}) > 0");
        }

        for (var i = 0; i < query.ExcludedTerms.Count; i++)
        {
            var name = "@x" + i;
            parameters[name] = query.ExcludedTerms[i];
            filters.Add($"instr(f.name_lower, {name}) = 0");
        }

        for (var i = 0; i < query.Wildcards.Count; i++)
        {
            var name = "@g" + i;
            parameters[name] = WildcardPattern.ToSqliteGlob(query.Wildcards[i]);
            filters.Add($"f.name_lower GLOB {name}");
        }

        if (query.Extensions.Count > 0)
        {
            filters.Add("f.ext IN (" + AddList(parameters, "@e", query.Extensions) + ")");
        }

        if (query.Kind is FileKind.Folder)
        {
            filters.Add($"(f.attrs & {DirectoryAttribute}) <> 0");
        }
        else if (query.Kind is { } kind)
        {
            filters.Add($"(f.attrs & {DirectoryAttribute}) = 0");
            filters.Add("f.ext IN (" + AddList(parameters, "@k", FileTypeCatalog.GetExtensions(kind).Order(StringComparer.Ordinal).ToList()) + ")");
        }

        for (var i = 0; i < query.Sizes.Count; i++)
        {
            var constraint = query.Sizes[i];
            var name = "@s" + i;
            parameters[name] = constraint.Bytes;
            filters.Add($"(f.attrs & {DirectoryAttribute}) = 0 AND f.size {ToSql(constraint.Operator)} {name}");
        }

        if (query.Modified is { } modified)
        {
            parameters["@m0"] = ToFileTimeUtc(modified.StartLocal);
            parameters["@m1"] = ToFileTimeUtc(modified.EndLocalExclusive);
            filters.Add("f.mtime >= @m0 AND f.mtime < @m1");
        }

        if (query.InFolder is { } folder)
        {
            parameters["@in"] = folder;
            parameters["@in0"] = folder + "\\";
            parameters["@in1"] = folder + "]";
            filters.Add("(d.path = @in OR (d.path >= @in0 AND d.path < @in1))");
        }

        if (query.RegexPattern is { } pattern)
        {
            parameters["@re"] = pattern;
            filters.Add("f.name REGEXP @re");
        }

        return filters;
    }

    private static string AddList(Dictionary<string, object> parameters, string prefix, IReadOnlyList<string> values)
    {
        var names = new StringBuilder();
        for (var i = 0; i < values.Count; i++)
        {
            var name = prefix + i;
            parameters[name] = values[i];
            if (i > 0)
            {
                names.Append(", ");
            }

            names.Append(name);
        }

        return names.ToString();
    }

    private static string ToSql(ComparisonOperator comparison)
    {
        return comparison switch
        {
            ComparisonOperator.Greater => ">",
            ComparisonOperator.GreaterOrEqual => ">=",
            ComparisonOperator.Less => "<",
            ComparisonOperator.LessOrEqual => "<=",
            _ => "="
        };
    }

    private static string Compose(IReadOnlyList<string> filters, string orderBy, int limit)
    {
        var builder = new StringBuilder(SelectColumns);
        if (filters.Count > 0)
        {
            builder.Append(" WHERE ").Append(string.Join(" AND ", filters));
        }

        if (orderBy.Length > 0)
        {
            builder.Append(' ').Append(orderBy);
        }

        builder.Append(" LIMIT ").Append(limit);
        return builder.ToString();
    }
}
