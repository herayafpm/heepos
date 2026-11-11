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

    [Fact]
    public void Decrypts_with_an_explicit_key_file()
    {
        var id = Guid.NewGuid().ToString("N");
        var source = Path.Combine(TestBootstrap.DataDirectory, $"explicit-{id}.db");
        var encrypted = source + ".enc";
        var key = source + ".key";
        var decrypted = source + ".out";
        var payload = RandomNumberGenerator.GetBytes(2_048);
        File.WriteAllBytes(source, payload);
        try
        {
            BackupCrypto.EncryptFile(source, encrypted);
            File.Copy(BackupCrypto.KeyPath, key, true);

            Assert.True(BackupCrypto.IsValidKeyFile(key));
            BackupCrypto.DecryptToFile(encrypted, decrypted, key);
            Assert.Equal(payload, File.ReadAllBytes(decrypted));
        }
        finally
        {
            foreach (var file in new[] { source, encrypted, key, decrypted })
                if (File.Exists(file)) File.Delete(file);
        }
    }

    [Fact]
    public void Rejects_missing_explicit_key()
    {
        var id = Guid.NewGuid().ToString("N");
        var source = Path.Combine(TestBootstrap.DataDirectory, $"missing-key-{id}.db");
        var encrypted = source + ".enc";
        File.WriteAllBytes(source, RandomNumberGenerator.GetBytes(512));
        try
        {
            BackupCrypto.EncryptFile(source, encrypted);
            var error = Assert.Throws<InvalidOperationException>(() =>
                BackupCrypto.DecryptToFile(encrypted, source + ".out", source + ".missing.key"));
            Assert.Contains("kunci", error.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (File.Exists(source)) File.Delete(source);
            if (File.Exists(encrypted)) File.Delete(encrypted);
        }
    }

    [Fact]
    public void Rejects_wrong_explicit_key()
    {
        var id = Guid.NewGuid().ToString("N");
        var source = Path.Combine(TestBootstrap.DataDirectory, $"wrong-key-{id}.db");
        var encrypted = source + ".enc";
        var wrongKey = source + ".wrong.key";
        File.WriteAllBytes(source, RandomNumberGenerator.GetBytes(512));
        File.WriteAllBytes(wrongKey, RandomNumberGenerator.GetBytes(32));
        try
        {
            BackupCrypto.EncryptFile(source, encrypted);
            Assert.ThrowsAny<CryptographicException>(() =>
                BackupCrypto.DecryptToFile(encrypted, source + ".out", wrongKey));
        }
        finally
        {
            foreach (var file in new[] { source, encrypted, wrongKey })
                if (File.Exists(file)) File.Delete(file);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void Rejects_key_files_with_wrong_length(int length)
    {
        var path = Path.Combine(TestBootstrap.DataDirectory, "key-length-" + Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, new byte[length]);
        try
        {
            Assert.False(BackupCrypto.IsValidKeyFile(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
