using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class MoneyTests
{
    [Theory]
    [InlineData("1.500", 1_500)]
    [InlineData("Rp 100.000", 100_000)]
    [InlineData("2.500,00", 2_500)]
    [InlineData("0", 0)]
    public void Parses_rupiah_input(string text, long expected)
    {
        Assert.True(Money.TryParse(text, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("1,5")]
    [InlineData("-100")]
    [InlineData("")]
    [InlineData("1.50")]
    public void Rejects_invalid_rupiah_input(string text)
        => Assert.False(Money.TryParse(text, out _));

    [Fact]
    public void Round_uses_away_from_zero_midpoint()
    {
        Assert.Equal(2, Money.Round(1.5m));
        Assert.Equal(-2, Money.Round(-1.5m));
        Assert.Equal(1, Money.Round(1.49m));
    }
}
