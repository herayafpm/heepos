using System.IO;
using System.Text.Json;
using HeePOS.Data;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class BackupAutoDestinationTests
{
    [Fact]
    public void Backup_automatically_copies_to_destinations_and_reports_failures()
    {
        var settings = new SettingsRepository();
        var originalFolder = settings.BackupFolder;
        var originalDest = settings.Get(BackupDestinationsService.SettingKey);
        var originalAuto = settings.Get(BackupDestinationsService.AutoCopySettingKey);
        var originalStatus = settings.Get(BackupDestinationsService.StatusSettingKey);
        var temp = Path.Combine(Path.GetTempPath(), "heepos-autobackup-" + Guid.NewGuid().ToString("N"));
        var backupDir = Path.Combine(temp, "backup");
        var usb = Path.Combine(temp, "usb");
        var missing = Path.Combine(temp, "tidak-ada");
        Directory.CreateDirectory(backupDir);
        Directory.CreateDirectory(usb);
        try
        {
            settings.SetMany([
                ("backup.folder", backupDir),
                (BackupDestinationsService.AutoCopySettingKey, true),
                (BackupDestinationsService.SettingKey, JsonSerializer.Serialize(new[] { usb, missing, backupDir }))
            ], "uji salin otomatis");
            var result = new BackupService(settings).BackupNow();
            Assert.True(result.Success, result.Message);
            Assert.True(result.Performed);
            Assert.True(result.Warning, result.Message);
            Assert.Equal(3, result.Destinations.Count);
            var success = result.Destinations.Single(r => r.Folder == usb);
            Assert.True(success.Success, success.Message);
            Assert.False(result.Destinations.Single(r => r.Folder == missing).Success);
            Assert.False(result.Destinations.Single(r => r.Folder == backupDir).Success);
            Assert.Contains("Salin tujuan GAGAL", result.Message);

            var latest = OffsiteBackup.FindLatest(backupDir)!;
            Assert.Equal(UpdateService.ComputeSha256(latest),
                UpdateService.ComputeSha256(Path.Combine(usb, Path.GetFileName(latest))));
            var statuses = BackupDestinationsService.GetStatuses(settings);
            Assert.Equal(3, statuses.Count);
            Assert.True(statuses.Single(s => s.Folder == usb).Success);
            Assert.False(statuses.Single(s => s.Folder == missing).Success);
            Assert.Contains("GAGAL", BackupDestinationsService.StatusText(settings));
        }
        finally
        {
            settings.SetMany([
                ("backup.folder", originalFolder),
                (BackupDestinationsService.AutoCopySettingKey, originalAuto),
                (BackupDestinationsService.SettingKey, originalDest),
                (BackupDestinationsService.StatusSettingKey, originalStatus)
            ], "selesai uji salin otomatis");
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Auto_copy_can_be_disabled_and_manual_copy_still_works()
    {
        var settings = new SettingsRepository();
        var originalFolder = settings.BackupFolder;
        var originalDest = settings.Get(BackupDestinationsService.SettingKey);
        var originalAuto = settings.Get(BackupDestinationsService.AutoCopySettingKey);
        var originalStatus = settings.Get(BackupDestinationsService.StatusSettingKey);
        var temp = Path.Combine(Path.GetTempPath(), "heepos-autobackup-off-" + Guid.NewGuid().ToString("N"));
        var backupDir = Path.Combine(temp, "backup");
        var usb = Path.Combine(temp, "usb");
        Directory.CreateDirectory(backupDir);
        Directory.CreateDirectory(usb);
        try
        {
            settings.SetMany([
                ("backup.folder", backupDir),
                (BackupDestinationsService.AutoCopySettingKey, false),
                (BackupDestinationsService.SettingKey, JsonSerializer.Serialize(new[] { usb }))
            ], "uji salin otomatis nonaktif");
            var result = new BackupService(settings).BackupNow();
            Assert.True(result.Success, result.Message);
            Assert.Empty(result.Destinations);
            Assert.Empty(Directory.GetFiles(usb));

            var copied = BackupDestinationsService.CopyLatestToAll(settings);
            Assert.Single(copied);
            Assert.True(copied[0].Success, copied[0].Message);
            Assert.Single(Directory.GetFiles(usb));

            settings.Set(BackupDestinationsService.SettingKey, "[]");
            Assert.Empty(BackupDestinationsService.CopyLatestToAll(settings));
            Assert.Contains("Belum ada folder tujuan", BackupDestinationsService.StatusText(settings));
        }
        finally
        {
            settings.SetMany([
                ("backup.folder", originalFolder),
                (BackupDestinationsService.AutoCopySettingKey, originalAuto),
                (BackupDestinationsService.SettingKey, originalDest),
                (BackupDestinationsService.StatusSettingKey, originalStatus)
            ], "selesai uji salin otomatis nonaktif");
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }
}
