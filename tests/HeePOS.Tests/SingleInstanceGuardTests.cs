using System;
using System.Threading;
using HeePOS.Infrastructure;
using Xunit;

namespace HeePOS.Tests;

public sealed class SingleInstanceGuardTests
{
    [Fact]
    public void Second_owner_from_another_thread_is_rejected()
    {
        var name = @"Local\HeePOS.Tests." + Guid.NewGuid().ToString("N");
        using var guard = SingleInstanceGuard.TryAcquire(name);
        Assert.NotNull(guard);

        SingleInstanceGuard? second = null;
        var thread = new Thread(() => second = SingleInstanceGuard.TryAcquire(name));
        thread.Start();
        thread.Join();

        Assert.Null(second);
    }

    [Fact]
    public void Mutex_is_reusable_after_dispose()
    {
        var name = @"Local\HeePOS.Tests." + Guid.NewGuid().ToString("N");
        var first = SingleInstanceGuard.TryAcquire(name);
        Assert.NotNull(first);
        first!.Dispose();

        using var second = SingleInstanceGuard.TryAcquire(name);
        Assert.NotNull(second);
    }

    [Fact]
    public void Mutex_name_is_stable_per_data_directory()
    {
        var first = SingleInstanceGuard.NameForDataDirectory(@"C:\Data\HeePOS");
        var same = SingleInstanceGuard.NameForDataDirectory(@"C:\Data\HeePOS\");
        var other = SingleInstanceGuard.NameForDataDirectory(@"C:\Data\HeePOS-QA");

        Assert.StartsWith(@"Local\HeePOS.SingleInstance.", first);
        Assert.Equal(first, same);
        Assert.NotEqual(first, other);
    }

    [Fact]
    public void Data_directory_cannot_be_empty()
        => Assert.Throws<ArgumentException>(() => SingleInstanceGuard.NameForDataDirectory(" "));
}
