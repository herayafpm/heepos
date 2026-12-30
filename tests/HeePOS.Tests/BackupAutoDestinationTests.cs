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
    public void Stale_partial_files_are_cleaned_and_do_not_block_backup()
    {
        var settings = new SettingsRepository();
        var originalFolder = settings.BackupFolder;
        var originalRetention = settings.Get("backup.retention_enabled");
        var temp = Path.Combine(Path.GetTempPath(), "heepos-partial-cleanup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var partial = Path.Combine(temp, "pos-20200101-010101.db.partial-lama");
        var staging = Path.Combine(TestBootstrap.DataDirectory, "backup-staging-lama-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            File.WriteAllBytes(partial, new byte[128]);
            File.WriteAllBytes(staging, new byte[128]);
            settings.SetMany([("backup.folder", temp), ("backup.retention_enabled", false)], "uji pembersihan partial");
            var result = new BackupService(settings).BackupNow();
            Assert.True(result.Success, result.Message);
            Assert.False(File.Exists(partial));
            Assert.False(File.Exists(staging));
            Assert.Single(Directory.GetFiles(temp, "pos-*.db"), f => !f.Contains(".partial-"));
        }
        finally
        {
            settings.SetMany([("backup.folder", originalFolder), ("backup.retention_enabled", originalRetention)], "selesai uji pembersihan partial");
            try { Directory.Delete(temp, true); } catch (IOException) { }
            try { if (File.Exists(staging)) File.Delete(staging); } catch { }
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
