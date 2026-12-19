using System;
using System.IO;
using HeePOS.Data;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class OffsiteBackupTests
{
    [Fact]
    public void Copies_newest_backup_verifies_and_controls_reminder()
    {
        var settings = new SettingsRepository();
        var root = Path.Combine(Path.GetTempPath(), "heepos-offsite-" + Guid.NewGuid().ToString("N"));
        var backups = Path.Combine(root, "backups");
        var usb = Path.Combine(root, "usb");
        Directory.CreateDirectory(backups); Directory.CreateDirectory(usb);
        var originalFolder = settings.BackupFolder;
        try
        {
            File.WriteAllText(Path.Combine(backups, "pos-20260101-010101.db"), "old");
            var newest = Path.Combine(backups, "pos-20260102-010101.db");
            File.WriteAllText(newest, "newest");
            File.SetLastWriteTimeUtc(newest, DateTime.UtcNow);
            File.SetLastWriteTimeUtc(Path.Combine(backups, "pos-20260101-010101.db"), DateTime.UtcNow.AddDays(-1));
            settings.SetMany([("backup.folder", backups), (OffsiteBackup.DaysSetting, 7),
                (OffsiteBackup.LastSetting, ""), (OffsiteBackup.SnoozeSetting, "")]);

            Assert.True(OffsiteBackup.IsDue(settings, DateTime.Now));
            OffsiteBackup.Snooze(settings, DateTime.Now);
            Assert.False(OffsiteBackup.IsDue(settings, DateTime.Now));
            settings.Set(OffsiteBackup.SnoozeSetting, "");

            Assert.Throws<InvalidOperationException>(() => OffsiteBackup.CopyLatest(settings, backups));
            var result = OffsiteBackup.CopyLatest(settings, usb);
            Assert.Equal("newest", File.ReadAllText(result.TargetFile));
            Assert.False(File.Exists(result.TargetFile + ".tmp"));
            Assert.NotNull(OffsiteBackup.LastCopy(settings));
            Assert.False(OffsiteBackup.IsDue(settings, DateTime.Now));
            Assert.True(OffsiteBackup.IsDue(settings, DateTime.Now.AddDays(8)));

            settings.Set(OffsiteBackup.DaysSetting, 0);
            Assert.False(OffsiteBackup.IsDue(settings, DateTime.Now.AddDays(30)));
        }
        finally
        {
            settings.SetMany([("backup.folder", originalFolder), (OffsiteBackup.DaysSetting, 7),
                (OffsiteBackup.LastSetting, ""), (OffsiteBackup.SnoozeSetting, "")]);
            Directory.Delete(root, true);
        }
    }
}
