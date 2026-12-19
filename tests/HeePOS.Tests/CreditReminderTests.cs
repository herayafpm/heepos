using System;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class CreditReminderTests
{
    [Theory]
    [InlineData("0812-3456-7890", "6281234567890")]
    [InlineData("+62 812 3456 7890", "6281234567890")]
    [InlineData("81234567890", "6281234567890")]
    public void Phone_is_normalized_to_international_digits(string input, string expected)
        => Assert.Equal(expected, CreditReminder.NormalizePhone(input));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("12345")]
    [InlineData("0812")]
    public void Unusable_phone_numbers_give_no_link(string? input)
    {
        Assert.Null(CreditReminder.NormalizePhone(input));
        Assert.Null(CreditReminder.BuildLink(input, "x"));
    }

    [Fact]
    public void Link_contains_escaped_message_with_name_and_amount()
    {
        var message = CreditReminder.BuildMessage("Toko Maju", "Budi", 25_000);
        var link = CreditReminder.BuildLink("08123456789", message)!;
        Assert.StartsWith("https://wa.me/628123456789?text=", link);
        Assert.Contains("Budi", message);
        Assert.Contains("Toko Maju", message);
        Assert.DoesNotContain(" ", link);
        Assert.Equal(message, Uri.UnescapeDataString(link[(link.IndexOf("text=") + 5)..]));
    }
}
