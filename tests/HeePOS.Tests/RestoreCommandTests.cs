using System;
using System.IO;
using HeePOS.Data;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class RestoreCommandTests
{
    [Fact]
    public void Validate_accepts_an_explicit_key_and_rejects_relative_paths()
    {
        var settings = new SettingsRepository();
        var folder = Path.Combine(TestBootstrap.DataDirectory, "command-" + Guid.NewGuid().ToString("N"));
        settings.SetMany([
            ("backup.folder", folder),
            ("backup.quota_gb", 1),
            ("backup.retention_enabled", false),
            ("backup.encrypt", true),
            ("backup.last_date", "")
        ]);

        var result = new BackupService(settings).BackupNow();
        Assert.True(result.Success, result.Message);
        var backup = Assert.Single(Directory.GetFiles(folder, "pos-*.db"));
        Assert.True(BackupCrypto.IsEncrypted(backup));

        var key = Path.Combine(TestBootstrap.DataDirectory, "command-" + Guid.NewGuid().ToString("N") + ".key");
        var reportDir = Path.Combine(Path.GetTempPath(), "heepos-restore-report-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportDir);
        var report = Path.Combine(reportDir, "report.txt");
        File.Copy(BackupCrypto.KeyPath, key, true);
        try
        {
            var exitCode = RestoreCommand.Run([
                "validate", backup, TestBootstrap.DataDirectory, report, key
            ]);
            Assert.Equal(0, exitCode);
            Assert.Contains("valid", File.ReadAllText(report), StringComparison.OrdinalIgnoreCase);

            Assert.Equal(2, RestoreCommand.Run([
                "validate", backup, TestBootstrap.DataDirectory, report, "relative.key"
            ]));

            // Laporan tidak boleh menimpa kunci, backup, atau file di folder data.
            Assert.Equal(2, RestoreCommand.Run(["validate", backup, TestBootstrap.DataDirectory, key, key]));
            Assert.Equal(2, RestoreCommand.Run(["validate", backup, TestBootstrap.DataDirectory, backup]));
            Assert.Equal(2, RestoreCommand.Run([
                "validate", backup, TestBootstrap.DataDirectory,
                Path.Combine(TestBootstrap.DataDirectory, "laporan.txt"), key
            ]));
            Assert.True(BackupCrypto.IsValidKeyFile(key));
            Assert.True(File.Exists(backup));

            // Database aktif tidak boleh dipakai sebagai sumber restore.
            var activeSource = new RestoreService().Restore(AppPaths.DatabasePath);
            Assert.False(activeSource.Success);
            Assert.Contains("database aktif", activeSource.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (File.Exists(key)) File.Delete(key);
            if (Directory.Exists(reportDir)) Directory.Delete(reportDir, true);
        }
    }

    [Fact]
    public void Validate_with_encrypted_key_accepts_password_file_and_rejects_wrong_or_missing_password()
    {
        var settings = new SettingsRepository();
        var folder = Path.Combine(TestBootstrap.DataDirectory, "enckey-" + Guid.NewGuid().ToString("N"));
        settings.SetMany([
            ("backup.folder", folder), ("backup.quota_gb", 1),
            ("backup.retention_enabled", false), ("backup.encrypt", true), ("backup.last_date", "")
        ]);
        Assert.True(new BackupService(settings).BackupNow().Success);
        var backup = Assert.Single(Directory.GetFiles(folder, "pos-*.db"));
        var encryptedKey = Path.Combine(TestBootstrap.DataDirectory, "enc-" + Guid.NewGuid().ToString("N") + ".key");
        var passwordFile = Path.Combine(Path.GetTempPath(), "heepos-pwd-" + Guid.NewGuid().ToString("N") + ".txt");
        var wrongFile = Path.Combine(Path.GetTempPath(), "heepos-pwdwrong-" + Guid.NewGuid().ToString("N") + ".txt");
        var emptyFile = Path.Combine(Path.GetTempPath(), "heepos-pwdempty-" + Guid.NewGuid().ToString("N") + ".txt");
        var corruptKey = Path.Combine(Path.GetTempPath(), "heepos-corrupt-" + Guid.NewGuid().ToString("N") + ".key");
        var truncatedKey = Path.Combine(Path.GetTempPath(), "heepos-trunc-" + Guid.NewGuid().ToString("N") + ".key");
        var reportDir = Path.Combine(Path.GetTempPath(), "heepos-report-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportDir);
        var report = Path.Combine(reportDir, "report.txt");
        string? temporaryKey = null;
        try
        {
            BackupKeyExport.ExportEncrypted(encryptedKey, "sandi-uji-123", settings);
            File.WriteAllText(passwordFile, "sandi-uji-123");
            File.WriteAllText(wrongFile, "sandi-salah-123");
            File.WriteAllText(emptyFile, "\r\n");
            var encryptedBytes = File.ReadAllBytes(encryptedKey);
            var corruptedBytes = encryptedBytes.ToArray();
            corruptedBytes[^1] ^= 0xFF;
            File.WriteAllBytes(corruptKey, corruptedBytes);
            File.WriteAllBytes(truncatedKey, encryptedBytes[..^1]);
            Assert.True(BackupKeyEncryption.IsEncryptedKeyFile(corruptKey));
            Assert.True(BackupKeyEncryption.IsEncryptedKeyFile(truncatedKey));
            Assert.Equal(0, RestoreCommand.Run([
                "validate", backup, TestBootstrap.DataDirectory, report, encryptedKey, passwordFile
            ]));
            Assert.Contains("valid", File.ReadAllText(report), StringComparison.OrdinalIgnoreCase);

            Assert.Equal(1, RestoreCommand.Run([
                "validate", backup, TestBootstrap.DataDirectory, report, encryptedKey, wrongFile
            ]));
            Assert.Contains("Kata sandi", File.ReadAllText(report), StringComparison.OrdinalIgnoreCase);

            Assert.Equal(1, RestoreCommand.Run([
                "validate", backup, TestBootstrap.DataDirectory, report, encryptedKey
            ]));
            Assert.Contains("kata sandi", File.ReadAllText(report), StringComparison.OrdinalIgnoreCase);

            Assert.Equal(1, RestoreCommand.Run([
                "validate", backup, TestBootstrap.DataDirectory, report, encryptedKey, emptyFile
            ]));
            Assert.Contains("kosong", File.ReadAllText(report), StringComparison.OrdinalIgnoreCase);

            Assert.Equal(1, RestoreCommand.Run([
                "validate", backup, TestBootstrap.DataDirectory, report, corruptKey, passwordFile
            ]));
            Assert.Contains("salah atau file rusak", File.ReadAllText(report), StringComparison.OrdinalIgnoreCase);

            Assert.Equal(1, RestoreCommand.Run([
                "validate", backup, TestBootstrap.DataDirectory, report, truncatedKey, passwordFile
            ]));
            Assert.Contains("tidak valid atau rusak", File.ReadAllText(report), StringComparison.OrdinalIgnoreCase);

            Assert.Throws<InvalidOperationException>(() => BackupKeyEncryption.DecryptKeyFile(encryptedKey, ""));
            Assert.Throws<InvalidOperationException>(() => BackupKeyEncryption.DecryptKeyFile(
                Path.Combine(reportDir, "tidak-ada.key"), "sandi-uji-123"));

            temporaryKey = BackupKeyEncryption.DecryptToTemporaryFile(encryptedKey, "sandi-uji-123");
            Assert.Equal(0, RestoreCommand.Run([
                "validate", backup, TestBootstrap.DataDirectory, report, temporaryKey
            ]));
            // Path laporan tidak boleh menimpa file kata sandi atau kunci.
            Assert.Equal(2, RestoreCommand.Run([
                "validate", backup, TestBootstrap.DataDirectory, passwordFile, encryptedKey, passwordFile
            ]));
        }
        finally
        {
            if (File.Exists(encryptedKey)) File.Delete(encryptedKey);
            if (File.Exists(passwordFile)) File.Delete(passwordFile);
            if (File.Exists(wrongFile)) File.Delete(wrongFile);
            if (File.Exists(emptyFile)) File.Delete(emptyFile);
            if (File.Exists(corruptKey)) File.Delete(corruptKey);
            if (File.Exists(truncatedKey)) File.Delete(truncatedKey);
            if (temporaryKey is not null && File.Exists(temporaryKey)) File.Delete(temporaryKey);
            if (Directory.Exists(reportDir)) Directory.Delete(reportDir, true);
        }
    }

    [Fact]
    public void Validate_without_the_key_reports_a_key_error()
    {
        var settings = new SettingsRepository();
        var folder = Path.Combine(TestBootstrap.DataDirectory, "nokey-" + Guid.NewGuid().ToString("N"));
        settings.SetMany([
            ("backup.folder", folder),
            ("backup.quota_gb", 1),
            ("backup.retention_enabled", false),
            ("backup.encrypt", true),
            ("backup.last_date", "")
        ]);
        Assert.True(new BackupService(settings).BackupNow().Success);
        var backup = Assert.Single(Directory.GetFiles(folder, "pos-*.db"));

        var missingKey = Path.Combine(TestBootstrap.DataDirectory, "missing-" + Guid.NewGuid().ToString("N") + ".key");
        var validation = new RestoreService().Validate(backup, missingKey);
        Assert.False(validation.IsValid);
        Assert.Contains("kunci", validation.Message, StringComparison.OrdinalIgnoreCase);
    }
}
