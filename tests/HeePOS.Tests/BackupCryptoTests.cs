using System;
using System.IO;
using System.Security.Cryptography;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class BackupCryptoTests
{
    [Fact]
    public void Encrypts_and_decrypts_round_trip()
    {
        var source = Path.Combine(TestBootstrap.DataDirectory, "crypto-" + Guid.NewGuid().ToString("N") + ".db");
        var encrypted = source + ".enc";
        var decrypted = source + ".out";
        var payload = RandomNumberGenerator.GetBytes(4_096);
        File.WriteAllBytes(source, payload);

        try
        {
            BackupCrypto.EncryptFile(source, encrypted);

            Assert.True(BackupCrypto.IsEncrypted(encrypted));
            Assert.False(BackupCrypto.IsEncrypted(source));
            Assert.NotEqual(File.ReadAllBytes(source), File.ReadAllBytes(encrypted));

            BackupCrypto.DecryptToFile(encrypted, decrypted);
            Assert.Equal(payload, File.ReadAllBytes(decrypted));
        }
        finally
        {
            foreach (var file in new[] { source, encrypted, decrypted })
                if (File.Exists(file)) File.Delete(file);
        }
    }

    [Fact]
    public void Rejects_tampered_container()
    {
        var source = Path.Combine(TestBootstrap.DataDirectory, "tamper-" + Guid.NewGuid().ToString("N") + ".db");
        var encrypted = source + ".enc";
        var decrypted = source + ".out";
        File.WriteAllBytes(source, RandomNumberGenerator.GetBytes(1_024));

        try
        {
            BackupCrypto.EncryptFile(source, encrypted);
            var bytes = File.ReadAllBytes(encrypted);
            bytes[^1] = (byte)(bytes[^1] ^ 0xFF);
            File.WriteAllBytes(encrypted, bytes);

            Assert.ThrowsAny<CryptographicException>(() =>
            {
                BackupCrypto.DecryptToFile(encrypted, decrypted);
            });
        }
        finally
        {
            foreach (var file in new[] { source, encrypted, decrypted })
                if (File.Exists(file)) File.Delete(file);
        }
    }

    [Fact]
    public void Plaintext_file_is_not_mistaken_for_ciphertext()
    {
        var source = Path.Combine(TestBootstrap.DataDirectory, "plain-" + Guid.NewGuid().ToString("N") + ".db");
        File.WriteAllText(source, "SQLite format 3\0plain backup");
        try
        {
            Assert.False(BackupCrypto.IsEncrypted(source));
        }
        finally
        {
            File.Delete(source);
        }
    }
}
