namespace LendroExplorer.Core.Search;

public enum MatchTier
{
    None = 0,
    Substring = 1,
    WordBoundary = 2,
    Prefix = 3,
    Exact = 4
}

public static class NameRanker
{
    private const double TierWeight = 1000;
    private const double FolderBoost = 120;
    private const double RecencyBoost = 200;
    private const double RecencyHalfLifeDays = 30;

    public static MatchTier Classify(string name, string term)
    {
        if (term.Length == 0)
        {
            return MatchTier.Substring;
        }

        if (name.Equals(term, StringComparison.OrdinalIgnoreCase) || StemEquals(name, term))
        {
            return MatchTier.Exact;
        }

        if (name.StartsWith(term, StringComparison.OrdinalIgnoreCase))
        {
            return MatchTier.Prefix;
        }

        var index = name.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return MatchTier.None;
        }

        while (index >= 0)
        {
            if (IsWordBoundary(name, index))
            {
                return MatchTier.WordBoundary;
            }

            index = index + 1 < name.Length ? name.IndexOf(term, index + 1, StringComparison.OrdinalIgnoreCase) : -1;
        }

        return MatchTier.Substring;
    }

    public static MatchTier Classify(string name, IReadOnlyList<string> terms)
    {
        if (terms.Count == 0)
        {
            return MatchTier.Substring;
        }

        var tier = MatchTier.Exact;
        foreach (var term in terms)
        {
            var current = Classify(name, term);
            if (current == MatchTier.None)
            {
                return MatchTier.None;
            }

            if (current < tier)
            {
                tier = current;
            }
        }

        return tier;
    }

    public static double Score(MatchTier tier, bool isFolder, DateTime modifiedUtc, DateTime nowUtc, int nameLength)
    {
        var score = (int)tier * TierWeight;
        if (isFolder)
        {
            score += FolderBoost;
        }

        var ageDays = Math.Max(0, (nowUtc - modifiedUtc).TotalDays);
        score += RecencyBoost * Math.Pow(0.5, ageDays / RecencyHalfLifeDays);
        score -= Math.Min(nameLength, 200) * 0.5;
        return score;
    }

    public static bool IsWordBoundary(string text, int index)
    {
        if (index <= 0)
        {
            return true;
        }

        var previous = text[index - 1];
        var current = text[index];
        if (!char.IsLetterOrDigit(previous))
        {
            return true;
        }

        if (char.IsLower(previous) && char.IsUpper(current))
        {
            return true;
        }

        return char.IsDigit(previous) != char.IsDigit(current);
    }

    private static bool StemEquals(string name, string term)
    {
        var dot = name.LastIndexOf('.');
        return dot > 0 && dot == term.Length && name.AsSpan(0, dot).Equals(term, StringComparison.OrdinalIgnoreCase);
    }
}
