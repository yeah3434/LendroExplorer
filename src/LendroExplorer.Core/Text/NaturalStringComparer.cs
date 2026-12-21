using System.Globalization;

namespace LendroExplorer.Core.Text;

public sealed class NaturalStringComparer : IComparer<string>
{
    private readonly CompareInfo _compareInfo;

    public NaturalStringComparer(CultureInfo culture)
    {
        _compareInfo = culture.CompareInfo;
    }

    public static NaturalStringComparer Current => new(CultureInfo.CurrentCulture);

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        return Compare(x.AsSpan(), y.AsSpan());
    }

    public int Compare(ReadOnlySpan<char> x, ReadOnlySpan<char> y)
    {
        while (!x.IsEmpty && !y.IsEmpty)
        {
            var xDigit = char.IsAsciiDigit(x[0]);
            var yDigit = char.IsAsciiDigit(y[0]);

            if (xDigit != yDigit)
            {
                return xDigit ? -1 : 1;
            }

            var xRun = TakeRun(ref x, xDigit);
            var yRun = TakeRun(ref y, yDigit);
            var result = xDigit
                ? CompareDigitRuns(xRun, yRun)
                : _compareInfo.Compare(xRun, yRun, CompareOptions.IgnoreCase);

            if (result != 0)
            {
                return result;
            }
        }

        return x.Length.CompareTo(y.Length);
    }

    private static ReadOnlySpan<char> TakeRun(ref ReadOnlySpan<char> text, bool digits)
    {
        var length = 1;
        while (length < text.Length && char.IsAsciiDigit(text[length]) == digits)
        {
            length++;
        }

        var run = text[..length];
        text = text[length..];
        return run;
    }

    private static int CompareDigitRuns(ReadOnlySpan<char> x, ReadOnlySpan<char> y)
    {
        var xTrimmed = x.TrimStart('0');
        var yTrimmed = y.TrimStart('0');

        if (xTrimmed.Length != yTrimmed.Length)
        {
            return xTrimmed.Length.CompareTo(yTrimmed.Length);
        }

        var ordinal = xTrimmed.SequenceCompareTo(yTrimmed);
        if (ordinal != 0)
        {
            return Math.Sign(ordinal);
        }

        return x.Length.CompareTo(y.Length);
    }
}
