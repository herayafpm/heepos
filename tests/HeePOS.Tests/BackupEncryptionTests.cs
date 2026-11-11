using System;
using System.IO;
using HeePOS.Data;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class BackupEncryptionTests
{
    [Fact]
    public void New_backup_is_encrypted_and_restorable()
    {
        var settings = new SettingsRepository();
        var folder = Path.Combine(TestBootstrap.DataDirectory, "encrypted-backup-" + Guid.NewGuid().ToString("N"));
        settings.SetMany([
            ("backup.folder", folder),
            ("backup.quota_gb", 1),
            ("backup.retention_enabled", false),
            ("backup.encrypt", true),
            ("backup.last_date", "")
        ]);

        var result = new BackupService(settings).BackupNow();
        Assert.True(result.Success, result.Message);

        var file = Assert.Single(Directory.GetFiles(folder, "pos-*.db"));
        Assert.True(BackupCrypto.IsEncrypted(file));
        var validation = new RestoreService().Validate(file);
        Assert.True(validation.IsValid, validation.Message);

        var explicitKey = Path.Combine(TestBootstrap.DataDirectory, "explicit-" + Guid.NewGuid().ToString("N") + ".key");
        File.Copy(BackupCrypto.KeyPath, explicitKey, true);
        try
        {
            Assert.True(BackupCrypto.IsValidKeyFile(explicitKey));
            Assert.True(new RestoreService().Validate(file, explicitKey).IsValid);
        }
        finally
        {
            File.Delete(explicitKey);
        }
    }

    [Fact]
    public void Encryption_can_be_disabled_for_legacy_compatibility()
    {
        var settings = new SettingsRepository();
        var folder = Path.Combine(TestBootstrap.DataDirectory, "plain-backup-" + Guid.NewGuid().ToString("N"));
        settings.SetMany([
            ("backup.folder", folder),
            ("backup.quota_gb", 1),
            ("backup.retention_enabled", false),
            ("backup.encrypt", false),
            ("backup.last_date", "")
        ]);

        var result = new BackupService(settings).BackupNow();
        Assert.True(result.Success, result.Message);

        var file = Assert.Single(Directory.GetFiles(folder, "pos-*.db"));
        Assert.False(BackupCrypto.IsEncrypted(file));
        Assert.True(new RestoreService().Validate(file).IsValid);
    }
}
