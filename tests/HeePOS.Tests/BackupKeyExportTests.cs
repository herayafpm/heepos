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

            var rawKey = BackupCrypto.ReadRawKey();
            Assert.Equal(32, File.ReadAllBytes(target).Length);
            Assert.Equal(rawKey, File.ReadAllBytes(target));
            Assert.NotEqual(rawKey, File.ReadAllBytes(BackupCrypto.KeyPath));
            Assert.True(BackupKeyExport.IsExported(settings));
            Assert.Contains("diekspor", BackupKeyExport.StatusText(settings));
            Assert.Throws<InvalidOperationException>(() => BackupKeyExport.Export(BackupCrypto.KeyPath, settings));

            var encrypted = Path.Combine(dir, "backup.key.terkunci");
            BackupKeyExport.ExportEncrypted(encrypted, "sandi-uji-123", settings);
            Assert.True(BackupKeyExport.IsEncryptedKeyFile(encrypted));
            Assert.NotEqual(32, File.ReadAllBytes(encrypted).Length);
            Assert.Equal(rawKey, BackupKeyExport.DecryptKeyFile(encrypted, "sandi-uji-123"));
            var wrong = Assert.Throws<InvalidOperationException>(() => BackupKeyExport.DecryptKeyFile(encrypted, "sandi-salah-123"));
            Assert.Contains("Kata sandi", wrong.Message);
            var restoredTemp = BackupKeyExport.DecryptToTemporaryFile(encrypted, "sandi-uji-123");
            try
            {
                Assert.True(BackupCrypto.IsValidKeyFile(restoredTemp));
                Assert.Equal(rawKey, BackupCrypto.ReadRawKey(restoredTemp));
            }
            finally { File.Delete(restoredTemp); }
            Assert.Throws<InvalidOperationException>(() => BackupKeyExport.ExportEncrypted(encrypted, "pendek", settings));
            // Kunci hasil ekspor dapat dipakai sebagai kunci eksplisit di komputer lain.
            Assert.True(BackupCrypto.IsValidKeyFile(target));
        }
        finally { Directory.Delete(dir, true); }
    }
}
