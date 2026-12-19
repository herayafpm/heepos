using System;
using System.IO;
using HeePOS.Data;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class BackupKeyExportTests
{
    [Fact]
    public void Export_copies_verifies_and_records_fingerprint()
    {
        var settings = new SettingsRepository();
        BackupCrypto.GetOrCreateRawKeySql();
        var dir = Path.Combine(Path.GetTempPath(), "heepos-keyexport-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            settings.SetMany([(BackupKeyExport.FingerprintSetting, ""), (BackupKeyExport.DateSetting, "")]);
            Assert.False(BackupKeyExport.IsExported(settings));

            var target = Path.Combine(dir, "backup.key");
            BackupKeyExport.Export(target, settings);

            Assert.Equal(File.ReadAllBytes(BackupCrypto.KeyPath), File.ReadAllBytes(target));
            Assert.True(BackupKeyExport.IsExported(settings));
            Assert.Contains("diekspor", BackupKeyExport.StatusText(settings));
            Assert.Throws<InvalidOperationException>(() => BackupKeyExport.Export(BackupCrypto.KeyPath, settings));
        }
        finally { Directory.Delete(dir, true); }
    }
}
