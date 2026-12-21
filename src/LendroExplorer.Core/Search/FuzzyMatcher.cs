using LendroExplorer.Core.Text;

namespace LendroExplorer.Core.Search;

public readonly record struct TextRange(int Start, int Length)
{
    public int End => Start + Length;
}

public sealed record FuzzyMatch(int Score, IReadOnlyList<TextRange> Ranges);

public static class FuzzyMatcher
{
    private const int ContiguousBonus = 100;
    private const int BoundaryBonus = 30;
    private const int ConsecutiveBonus = 15;
    private const int GapPenalty = 2;

    public static FuzzyMatch? Match(string text, string pattern)
    {
        var tokens = pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return new FuzzyMatch(0, []);
        }

        var folded = TextFolding.Fold(text);
        var ranges = new List<TextRange>();
        var score = 0;

        foreach (var token in tokens)
        {
            var match = MatchToken(text, folded, TextFolding.Fold(token));
            if (match is null)
            {
                return null;
            }

            score += match.Score;
            ranges.AddRange(match.Ranges);
        }

        return new FuzzyMatch(score, Merge(ranges));
    }

    private static FuzzyMatch? MatchToken(string original, string folded, string token)
    {
        var index = folded.IndexOf(token, StringComparison.Ordinal);
        if (index >= 0)
        {
            var bonus = NameRanker.IsWordBoundary(original, index) ? BoundaryBonus : 0;
            var prefixBonus = index == 0 ? ContiguousBonus : 0;
            return new FuzzyMatch(ContiguousBonus + bonus + prefixBonus + token.Length, [new TextRange(index, token.Length)]);
        }

        return MatchSubsequence(original, folded, token);
    }

    private static FuzzyMatch? MatchSubsequence(string original, string folded, string token)
    {
        var positions = new int[token.Length];
        var textIndex = 0;

        for (var i = 0; i < token.Length; i++)
        {
            var found = -1;
            var boundaryCandidate = -1;
            for (var j = textIndex; j < folded.Length; j++)
            {
                if (folded[j] != token[i])
                {
                    continue;
                }

                if (found < 0)
                {
                    found = j;
                }

                if (i > 0 && j == positions[i - 1] + 1)
                {
                    boundaryCandidate = j;
                    break;
                }

                if (NameRanker.IsWordBoundary(original, j))
                {
                    boundaryCandidate = j;
                    break;
                }
            }

            var chosen = boundaryCandidate >= 0 ? boundaryCandidate : found;
            if (chosen < 0)
            {
                return null;
            }

            positions[i] = chosen;
            textIndex = chosen + 1;
        }

        var score = 0;
        var ranges = new List<TextRange>();
        var runStart = positions[0];
        var runLength = 1;

        for (var i = 0; i < positions.Length; i++)
        {
            if (NameRanker.IsWordBoundary(original, positions[i]))
            {
                score += BoundaryBonus;
            }

            if (i == 0)
            {
                continue;
            }

            var gap = positions[i] - positions[i - 1] - 1;
            if (gap == 0)
            {
                score += ConsecutiveBonus;
                runLength++;
            }
            else
            {
                score -= gap * GapPenalty;
                ranges.Add(new TextRange(runStart, runLength));
                runStart = positions[i];
                runLength = 1;
            }
        }

        ranges.Add(new TextRange(runStart, runLength));
        return new FuzzyMatch(score + token.Length, ranges);
    }

    private static List<TextRange> Merge(List<TextRange> ranges)
    {
        if (ranges.Count < 2)
        {
            return ranges;
        }

        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        var merged = new List<TextRange> { ranges[0] };
        for (var i = 1; i < ranges.Count; i++)
        {
            var last = merged[^1];
            var current = ranges[i];
            if (current.Start <= last.End)
            {
                merged[^1] = new TextRange(last.Start, Math.Max(last.End, current.End) - last.Start);
            }
            else
            {
                merged.Add(current);
            }
        }

        return merged;
    }
}
