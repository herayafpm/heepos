using System;
using System.Collections.Generic;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class LoyaltyRulesTests
{
    [Fact]
    public void Defaults_earn_one_point_per_ten_thousand_and_redeem_at_one_hundred()
    {
        var rules = LoyaltyRules.From(new Dictionary<string, string>());
        Assert.Equal(new LoyaltyRules(10_000, 100), rules);
        Assert.Equal(2, rules.Earn(25_000));
        Assert.Equal(0, rules.Earn(9_999));
        Assert.Equal(0, rules.Earn(-5_000));
        Assert.Equal(700, rules.Discount(7));
    }

    [Fact]
    public void Custom_values_are_read_from_settings()
    {
        var rules = LoyaltyRules.From(new Dictionary<string, string>
        {
            ["member.earn_every"] = "5000",
            ["member.redeem_value"] = "250"
        });
        Assert.Equal(5, rules.Earn(25_000));
        Assert.Equal(2_500, rules.Discount(10));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("1000000001")]
    public void Invalid_values_are_rejected(string value)
    {
        Assert.Throws<InvalidOperationException>(() =>
            LoyaltyRules.From(new Dictionary<string, string> { ["member.earn_every"] = value }));
        Assert.Throws<InvalidOperationException>(() =>
            LoyaltyRules.From(new Dictionary<string, string> { ["member.redeem_value"] = value }));
    }

    [Fact]
    public void Discount_overflow_is_not_silently_wrapped()
        => Assert.Throws<OverflowException>(() => new LoyaltyRules().Discount(long.MaxValue));
}
