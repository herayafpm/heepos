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
        var report = Path.Combine(TestBootstrap.DataDirectory, "command-" + Guid.NewGuid().ToString("N") + ".txt");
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
        }
        finally
        {
            if (File.Exists(key)) File.Delete(key);
            if (File.Exists(report)) File.Delete(report);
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
