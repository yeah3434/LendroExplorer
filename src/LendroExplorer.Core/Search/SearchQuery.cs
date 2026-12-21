namespace LendroExplorer.Core.Search;

public enum ComparisonOperator
{
    Equal,
    Greater,
    GreaterOrEqual,
    Less,
    LessOrEqual
}

public readonly record struct SizeConstraint(ComparisonOperator Operator, long Bytes)
{
    public bool IsSatisfiedBy(long size)
    {
        return Operator switch
        {
            ComparisonOperator.Greater => size > Bytes,
            ComparisonOperator.GreaterOrEqual => size >= Bytes,
            ComparisonOperator.Less => size < Bytes,
            ComparisonOperator.LessOrEqual => size <= Bytes,
            _ => size == Bytes
        };
    }
}

public readonly record struct DateRange(DateTime StartLocal, DateTime EndLocalExclusive)
{
    public bool Contains(DateTime localTime)
    {
        return localTime >= StartLocal && localTime < EndLocalExclusive;
    }
}

public sealed record SearchQuery
{
    public IReadOnlyList<string> Terms { get; init; } = [];

    public IReadOnlyList<string> ExcludedTerms { get; init; } = [];

    public IReadOnlyList<string> Wildcards { get; init; } = [];

    public IReadOnlyList<string> Extensions { get; init; } = [];

    public FileKind? Kind { get; init; }

    public IReadOnlyList<SizeConstraint> Sizes { get; init; } = [];

    public DateRange? Modified { get; init; }

    public string? InFolder { get; init; }

    public string? RegexPattern { get; init; }

    public bool HasNameCriteria => Terms.Count > 0 || Wildcards.Count > 0 || RegexPattern is not null;

    public bool IsEmpty =>
        Terms.Count == 0 &&
        ExcludedTerms.Count == 0 &&
        Wildcards.Count == 0 &&
        Extensions.Count == 0 &&
        Kind is null &&
        Sizes.Count == 0 &&
        Modified is null &&
        InFolder is null &&
        RegexPattern is null;

    public string? PrimaryTerm => Terms.Count == 0 ? null : Terms.MaxBy(term => term.Length);
}
