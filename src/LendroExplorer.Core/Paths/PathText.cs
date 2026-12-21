namespace LendroExplorer.Core.Paths;

public static class PathText
{
    private const string LongPrefix = @"\\?\";
    private const string LongUncPrefix = @"\\?\UNC\";
    private const int LongPathThreshold = 240;

    public static string ToLongPath(string path)
    {
        if (path.StartsWith(LongPrefix, StringComparison.Ordinal) || path.Length < LongPathThreshold)
        {
            return path;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return LongUncPrefix + path[2..];
        }

        return LongPrefix + path;
    }

    public static string ForceLongPath(string path)
    {
        if (path.StartsWith(LongPrefix, StringComparison.Ordinal))
        {
            return path;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return LongUncPrefix + path[2..];
        }

        return LongPrefix + path;
    }

    public static string StripLongPrefix(string path)
    {
        if (path.StartsWith(LongUncPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return @"\\" + path[LongUncPrefix.Length..];
        }

        if (path.StartsWith(LongPrefix, StringComparison.Ordinal))
        {
            return path[LongPrefix.Length..];
        }

        return path;
    }

    public static bool IsUnc(string path)
    {
        return path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(LongPrefix, StringComparison.Ordinal);
    }

    public static bool IsDriveRoot(string path)
    {
        var trimmed = path.TrimEnd('\\');
        return trimmed.Length == 2 && trimmed[1] == ':' && char.IsAsciiLetter(trimmed[0]);
    }

    public static string Normalize(string path)
    {
        var value = StripLongPrefix(path.Trim()).Replace('/', '\\');
        if (IsDriveRoot(value))
        {
            return char.ToUpperInvariant(value[0]) + @":\";
        }

        if (IsUnc(value))
        {
            var parts = value[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            return @"\\" + string.Join('\\', parts);
        }

        if (value.Length > 3)
        {
            value = value.TrimEnd('\\');
        }

        if (value.Length >= 2 && value[1] == ':')
        {
            value = char.ToUpperInvariant(value[0]) + value[1..];
        }

        return value;
    }

    public static string? GetParent(string path)
    {
        var normalized = Normalize(path);
        if (IsDriveRoot(normalized))
        {
            return null;
        }

        if (IsUnc(normalized))
        {
            var parts = normalized[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length <= 1)
            {
                return null;
            }

            return @"\\" + string.Join('\\', parts[..^1]);
        }

        var index = normalized.LastIndexOf('\\');
        if (index < 0)
        {
            return null;
        }

        var parent = normalized[..index];
        return parent.Length == 2 && parent[1] == ':' ? parent + "\\" : parent;
    }

    public static string GetName(string path)
    {
        var normalized = Normalize(path);
        if (IsDriveRoot(normalized))
        {
            return normalized;
        }

        var index = normalized.LastIndexOf('\\');
        return index < 0 ? normalized : normalized[(index + 1)..];
    }

    public static IReadOnlyList<string> GetSegments(string path)
    {
        var normalized = Normalize(path);
        var segments = new List<string>();
        if (IsUnc(normalized))
        {
            var parts = normalized[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            var current = @"\\";
            for (var i = 0; i < parts.Length; i++)
            {
                current = i == 0 ? current + parts[i] : current + "\\" + parts[i];
                segments.Add(current);
            }

            return segments;
        }

        var pieces = normalized.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (pieces.Length == 0)
        {
            return segments;
        }

        var accumulated = pieces[0] + "\\";
        segments.Add(accumulated);
        for (var i = 1; i < pieces.Length; i++)
        {
            accumulated = i == 1 ? accumulated + pieces[i] : accumulated + "\\" + pieces[i];
            segments.Add(accumulated);
        }

        return segments;
    }

    public static int RenameSelectionLength(string name, bool isFolder)
    {
        if (isFolder)
        {
            return name.Length;
        }

        var dot = name.LastIndexOf('.');
        return dot > 0 ? dot : name.Length;
    }

    public static bool IsSameOrChild(string parent, string path)
    {
        var normalizedParent = Normalize(parent).TrimEnd('\\');
        var normalizedPath = Normalize(path).TrimEnd('\\');
        if (!normalizedPath.StartsWith(normalizedParent, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return normalizedPath.Length == normalizedParent.Length || normalizedPath[normalizedParent.Length] == '\\';
    }

    public static bool HasInvalidNameCharacters(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..")
        {
            return true;
        }

        if (name.EndsWith(' ') || name.EndsWith('.'))
        {
            return true;
        }

        return name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0 || name.Any(char.IsControl);
    }

    public static string Combine(string directory, string name)
    {
        if (directory.EndsWith('\\'))
        {
            return directory + name;
        }

        return directory + "\\" + name;
    }
}
