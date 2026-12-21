using System.Globalization;
using LendroExplorer.Core.Formatting;

namespace LendroExplorer.Core.Tests;

public sealed class ByteSizeFormatterTests
{
    [Theory]
    [InlineData(0L, "0 bytes")]
    [InlineData(-10L, "0 bytes")]
    [InlineData(500L, "500 bytes")]
    [InlineData(1024L, "1 KB")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(1024L * 1000, "0.97 MB")]
    [InlineData(1024L * 1024, "1 MB")]
    [InlineData(1024L * 1024 * 1024, "1 GB")]
    [InlineData(25L * 1024 * 1024 * 1024 + 400L * 1024 * 1024, "25.3 GB")]
    public void FormatsLikeExplorer(long bytes, string expected)
    {
        Assert.Equal(expected, ByteSizeFormatter.Format(bytes, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void UsesCultureDecimalSeparator()
    {
        Assert.Equal("1,5 KB", ByteSizeFormatter.Format(1536, CultureInfo.GetCultureInfo("es-ES")));
    }

    [Theory]
    [InlineData(0L, "0 KB")]
    [InlineData(1L, "1 KB")]
    [InlineData(1025L, "2 KB")]
    [InlineData(2048L * 1000, "2,000 KB")]
    public void FormatsKilobytesRoundingUp(long bytes, string expected)
    {
        Assert.Equal(expected, ByteSizeFormatter.FormatKilobytes(bytes, CultureInfo.InvariantCulture));
    }
}
