using System.Text.RegularExpressions;
using LendroExplorer.Core.Text;

namespace LendroExplorer.Core.Search;

public sealed class QueryEvaluator
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);
    private readonly SearchQuery _query;
    private readonly Regex? _regex;
    private readonly IReadOnlySet<string>? _kindExtensions;

    public QueryEvaluator(SearchQuery query)
    {
        _query = query;
        if (query.RegexPattern is { } pattern)
        {
            _regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
        }

        if (query.Kind is { } kind && kind != FileKind.Folder)
        {
            _kindExtensions = FileTypeCatalog.GetExtensions(kind);
        }
    }

    public SearchQuery Query => _query;

    public static bool TryCreate(SearchQuery query, out QueryEvaluator? evaluator)
    {
        try
        {
            evaluator = new QueryEvaluator(query);
            return true;
        }
        catch (ArgumentException)
        {
            evaluator = null;
            return false;
        }
    }

    public bool Matches(string name, bool isDirectory, long size, DateTime modifiedLocal)
    {
        var folded = TextFolding.Fold(name);

        foreach (var term in _query.Terms)
        {
            if (!folded.Contains(term, StringComparison.Ordinal))
            {
                return false;
            }
        }

        foreach (var term in _query.ExcludedTerms)
        {
            if (folded.Contains(term, StringComparison.Ordinal))
            {
                return false;
            }
        }

        foreach (var pattern in _query.Wildcards)
        {
            if (!WildcardPattern.IsMatch(folded, pattern))
            {
                return false;
            }
        }

        if (_query.Extensions.Count > 0 || _kindExtensions is not null)
        {
            if (isDirectory)
            {
                return false;
            }

            var extension = FileTypeCatalog.ExtensionOf(name);
            if (_query.Extensions.Count > 0 && !_query.Extensions.Contains(extension, StringComparer.Ordinal))
            {
                return false;
            }

            if (_kindExtensions is not null && !_kindExtensions.Contains(extension))
            {
                return false;
            }
        }

        if (_query.Kind == FileKind.Folder && !isDirectory)
        {
            return false;
        }

        if (_query.Sizes.Count > 0)
        {
            if (isDirectory)
            {
                return false;
            }

            foreach (var constraint in _query.Sizes)
            {
                if (!constraint.IsSatisfiedBy(size))
                {
                    return false;
                }
            }
        }

        if (_query.Modified is { } range && !range.Contains(modifiedLocal))
        {
            return false;
        }

        if (_regex is not null)
        {
            try
            {
                if (!_regex.IsMatch(name))
                {
                    return false;
                }
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }

        return true;
    }
}
