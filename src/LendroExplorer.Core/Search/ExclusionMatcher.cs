namespace LendroExplorer.Core.Search;

public sealed class ExclusionMatcher
{
    private static readonly string[] BuiltInNames = ["$Recycle.Bin", "System Volume Information", "WinSxS", "$WinREAgent", "Config.Msi"];

    private readonly List<string> _pathPrefixes = [];
    private readonly List<string> _pathPatterns = [];
    private readonly List<string> _namePatterns = [];
    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);

    public ExclusionMatcher(IEnumerable<string> patterns, Func<string, string>? expand = null)
    {
        expand ??= Environment.ExpandEnvironmentVariables;
        foreach (var name in BuiltInNames)
        {
            _names.Add(name);
        }

        foreach (var raw in patterns)
        {
            var pattern = expand(raw.Trim()).TrimEnd('\\', '/').Replace('/', '\\');
            if (pattern.Length == 0)
            {
                continue;
            }

            var hasSeparator = pattern.Contains('\\');
            var hasWildcard = WildcardPattern.ContainsWildcard(pattern);

            if (hasSeparator && !hasWildcard)
            {
                _pathPrefixes.Add(pattern);
            }
            else if (hasSeparator)
            {
                _pathPatterns.Add(pattern);
            }
            else if (hasWildcard)
            {
                _namePatterns.Add(pattern);
            }
            else
            {
                _names.Add(pattern);
            }
        }
    }

    public bool IsExcluded(string fullPath, string name)
    {
        if (_names.Contains(name))
        {
            return true;
        }

        foreach (var pattern in _namePatterns)
        {
            if (WildcardPattern.IsMatch(name, pattern))
            {
                return true;
            }
        }

        foreach (var prefix in _pathPrefixes)
        {
            if (IsSameOrChild(prefix, fullPath))
            {
                return true;
            }
        }

        foreach (var pattern in _pathPatterns)
        {
            if (WildcardPattern.IsMatch(fullPath, pattern))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsSameOrChild(string parent, string path)
    {
        var trimmedParent = parent.TrimEnd('\\');
        if (!path.StartsWith(trimmedParent, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return path.Length == trimmedParent.Length || path[trimmedParent.Length] == '\\';
    }
}
