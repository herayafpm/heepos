using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class BackupCryptoTests
{
    private const int HeaderSize = 15 + 12 + 4;
    private const int FrameOverhead = 4 + 1 + 16;

    [Fact]
    public void Encrypts_and_decrypts_round_trip()
    {
        var source = TempFile("crypto");
        var encrypted = source + ".enc";
        var decrypted = source + ".out";
        var payload = RandomNumberGenerator.GetBytes(4_096);
        File.WriteAllBytes(source, payload);

        try
        {
            BackupCrypto.EncryptFile(source, encrypted);

            Assert.True(BackupCrypto.IsEncrypted(encrypted));
            Assert.False(BackupCrypto.IsEncrypted(source));
            Assert.Equal("HEEPOS-BACKUP-2", Encoding.ASCII.GetString(File.ReadAllBytes(encrypted), 0, 15));
            Assert.NotEqual(File.ReadAllBytes(source), File.ReadAllBytes(encrypted));

            BackupCrypto.DecryptToFile(encrypted, decrypted);
            Assert.Equal(payload, File.ReadAllBytes(decrypted));
        }
        finally
        {
            TryDelete(source, encrypted, decrypted);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4_096)]
    [InlineData(BackupCrypto.ChunkSize - 1)]
    [InlineData(BackupCrypto.ChunkSize)]
    [InlineData(BackupCrypto.ChunkSize + 1)]
    [InlineData(BackupCrypto.ChunkSize * 2)]
    [InlineData(BackupCrypto.ChunkSize * 3 + 12_345)]
    public void Round_trips_files_at_chunk_boundaries_and_beyond(int size)
    {
        var source = TempFile("boundary");
        var encrypted = source + ".enc";
        var decrypted = source + ".out";
        var payload = new byte[size];
        RandomNumberGenerator.Fill(payload);
        File.WriteAllBytes(source, payload);

        try
        {
            BackupCrypto.EncryptFile(source, encrypted);
            Assert.True(BackupCrypto.IsEncrypted(encrypted));
            Assert.Equal("HEEPOS-BACKUP-2", Encoding.ASCII.GetString(File.ReadAllBytes(encrypted), 0, 15));

            BackupCrypto.DecryptToFile(encrypted, decrypted);
            Assert.Equal(payload, File.ReadAllBytes(decrypted));
        }
        finally
        {
            TryDelete(source, encrypted, decrypted);
        }
    }

    [Fact]
    public void Rejects_tampered_container()
    {
        var source = TempFile("tamper");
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
            TryDelete(source, encrypted, decrypted);
        }
    }

    [Fact]
    public void Rejects_swapped_chunks()
    {
        var source = TempFile("reorder");
        var encrypted = source + ".enc";
        var decrypted = source + ".out";
        File.WriteAllBytes(source, RandomNumberGenerator.GetBytes(BackupCrypto.ChunkSize * 2 + 17));

        try
        {
            BackupCrypto.EncryptFile(source, encrypted);
            var bytes = File.ReadAllBytes(encrypted);
            var firstLength = FrameOverhead + BackupCrypto.ChunkSize;
            var first = bytes.AsSpan(HeaderSize, firstLength).ToArray();
            bytes.AsSpan(HeaderSize + firstLength, firstLength).CopyTo(bytes.AsSpan(HeaderSize));
            first.CopyTo(bytes, HeaderSize + firstLength);
            File.WriteAllBytes(encrypted, bytes);

            Assert.ThrowsAny<CryptographicException>(() => BackupCrypto.DecryptToFile(encrypted, decrypted));
            Assert.False(File.Exists(decrypted));
        }
        finally
        {
            TryDelete(source, encrypted, decrypted);
        }
    }

    [Fact]
    public void Rejects_invalid_frame_headers()
    {
        var source = TempFile("frame-header");
        var encrypted = source + ".enc";
        File.WriteAllBytes(source, RandomNumberGenerator.GetBytes(8_192));

        try
        {
            BackupCrypto.EncryptFile(source, encrypted);
            var original = File.ReadAllBytes(encrypted);

            var unknownFlags = (byte[])original.Clone();
            unknownFlags[HeaderSize + 4] = 0x02;
            File.WriteAllBytes(encrypted, unknownFlags);
            Assert.Throws<InvalidDataException>(() => BackupCrypto.DecryptToFile(encrypted, source + ".flags"));

            var oversizedFrame = (byte[])original.Clone();
            BinaryPrimitives.WriteUInt32LittleEndian(
                oversizedFrame.AsSpan(HeaderSize), (uint)BackupCrypto.ChunkSize + 1);
            File.WriteAllBytes(encrypted, oversizedFrame);
            Assert.Throws<InvalidDataException>(() => BackupCrypto.DecryptToFile(encrypted, source + ".frame"));

            var badChunkSize = (byte[])original.Clone();
            BinaryPrimitives.WriteUInt32LittleEndian(
                badChunkSize.AsSpan(15 + 12), 512);
            File.WriteAllBytes(encrypted, badChunkSize);
            Assert.Throws<InvalidDataException>(() => BackupCrypto.DecryptToFile(encrypted, source + ".chunk"));

            var tamperedNonce = (byte[])original.Clone();
            tamperedNonce[15] ^= 0x01;
            File.WriteAllBytes(encrypted, tamperedNonce);
            Assert.ThrowsAny<CryptographicException>(() => BackupCrypto.DecryptToFile(encrypted, source + ".nonce"));

            Assert.False(File.Exists(source + ".flags"));
            Assert.False(File.Exists(source + ".frame"));
            Assert.False(File.Exists(source + ".chunk"));
            Assert.False(File.Exists(source + ".nonce"));
        }
        finally
        {
            TryDelete(source, encrypted, source + ".flags", source + ".frame", source + ".chunk", source + ".nonce");
        }
    }

    [Fact]
    public void Rejects_truncated_and_trailing_data_without_leaving_partial_output()
    {
        var source = TempFile("truncated");
        var encrypted = source + ".enc";
        File.WriteAllBytes(source, RandomNumberGenerator.GetBytes(BackupCrypto.ChunkSize * 2 + 513));
        var destination = source + ".out";
        File.WriteAllText(destination, "isi lama");

        try
        {
            BackupCrypto.EncryptFile(source, encrypted);
            var bytes = File.ReadAllBytes(encrypted);
            var lastFrameLength = FrameOverhead + 513;

            File.WriteAllBytes(encrypted, bytes[..^10]);
            Assert.Throws<InvalidDataException>(() => BackupCrypto.DecryptToFile(encrypted, destination));
            Assert.Equal("isi lama", File.ReadAllText(destination));

            File.WriteAllBytes(encrypted, bytes[..^lastFrameLength]);
            Assert.Throws<InvalidDataException>(() => BackupCrypto.DecryptToFile(encrypted, destination));
            Assert.Equal("isi lama", File.ReadAllText(destination));

            File.WriteAllBytes(encrypted, [.. bytes, 0x00]);
            Assert.Throws<InvalidDataException>(() => BackupCrypto.DecryptToFile(encrypted, destination));
            Assert.Equal("isi lama", File.ReadAllText(destination));

            var newDestination = destination + ".baru";
            Assert.Throws<InvalidDataException>(() => BackupCrypto.DecryptToFile(encrypted, newDestination));
            Assert.False(File.Exists(newDestination));
            Assert.Empty(Directory.GetFiles(
                Path.GetDirectoryName(destination)!, Path.GetFileName(destination) + ".partial-*"));
        }
        finally
        {
            TryDelete(source, encrypted, destination, destination + ".baru");
        }
    }

    [Fact]
    public void Decrypts_legacy_v1_container()
    {
        var source = TempFile("legacy");
        var encrypted = source + ".enc";
        var decrypted = source + ".out";
        var payload = RandomNumberGenerator.GetBytes(65_537);
        File.WriteAllBytes(source, payload);

        try
        {
            var key = CurrentKey();
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var ciphertext = new byte[payload.Length];
            using (var gcm = new AesGcm(key, tag.Length))
                gcm.Encrypt(nonce, payload, ciphertext, tag);
            using (var output = File.Create(encrypted))
            {
                output.Write(Encoding.ASCII.GetBytes("HEEPOS-BACKUP-1"));
                output.Write(nonce);
                output.Write(tag);
                output.Write(ciphertext);
            }

            Assert.True(BackupCrypto.IsEncrypted(encrypted));
            BackupCrypto.DecryptToFile(encrypted, decrypted);
            Assert.Equal(payload, File.ReadAllBytes(decrypted));
        }
        finally
        {
            TryDelete(source, encrypted, decrypted);
        }
    }

    [Fact]
    public void Rejects_tampered_legacy_v1_container()
    {
        var source = TempFile("legacy-tamper");
        var encrypted = source + ".enc";
        var decrypted = source + ".out";
        File.WriteAllBytes(source, RandomNumberGenerator.GetBytes(1_024));

        try
        {
            var key = CurrentKey();
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var payload = File.ReadAllBytes(source);
            var ciphertext = new byte[payload.Length];
            using (var gcm = new AesGcm(key, tag.Length))
                gcm.Encrypt(nonce, payload, ciphertext, tag);
            using (var output = File.Create(encrypted))
            {
                output.Write(Encoding.ASCII.GetBytes("HEEPOS-BACKUP-1"));
                output.Write(nonce);
                output.Write(tag);
                output.Write(ciphertext);
            }
            var bytes = File.ReadAllBytes(encrypted);
            bytes[^1] ^= 0xFF;
            File.WriteAllBytes(encrypted, bytes);

            Assert.ThrowsAny<CryptographicException>(() => BackupCrypto.DecryptToFile(encrypted, decrypted));
            Assert.False(File.Exists(decrypted));
        }
        finally
        {
            TryDelete(source, encrypted, decrypted);
        }
    }

    [Fact]
    public void Plaintext_file_is_not_mistaken_for_ciphertext()
    {
        var source = TempFile("plain");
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
        var source = TempFile("explicit");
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
            TryDelete(source, encrypted, key, decrypted);
        }
    }

    [Fact]
    public void Rejects_missing_explicit_key()
    {
        var source = TempFile("missing-key");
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
            TryDelete(source, encrypted, source + ".out");
        }
    }

    [Fact]
    public void Rejects_wrong_explicit_key()
    {
        var source = TempFile("wrong-key");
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
            TryDelete(source, encrypted, wrongKey, source + ".out");
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void Rejects_key_files_with_wrong_length(int length)
    {
        var path = TempFile("key-length");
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

    [Fact]
    public void Created_key_has_restricted_acl()
    {
        if (!OperatingSystem.IsWindows()) return;

        BackupCrypto.GetOrCreateRawKeySql();
        Assert.True(File.Exists(BackupCrypto.KeyPath));
        var file = new FileInfo(BackupCrypto.KeyPath);

        // Runner/Administrator dapat meninggalkan ACE eksplisit SYSTEM/Administrators;
        // HardenExistingKey harus menghapus semuanya dan menyisakan pengguna aktif saja.
        var seeded = file.GetAccessControl(AccessControlSections.Access);
        seeded.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            FileSystemRights.FullControl, AccessControlType.Allow));
        seeded.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            FileSystemRights.FullControl, AccessControlType.Allow));
        file.SetAccessControl(seeded);
        Assert.True(BackupCrypto.HardenExistingKey());

        var security = file.GetAccessControl();
        Assert.True(security.AreAccessRulesProtected);
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToList();
        var currentUser = WindowsIdentity.GetCurrent().User;
        Assert.Single(rules);
        Assert.Equal(currentUser, rules[0].IdentityReference);
        Assert.Equal(AccessControlType.Allow, rules[0].AccessControlType);
    }

    [Fact]
    public void Import_key_replaces_a_corrupt_partial_key_atomically()
    {
        var original = File.ReadAllBytes(BackupCrypto.KeyPath);
        var imported = TempFile("import-key");
        var replacement = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(imported, replacement);
        try
        {
            File.SetAttributes(BackupCrypto.KeyPath, FileAttributes.Normal);
            File.WriteAllBytes(BackupCrypto.KeyPath, Array.Empty<byte>());
            Assert.False(BackupCrypto.IsValidKeyFile(BackupCrypto.KeyPath));

            BackupCrypto.ImportKeyIfMissing(imported);
            Assert.True(BackupCrypto.IsValidKeyFile(BackupCrypto.KeyPath));
            Assert.Equal(replacement, BackupCrypto.ReadRawKey());
            if (OperatingSystem.IsWindows())
                Assert.NotEqual(replacement, File.ReadAllBytes(BackupCrypto.KeyPath));
            Assert.Empty(Directory.GetFiles(TestBootstrap.DataDirectory, "backup.key.tmp-*"));
        }
        finally
        {
            File.SetAttributes(BackupCrypto.KeyPath, FileAttributes.Normal);
            File.WriteAllBytes(BackupCrypto.KeyPath, original);
            TryDelete(imported);
        }
    }

    [Fact]
    public void Local_key_is_wrapped_with_dpapi_and_legacy_raw_key_is_migrated()
    {
        if (!OperatingSystem.IsWindows()) return;

        BackupCrypto.GetOrCreateRawKeySql();
        var wrapped = File.ReadAllBytes(BackupCrypto.KeyPath);
        Assert.NotEqual(32, wrapped.Length);
        Assert.StartsWith("HEEPOS-BACKUP-KEY-DPAPI-1", System.Text.Encoding.ASCII.GetString(wrapped));
        var raw = BackupCrypto.ReadRawKey();
        Assert.Equal(32, raw.Length);
        Assert.NotEqual(raw, wrapped);

        var original = File.ReadAllBytes(BackupCrypto.KeyPath);
        try
        {
            // Kunci mentah dari versi lama (termasuk atribut Hidden) harus tetap terbaca lalu dimigrasikan ke DPAPI.
            File.SetAttributes(BackupCrypto.KeyPath, FileAttributes.Normal);
            File.WriteAllBytes(BackupCrypto.KeyPath, raw);
            File.SetAttributes(BackupCrypto.KeyPath, FileAttributes.Hidden);
            Assert.Equal(raw, BackupCrypto.ReadRawKey());
            Assert.True(BackupCrypto.IsValidKeyFile(BackupCrypto.KeyPath));
            Assert.True(BackupCrypto.HardenExistingKey());
            Assert.Equal(raw, BackupCrypto.ReadRawKey());
            Assert.NotEqual(raw, File.ReadAllBytes(BackupCrypto.KeyPath));
            Assert.True((File.GetAttributes(BackupCrypto.KeyPath) & FileAttributes.Hidden) != 0);
        }
        finally
        {
            File.SetAttributes(BackupCrypto.KeyPath, FileAttributes.Normal);
            File.WriteAllBytes(BackupCrypto.KeyPath, original);
            BackupCrypto.HardenExistingKey();
        }
    }

    [Fact]
    public void Rejects_tampered_dpapi_key_file()
    {
        if (!OperatingSystem.IsWindows()) return;

        BackupCrypto.GetOrCreateRawKeySql();
        var wrapped = File.ReadAllBytes(BackupCrypto.KeyPath);
        var tampered = Path.Combine(TestBootstrap.DataDirectory, "tampered-" + Guid.NewGuid().ToString("N") + ".key");
        wrapped[^1] ^= 0x5A;
        File.WriteAllBytes(tampered, wrapped);
        try
        {
            Assert.False(BackupCrypto.IsValidKeyFile(tampered));
            var error = Assert.Throws<InvalidOperationException>(() => BackupCrypto.ReadRawKey(tampered));
            Assert.Contains("DPAPI", error.Message);
        }
        finally { TryDelete(tampered); }
    }

    private static string TempFile(string prefix)
        => Path.Combine(TestBootstrap.DataDirectory, $"{prefix}-{Guid.NewGuid():N}.db");

    private static byte[] CurrentKey()
    {
        var sql = BackupCrypto.GetOrCreateRawKeySql();
        return Convert.FromHexString(sql[2..^1]);
    }

    private static void TryDelete(params string[] paths)
    {
        foreach (var path in paths)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
