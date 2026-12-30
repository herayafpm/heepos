using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

public sealed record OffsiteCopyResult(string SourceFile, string TargetFile, bool SameDriveAsData);

/// <summary>
/// Copies the newest backup snapshot to an external location (USB drive, other PC) and
/// reminds the owner when no such copy has been made recently. A backup that only lives
/// on the same disk as the database is lost together with it.
/// </summary>
public static class OffsiteBackup
{
    public const string DaysSetting = "backup.offsite_days";
    public const string LastSetting = "backup.offsite_last";
    public const string SnoozeSetting = "backup.offsite_snooze";
    public const int DefaultDays = 7;

    public static int ReminderDays(SettingsRepository settings)
        => int.TryParse(settings.Get(DaysSetting, DefaultDays.ToString(CultureInfo.InvariantCulture)), out var d) && d is >= 0 and <= 365
            ? d : DefaultDays;

    public static string? FindLatest(string backupFolder)
    {
        if (string.IsNullOrWhiteSpace(backupFolder) || !Directory.Exists(backupFolder)) return null;
        return Directory.GetFiles(backupFolder, "pos-*.db")
            .Where(f => (File.GetAttributes(f) & FileAttributes.ReparsePoint) == 0)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    public static DateTime? LastCopy(SettingsRepository settings)
        => DateTime.TryParseExact(settings.Get(LastSetting), "O", CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var at) ? at.ToLocalTime() : null;

    /// <summary>True when a reminder should be shown now (and not snoozed for today).</summary>
    public static bool IsDue(SettingsRepository settings, DateTime now)
    {
        var days = ReminderDays(settings);
        if (days == 0) return false;
        if (FindLatest(settings.BackupFolder) is null) return false; // nothing to copy yet
        if (settings.Get(SnoozeSetting) == now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) return false;
        var last = LastCopy(settings);
        return last is null || now - last.Value >= TimeSpan.FromDays(days);
    }

    public static void Snooze(SettingsRepository settings, DateTime now)
        => settings.Set(SnoozeSetting, now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    public static string StatusText(SettingsRepository settings)
    {
        var last = LastCopy(settings);
        var days = ReminderDays(settings);
        var reminder = days == 0 ? "Pengingat nonaktif." : $"Pengingat setiap {days} hari.";
        return last is null
            ? "Backup belum pernah disalin ke USB/komputer lain. " + reminder
            : $"Salinan backup eksternal terakhir: {last.Value:dd/MM/yyyy HH:mm}. " + reminder;
    }

    /// <summary>Copies the newest backup into <paramref name="targetFolder"/> and verifies it by hash.</summary>
    public static OffsiteCopyResult CopyLatest(SettingsRepository settings, string targetFolder)
    {
        var source = FindLatest(settings.BackupFolder)
            ?? throw new InvalidOperationException("Belum ada file backup. Jalankan Backup Sekarang terlebih dahulu.");
        if (string.IsNullOrWhiteSpace(targetFolder) || !Directory.Exists(targetFolder))
            throw new InvalidOperationException("Folder tujuan tidak ditemukan. Pastikan USB sudah terpasang.");
        var sourceFolder = Path.GetFullPath(Path.GetDirectoryName(source)!);
        if (string.Equals(CanonicalDirectory(targetFolder), CanonicalDirectory(sourceFolder),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Pilih folder di USB atau komputer lain, bukan folder backup itu sendiri.");

        var target = Path.Combine(targetFolder, Path.GetFileName(source));
        var temp = target + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var input = File.OpenRead(source))
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }
            if (Hash(source) != Hash(temp))
                throw new IOException("Salinan tidak cocok dengan aslinya. Coba lagi atau gunakan USB lain.");
            File.Move(temp, target, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warning("backup", $"salin eksternal gagal file={Path.GetFileName(source)}: {ex.Message}");
            throw;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        settings.SetMany([(LastSetting, DateTime.Now.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)),
            (SnoozeSetting, "")], "Backup disalin ke lokasi eksternal", "backup.offsite_copy");
        AppLog.Info("backup", $"salin eksternal berhasil file={Path.GetFileName(source)} diverifikasi=SHA-256");
        return new OffsiteCopyResult(source, target, BackupKeyExport.IsOnDataDrive(target));
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string CanonicalDirectory(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd('\\', '/');
        try
        {
            var info = new DirectoryInfo(full);
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            if (target is not null) return Path.GetFullPath(target.FullName).TrimEnd('\\', '/');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return full;
    }
}
