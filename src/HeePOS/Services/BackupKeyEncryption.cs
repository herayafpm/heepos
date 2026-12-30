using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HeePOS.Services;

/// <summary>
/// Format, enkripsi, dan dekripsi file backup.key terenkripsi kata sandi
/// (HEEPOS-BACKUP-KEY-AESGCM-1) agar dipakai bersama aplikasi dan
/// PosRestoreTool (installer) tanpa ketergantungan database.
/// </summary>
public static class BackupKeyEncryption
{
    public const string HeaderText = "HEEPOS-BACKUP-KEY-AESGCM-1";
    private static readonly byte[] Header = Encoding.ASCII.GetBytes(HeaderText + "\n");
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const int Pbkdf2Iterations = 200_000;
    private const int ExactFileSize = 27 + SaltSize + NonceSize + KeySize + TagSize;

    public static bool IsEncryptedKeyFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < Header.Length) return false;
            Span<byte> header = stackalloc byte[Header.Length];
            stream.ReadExactly(header);
            return header.SequenceEqual(Header);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static byte[] DecryptKeyFile(string path, string password)
    {
        if (string.IsNullOrEmpty(password))
            throw new InvalidOperationException("Kata sandi kunci backup wajib diisi.");
        if (!File.Exists(path))
            throw new InvalidOperationException("File kunci backup tidak ditemukan.");
        return DecryptKeyBytes(File.ReadAllBytes(path), password);
    }

    public static string DecryptToTemporaryFile(string path, string password)
    {
        var rawKey = DecryptKeyFile(path, password);
        var temp = Path.Combine(Path.GetTempPath(), "heepos-key-" + Guid.NewGuid().ToString("N") + ".key");
        try
        {
            BackupCrypto.WriteProtectedKeyFile(temp, rawKey);
            return temp;
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
            throw;
        }
        finally { CryptographicOperations.ZeroMemory(rawKey); }
    }

    public static void EncryptKeyFile(string path, byte[] rawKey, string password)
    {
        if (rawKey is null || rawKey.Length != KeySize)
            throw new InvalidOperationException("Kunci backup tidak valid. Pulihkan file backup.key dari cadangan.");
        if (string.IsNullOrEmpty(password) || password.Length < 8)
            throw new InvalidOperationException("Kata sandi kunci backup minimal 8 karakter.");
        if (password.Length > 256)
            throw new InvalidOperationException("Kata sandi kunci backup terlalu panjang (maksimal 256 karakter).");
        var destination = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(destination);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            throw new InvalidOperationException("Folder tujuan ekspor kunci tidak ditemukan.");

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[KeySize];
        var tag = new byte[TagSize];
        var fileBytes = new byte[ExactFileSize];
        var temp = destination + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            var derived = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt,
                Pbkdf2Iterations, HashAlgorithmName.SHA256, KeySize);
            try
            {
                using var aes = new AesGcm(derived, TagSize);
                aes.Encrypt(nonce, rawKey, cipher, tag, Header);
            }
            finally { CryptographicOperations.ZeroMemory(derived); }
            Header.CopyTo(fileBytes, 0);
            salt.CopyTo(fileBytes, Header.Length);
            nonce.CopyTo(fileBytes, Header.Length + SaltSize);
            cipher.CopyTo(fileBytes, Header.Length + SaltSize + NonceSize);
            tag.CopyTo(fileBytes, Header.Length + SaltSize + NonceSize + KeySize);
            if (!CryptographicOperations.FixedTimeEquals(rawKey, DecryptKeyBytes(fileBytes, password)))
                throw new IOException("Verifikasi kunci terenkripsi sementara gagal.");

            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(fileBytes);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(destination))
            {
                try { File.Move(temp, destination, overwrite: true); }
                catch (IOException)
                {
                    File.Replace(temp, destination, null);
                }
            }
            else File.Move(temp, destination);
            temp = "";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(cipher);
            if (!string.IsNullOrEmpty(temp))
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
            }
        }
    }

    public static byte[] DecryptKeyBytes(byte[] fileBytes, string password)
    {
        if (fileBytes.Length != ExactFileSize ||
            !fileBytes.AsSpan(0, Header.Length).SequenceEqual(Header))
            throw new InvalidOperationException("File kunci backup terenkripsi tidak valid atau rusak.");
        var salt = fileBytes.AsSpan(Header.Length, SaltSize).ToArray();
        var nonce = fileBytes.AsSpan(Header.Length + SaltSize, NonceSize);
        var cipher = fileBytes.AsSpan(Header.Length + SaltSize + NonceSize, KeySize);
        var tag = fileBytes.AsSpan(Header.Length + SaltSize + NonceSize + KeySize, TagSize);
        var rawKey = new byte[KeySize];
        var derived = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt,
            Pbkdf2Iterations, HashAlgorithmName.SHA256, KeySize);
        try
        {
            using var aes = new AesGcm(derived, TagSize);
            try { aes.Decrypt(nonce, cipher, tag, rawKey, Header); }
            catch (CryptographicException ex)
            {
                CryptographicOperations.ZeroMemory(rawKey);
                throw new InvalidOperationException("Kata sandi kunci backup salah atau file rusak.", ex);
            }
            return rawKey;
        }
        finally { CryptographicOperations.ZeroMemory(derived); }
    }
}
