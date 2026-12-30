using System.IO;
using System.Security.Cryptography;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

/// <summary>
/// Tracks whether the owner has exported backup.key to a place outside the data
/// folder. Losing the key makes the database and every backup unreadable, so the
/// app reminds the owner at sign-in until an export has been made for the
/// current key.
/// </summary>
public static class BackupKeyExport
{
    public const string FingerprintSetting = "backup.key_export_fingerprint";
    public const string DateSetting = "backup.key_export_date";

    /// <summary>Short hash identifying the current raw key; reveals nothing usable about it.</summary>
    public static string Fingerprint(string? keyPath = null)
        => BackupCrypto.GetKeyFingerprint(keyPath);

    public static bool IsExported(SettingsRepository settings, string? keyPath = null)
    {
        var path = string.IsNullOrWhiteSpace(keyPath) ? BackupCrypto.KeyPath : keyPath;
        if (!File.Exists(path)) return true; // nothing to export yet
        return string.Equals(settings.Get(FingerprintSetting), Fingerprint(path), StringComparison.Ordinal);
    }

    public static string StatusText(SettingsRepository settings)
    {
        if (!BackupCrypto.HasKey) return "Kunci backup belum dibuat.";
        if (!IsExported(settings))
            return "Kunci backup BELUM diekspor. Tanpa kunci ini data tidak dapat dipulihkan jika komputer rusak.";
        var date = settings.Get(DateSetting);
        return string.IsNullOrWhiteSpace(date) ? "Kunci backup sudah diekspor." : $"Kunci backup terakhir diekspor: {date}.";
    }

    /// <summary>True when the target is on the same drive as the app data (a weak copy).</summary>
    public static bool IsOnDataDrive(string target)
    {
        var a = Path.GetPathRoot(Path.GetFullPath(target));
        var b = Path.GetPathRoot(Path.GetFullPath(AppPaths.DataDirectory));
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Writes the portable raw 32-byte key to <paramref name="target"/>, verifies the copy
    /// byte for byte and records the export. Local backup.key is DPAPI-wrapped, so the
    /// exported key is the only portable form. Returns true if the target is on the same drive.
    /// </summary>
    public static bool Export(string target, SettingsRepository settings, string? keyPath = null)
    {
        var source = Path.GetFullPath(string.IsNullOrWhiteSpace(keyPath) ? BackupCrypto.KeyPath : keyPath);
        if (!File.Exists(source))
            throw new InvalidOperationException("Kunci backup belum dibuat.");
        var destination = Path.GetFullPath(target);
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Pilih lokasi lain agar kunci asli tidak tertimpa.");

        var key = BackupCrypto.ReadRawKey(source);
        if (key.Length != 32)
            throw new InvalidOperationException("Kunci backup tidak valid. Pulihkan file backup.key dari cadangan.");
        var directory = Path.GetDirectoryName(destination);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            throw new InvalidOperationException("Folder tujuan ekspor kunci tidak ditemukan.");
        var temp = destination + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(key);
                stream.Flush(flushToDisk: true);
            }
            if (!File.ReadAllBytes(temp).AsSpan().SequenceEqual(key))
                throw new IOException("Salinan kunci sementara tidak cocok dengan aslinya.");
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
            CryptographicOperations.ZeroMemory(key);
            if (!string.IsNullOrEmpty(temp))
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
            }
        }

        settings.SetMany([(FingerprintSetting, Fingerprint(source)),
            (DateSetting, DateTime.Now.ToString("dd/MM/yyyy HH:mm"))],
            "Kunci backup diekspor", "backup.key_export");
        AppLog.Info("backup", $"kunci backup diekspor sidik={Fingerprint(source)}");
        return IsOnDataDrive(destination);
    }

    /// <summary>True bila file adalah ekspor kunci backup terenkripsi kata sandi format HeePOS.</summary>
    public static bool IsEncryptedKeyFile(string path)
        => BackupKeyEncryption.IsEncryptedKeyFile(path);

    /// <summary>
    /// Menulis ekspor kunci mentah portabel yang dibungkus kata sandi (PBKDF2-SHA256
    /// + AES-256-GCM). File hasil tidak dapat dipakai langsung oleh aplikasi/installer
    /// tanpa didekripsi terlebih dahulu.
    /// </summary>
    public static bool ExportEncrypted(string target, string password, SettingsRepository settings, string? keyPath = null)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 8)
            throw new InvalidOperationException("Kata sandi kunci backup minimal 8 karakter.");
        if (password.Length > 256)
            throw new InvalidOperationException("Kata sandi kunci backup terlalu panjang (maksimal 256 karakter).");
        var source = Path.GetFullPath(string.IsNullOrWhiteSpace(keyPath) ? BackupCrypto.KeyPath : keyPath);
        if (!File.Exists(source))
            throw new InvalidOperationException("Kunci backup belum dibuat.");
        var destination = Path.GetFullPath(target);
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Pilih lokasi lain agar kunci asli tidak tertimpa.");
        var directory = Path.GetDirectoryName(destination);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            throw new InvalidOperationException("Folder tujuan ekspor kunci tidak ditemukan.");

        var rawKey = BackupCrypto.ReadRawKey(source);
        try
        {
            BackupKeyEncryption.EncryptKeyFile(destination, rawKey, password);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(rawKey);
        }

        settings.SetMany([(FingerprintSetting, Fingerprint(source)),
            (DateSetting, DateTime.Now.ToString("dd/MM/yyyy HH:mm"))],
            "Kunci backup diekspor terenkripsi", "backup.key_export");
        AppLog.Info("backup", $"kunci backup diekspor terenkripsi sidik={Fingerprint(source)}");
        return IsOnDataDrive(destination);
    }

    /// <summary>Membuka file kunci backup terenkripsi kata sandi menjadi 32 byte kunci mentah.</summary>
    public static byte[] DecryptKeyFile(string path, string password)
        => BackupKeyEncryption.DecryptKeyFile(path, password);

    /// <summary>Mendekripsi kunci terenkripsi ke file sementara terlindungi DPAPI untuk restore.</summary>
    public static string DecryptToTemporaryFile(string path, string password)
        => BackupKeyEncryption.DecryptToTemporaryFile(path, password);
}
