using System.IO;
using System.Security.Cryptography;
using System.Text;
using HeePOS.Data;

namespace HeePOS.Services;

/// <summary>
/// Minimal authenticated encryption for backup snapshots. The container starts
/// with a magic marker so older plaintext .db backups remain readable, while new
/// snapshots are protected with AES-256-GCM.
///
/// The 256-bit key lives next to the application data in backup.key. Copy that
/// file together with the backups when restoring on another computer; without it
/// encrypted snapshots cannot be recovered.
/// </summary>
public static class BackupCrypto
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("HEEPOS-BACKUP-1");
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;

    public static string KeyPath => Path.Combine(AppPaths.DataDirectory, "backup.key");

    public static bool HasKey => File.Exists(KeyPath);

    public static bool IsEncrypted(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < Magic.Length) return false;
            Span<byte> header = stackalloc byte[Magic.Length];
            stream.ReadExactly(header);
            return header.SequenceEqual(Magic);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void EncryptFile(string sourcePath, string destinationPath)
    {
        var key = LoadOrCreateKey();
        var plaintext = File.ReadAllBytes(sourcePath);
        var ciphertext = new byte[plaintext.Length];
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        using (var gcm = new AesGcm(key, TagSize))
            gcm.Encrypt(nonce, plaintext, ciphertext, tag);

        using var output = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(Magic);
        output.Write(nonce);
        output.Write(tag);
        output.Write(ciphertext);
    }

    public static void DecryptToFile(string sourcePath, string destinationPath)
    {
        if (!HasKey)
            throw new InvalidOperationException(
                "Kunci backup tidak ditemukan. Salin file backup.key dari komputer asal ke folder data HeePOS.");
        var payload = File.ReadAllBytes(sourcePath);
        if (payload.Length < Magic.Length + NonceSize + TagSize || !payload.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("File bukan backup terenkripsi HeePOS.");

        var offset = Magic.Length;
        var nonce = payload.AsSpan(offset, NonceSize);
        offset += NonceSize;
        var tag = payload.AsSpan(offset, TagSize);
        offset += TagSize;
        var ciphertext = payload.AsSpan(offset);
        var plaintext = new byte[ciphertext.Length];

        using (var gcm = new AesGcm(ReadKey(KeyPath), TagSize))
            gcm.Decrypt(nonce, ciphertext, tag, plaintext);

        File.WriteAllBytes(destinationPath, plaintext);
    }

    private static byte[] LoadOrCreateKey()
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
        var path = KeyPath;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (File.Exists(path)) return ReadKey(path);
            try
            {
                var key = RandomNumberGenerator.GetBytes(KeySize);
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    stream.Write(key);
                try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden); }
                catch (Exception) { /* hidden is cosmetic; encryption does not depend on it */ }
                return key;
            }
            catch (IOException) when (File.Exists(path))
            {
                // Another process won the race; read its key instead.
            }
        }
        return ReadKey(path);
    }

    private static byte[] ReadKey(string path)
    {
        var key = File.ReadAllBytes(path);
        if (key.Length != KeySize)
            throw new InvalidOperationException("Kunci backup tidak valid. Pulihkan file backup.key dari cadangan.");
        return key;
    }
}
