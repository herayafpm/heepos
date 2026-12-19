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

    /// <summary>Short hash identifying the current key; reveals nothing usable about it.</summary>
    public static string Fingerprint(string? keyPath = null)
    {
        var path = string.IsNullOrWhiteSpace(keyPath) ? BackupCrypto.KeyPath : keyPath;
        return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))[..16].ToLowerInvariant();
    }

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
    /// Copies backup.key to <paramref name="target"/>, verifies the copy byte for byte
    /// and records the export. Returns true if the copy is on the same drive as the data.
    /// </summary>
    public static bool Export(string target, SettingsRepository settings, string? keyPath = null)
    {
        var source = Path.GetFullPath(string.IsNullOrWhiteSpace(keyPath) ? BackupCrypto.KeyPath : keyPath);
        if (!File.Exists(source))
            throw new InvalidOperationException("Kunci backup belum dibuat.");
        var destination = Path.GetFullPath(target);
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Pilih lokasi lain agar kunci asli tidak tertimpa.");

        var key = File.ReadAllBytes(source);
        File.WriteAllBytes(destination, key);
        if (!File.ReadAllBytes(destination).AsSpan().SequenceEqual(key))
            throw new IOException("Salinan kunci tidak cocok dengan aslinya. Coba lokasi lain.");

        settings.SetMany([(FingerprintSetting, Fingerprint(source)),
            (DateSetting, DateTime.Now.ToString("dd/MM/yyyy HH:mm"))],
            "Kunci backup diekspor", "backup.key_export");
        AppLog.Info("backup", $"kunci backup diekspor sidik={Fingerprint(source)}");
        return IsOnDataDrive(destination);
    }
}
