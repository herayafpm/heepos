using System;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class IdleLockPolicyTests
{
    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(15, 15)]
    [InlineData(480, 480)]
    [InlineData(481, 0)]
    public void Normalize_accepts_zero_to_maximum_and_disables_out_of_range(long input, int expected)
        => Assert.Equal(expected, IdleLockPolicy.Normalize(input));

    [Theory]
    [InlineData("0", true, 0)]
    [InlineData(" 15 ", true, 15)]
    [InlineData("480", true, 480)]
    [InlineData("481", false, 0)]
    [InlineData("-1", false, 0)]
    [InlineData("abc", false, 0)]
    [InlineData("", false, 0)]
    public void TryParse_accepts_only_whole_minutes_in_range(string text, bool valid, int expected)
    {
        Assert.Equal(valid, IdleLockPolicy.TryParse(text, out var minutes));
        if (valid) Assert.Equal(expected, minutes);
    }

    [Fact]
    public void Timeout_zero_disables_lock()
    {
        Assert.Equal(TimeSpan.Zero, IdleLockPolicy.Timeout(0));
        Assert.Equal(TimeSpan.FromMinutes(15), IdleLockPolicy.Timeout(15));
        Assert.Equal(TimeSpan.Zero, IdleLockPolicy.Timeout(999));
    }

    [Fact]
    public void ShouldLock_only_after_timeout_has_elapsed()
    {
        var now = new DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);
        var timeout = TimeSpan.FromMinutes(10);

        Assert.False(IdleLockPolicy.ShouldLock(now.AddMinutes(-9).AddSeconds(-59), now, timeout));
        Assert.True(IdleLockPolicy.ShouldLock(now.AddMinutes(-10), now, timeout));
        Assert.True(IdleLockPolicy.ShouldLock(now.AddMinutes(-11), now, timeout));
        Assert.False(IdleLockPolicy.ShouldLock(now.AddMinutes(-30), now, TimeSpan.Zero));
        Assert.False(IdleLockPolicy.ShouldLock(now.AddMinutes(1), now, timeout));
    }
}
