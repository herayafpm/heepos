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

        var decrypted = Path.Combine(TestBootstrap.DataDirectory, "decrypted-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            BackupCrypto.DecryptToFile(file, decrypted);
            Assert.False(Db.IsPlaintextSqliteFile(decrypted));
            using var inner = Db.OpenFile(decrypted, readWrite: false);
            using var cmd = inner.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM products";
            _ = cmd.ExecuteScalar();
        }
        finally
        {
            if (File.Exists(decrypted)) File.Delete(decrypted);
        }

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
    public void Reencrypts_plaintext_backups_and_is_idempotent()
    {
        var settings = new SettingsRepository();
        var folder = Path.Combine(TestBootstrap.DataDirectory, "legacy-" + Guid.NewGuid().ToString("N"));
        settings.SetMany([
            ("backup.folder", folder),
            ("backup.quota_gb", 1),
            ("backup.retention_enabled", false),
            ("backup.encrypt", false),
            ("backup.last_date", "")
        ]);
        var service = new BackupService(settings);
        Assert.True(service.BackupNow().Success);
        var file = Assert.Single(Directory.GetFiles(folder, "pos-*.db"));
        Assert.False(BackupCrypto.IsEncrypted(file));
        Assert.Equal(1, service.CountLegacyPlaintextBackups());

        var first = service.EncryptLegacyBackups();
        Assert.Equal(1, first.Encrypted);
        Assert.Equal(0, first.Failed);
        Assert.True(BackupCrypto.IsEncrypted(file));
        Assert.True(new RestoreService().Validate(file).IsValid);
        Assert.Equal(0, service.CountLegacyPlaintextBackups());

        var second = service.EncryptLegacyBackups();
        Assert.Equal(0, second.Encrypted);
        Assert.Equal(1, second.Skipped);
    }

    [Fact]
    public void Backup_automatically_encrypts_previous_plaintext_backups()
    {
        var settings = new SettingsRepository();
        var folder = Path.Combine(TestBootstrap.DataDirectory, "auto-legacy-" + Guid.NewGuid().ToString("N"));
        settings.SetMany([
            ("backup.folder", folder),
            ("backup.quota_gb", 1),
            ("backup.retention_enabled", false),
            ("backup.encrypt", false),
            ("backup.auto_encrypt_legacy", true),
            ("backup.last_date", "")
        ]);
        var service = new BackupService(settings);
        Assert.True(service.BackupNow().Success);
        var legacy = Assert.Single(Directory.GetFiles(folder, "pos-*.db"));
        Assert.False(BackupCrypto.IsEncrypted(legacy));

        settings.Set("backup.encrypt", true);
        var second = service.BackupNow();
        Assert.True(second.Success, second.Message);
        Assert.True(BackupCrypto.IsEncrypted(legacy));
        Assert.Contains("otomatis dienkripsi", second.Message);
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
