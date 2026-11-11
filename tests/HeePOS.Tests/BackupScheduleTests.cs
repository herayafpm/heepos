using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class BackupScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 11, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("15", 15)]
    [InlineData("1440", 1440)]
    public void Parses_supported_intervals(string text, int expected)
        => Assert.Equal(expected, BackupSchedule.ParseInterval(text));

    [Theory]
    [InlineData("14")]
    [InlineData("1441")]
    [InlineData("abc")]
    public void Rejects_invalid_intervals(string text)
        => Assert.Throws<InvalidOperationException>(() => BackupSchedule.ParseInterval(text));

    [Fact]
    public void Due_when_folder_changed()
    {
        var options = new Dictionary<string, string>
        {
            ["backup.folder"] = @"C:\Backup\New",
            ["backup.last_folder"] = @"C:\Backup\Old",
            ["backup.last_snapshot_utc"] = Now.ToString("O"),
            ["backup.interval_minutes"] = "60"
        };

        Assert.True(BackupSchedule.IsDue(options, Now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Not_due_before_interval_and_due_at_boundary()
    {
        var options = new Dictionary<string, string>
        {
            ["backup.folder"] = @"C:\Backup",
            ["backup.last_folder"] = @"C:\Backup",
            ["backup.last_snapshot_utc"] = Now.ToString("O"),
            ["backup.interval_minutes"] = "60"
        };

        Assert.False(BackupSchedule.IsDue(options, Now.AddMinutes(59), TimeZoneInfo.Utc));
        Assert.True(BackupSchedule.IsDue(options, Now.AddMinutes(60), TimeZoneInfo.Utc));
    }

    [Fact]
    public void Legacy_daily_date_keeps_daily_behavior()
    {
        var options = new Dictionary<string, string>
        {
            ["backup.folder"] = @"C:\Backup",
            ["backup.last_date"] = "2026-11-11",
            ["backup.interval_minutes"] = "1440"
        };

        Assert.False(BackupSchedule.IsDue(options, Now, TimeZoneInfo.Utc));
        Assert.True(BackupSchedule.IsDue(options, Now.AddDays(1), TimeZoneInfo.Utc));
    }
}
