using System.Globalization;

namespace LendroExplorer.Core.Formatting;

public static class ByteSizeFormatter
{
    private static readonly string[] Units = ["KB", "MB", "GB", "TB", "PB", "EB"];

    public static string Format(long bytes, CultureInfo culture)
    {
        if (bytes < 0)
        {
            bytes = 0;
        }

        if (bytes < 1024)
        {
            return string.Create(culture, $"{bytes} bytes");
        }

        var value = bytes / 1024d;
        var unit = 0;
        while (value >= 1000 && unit < Units.Length - 1)
        {
            value /= 1024d;
            unit++;
        }

        return TruncateToSignificant(value).ToString(value >= 100 ? "0" : value >= 10 ? "0.#" : "0.##", culture) + " " + Units[unit];
    }

    public static string FormatKilobytes(long bytes, CultureInfo culture)
    {
        var kilobytes = (long)Math.Ceiling(Math.Max(0, bytes) / 1024d);
        return kilobytes.ToString("N0", culture) + " KB";
    }

    private static double TruncateToSignificant(double value)
    {
        if (value >= 100)
        {
            return Math.Floor(value);
        }

        if (value >= 10)
        {
            return Math.Floor(value * 10) / 10;
        }

        return Math.Floor(value * 100) / 100;
    }
}
