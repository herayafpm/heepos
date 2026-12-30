using System;
using System.IO;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

public sealed class TemporaryFileCleanupTests
{
    [Fact]
    public void Removes_stale_plaintext_temp_files_and_preserves_unrelated_entries()
    {
        var root = Path.Combine(Path.GetTempPath(), "heepos-cleanup-" + Guid.NewGuid().ToString("N"));
        var temp = Path.Combine(root, "temp");
        var data = Path.Combine(root, "data");
        Directory.CreateDirectory(temp);
        Directory.CreateDirectory(data);
        try
        {
            var validate = Path.Combine(temp, "heepos-validate-abc.db");
            var validateWal = Path.Combine(temp, "heepos-validate-abc.db-wal");
            var plaintext = Path.Combine(temp, "heepos-plaintext-def.db");
            var catalog = Path.Combine(temp, "heepos-catalog-ghi");
            var staleUpdate = Path.Combine(temp, "HeePOSUpdate-old");
            var freshUpdate = Path.Combine(temp, "HeePOSUpdate-new");
            var unrelated = Path.Combine(temp, "catatan-pengguna.txt");
            var restoreTemp = Path.Combine(data, "restore-123.tmp");
            var keyTemp = Path.Combine(data, "backup.key.tmp-123");
            var staged = Path.Combine(data, "pos.db.enc-123");
            var activeDb = Path.Combine(data, "pos.db");
            foreach (var file in new[] { validate, validateWal, plaintext, unrelated, restoreTemp, keyTemp, staged, activeDb })
                File.WriteAllText(file, "uji");
            Directory.CreateDirectory(catalog);
            Directory.CreateDirectory(staleUpdate);
            Directory.CreateDirectory(freshUpdate);
            File.WriteAllText(Path.Combine(catalog, "data.txt"), "uji");
            Directory.SetLastWriteTimeUtc(staleUpdate, DateTime.UtcNow.AddDays(-2));

            var removed = TemporaryFileCleanup.Cleanup(temp, data);

            Assert.Equal(8, removed);
            Assert.False(File.Exists(validate));
            Assert.False(File.Exists(validateWal));
            Assert.False(File.Exists(plaintext));
            Assert.False(Directory.Exists(catalog));
            Assert.False(Directory.Exists(staleUpdate));
            Assert.True(Directory.Exists(freshUpdate));
            Assert.True(File.Exists(unrelated));
            Assert.False(File.Exists(restoreTemp));
            Assert.False(File.Exists(keyTemp));
            Assert.False(File.Exists(staged));
            Assert.True(File.Exists(activeDb));
        }
        finally { Directory.Delete(root, true); }
    }
}
