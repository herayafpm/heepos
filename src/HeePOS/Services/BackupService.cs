using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

public sealed class BackupResult
{
    public bool Performed { get; init; }
    public bool Success { get; init; }
    public bool Warning { get; init; }
    public string Message { get; init; } = "";
    public IReadOnlyList<BackupDestinationResult> Destinations { get; init; } = [];
}

public sealed class BackupEncryptionResult
{
    public int Encrypted { get; init; }
    public int Skipped { get; init; }
    public int Failed { get; init; }
    public string Message { get; init; } = "";
}

public sealed class BackupService
{
    public const long MaxQuotaGb = long.MaxValue / (1024L * 1024L * 1024L);
    private static readonly object BackupLock = new();
    private readonly SettingsRepository _settings;
    private readonly TimeProvider _clock;

    public BackupService(SettingsRepository settings, TimeProvider? clock = null)
    {
        _settings = settings; _clock = clock ?? TimeProvider.System;
    }

    public BackupResult RunDailyBackupIfNeeded() => RunScheduledBackupIfNeeded();

    public BackupResult RunScheduledBackupIfNeeded()
    {
        try
        {
            lock (BackupLock)
            {
                using var databaseLease = DatabaseAccess.Acquire(exclusive: false);
                var options = _settings.GetSnapshot(refresh: true);
                if (!BackupSchedule.IsDue(options, _clock.GetUtcNow(), _clock.LocalTimeZone))
                    return new BackupResult { Performed = false, Success = true };
                return CreateBackup();
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("backup", "Jadwal backup gagal diperiksa", ex);
            return new BackupResult { Warning = true, Message = "Backup otomatis gagal: " + ex.Message };
        }
    }

    public BackupResult BackupNow()
    {
        lock (BackupLock) return CreateBackup();
    }

    /// <summary>
    /// Encrypt plaintext backups left by older versions, including pre-migration
    /// snapshots in the data folder. Each file is validated before and after the
    /// in-place replacement; invalid files are left untouched.
    /// </summary>
    public int CountLegacyPlaintextBackups()
    {
        var options = _settings.GetSnapshot(refresh: true);
        var folder = options.TryGetValue("backup.folder", out var configured) && !string.IsNullOrWhiteSpace(configured)
            ? configured : AppPaths.DefaultBackupFolder;
        return LegacyBackupTargets(folder).Count(path => !BackupCrypto.IsEncrypted(path));
    }

    public BackupEncryptionResult EncryptLegacyBackups()
    {
        lock (BackupLock)
        {
            try
            {
                var options = _settings.GetSnapshot(refresh: true);
                string Read(string key, string fallback = "") => options.TryGetValue(key, out var value) ? value : fallback;
                var folder = Read("backup.folder", AppPaths.DefaultBackupFolder);
                var targets = LegacyBackupTargets(folder).ToList();

                var encrypted = 0;
                var skipped = 0;
                var failed = 0;
                foreach (var file in targets.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f))
                {
                    if (BackupCrypto.IsEncrypted(file)) { skipped++; continue; }
                    if (!new RestoreService().Validate(file).IsValid)
                    {
                        failed++;
                        AppLog.Warning("backup", "Backup lama tidak valid; tidak dienkripsi: " + file);
                        continue;
                    }

                    var temp = file + ".partial-" + Guid.NewGuid().ToString("N") + ".enc";
                    try
                    {
                        BackupCrypto.EncryptFile(file, temp);
                        var validation = new RestoreService().Validate(temp);
                        if (!validation.IsValid)
                            throw new InvalidOperationException("Hasil enkripsi tidak valid: " + validation.Message);
                        ReplaceFile(temp, file);
                        encrypted++;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        AppLog.Error("backup", "Gagal mengenkripsi backup lama: " + file, ex);
                        try { if (File.Exists(temp)) File.Delete(temp); }
                        catch (Exception cleanup) { AppLog.Warning("backup", "File enkripsi sementara gagal dihapus: " + cleanup.Message); }
                    }
                }

                var message = $"{encrypted:N0} backup dienkripsi, {skipped:N0} sudah terenkripsi, " +
                    $"{failed:N0} tidak valid/gagal. Backup yang gagal tidak diubah.";
                if (encrypted > 0) Audit("backup.encrypted", message);
                return new BackupEncryptionResult
                {
                    Encrypted = encrypted, Skipped = skipped, Failed = failed, Message = message
                };
            }
            catch (Exception ex)
            {
                AppLog.Error("backup", "Enkripsi backup lama gagal", ex);
                return new BackupEncryptionResult
                {
                    Failed = 1, Message = "Enkripsi backup lama gagal: " + ex.Message
                };
            }
        }
    }

    private static IEnumerable<string> LegacyBackupTargets(string folder)
    {
        if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            foreach (var file in Directory.GetFiles(folder, "pos-*.db"))
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0 && BackupDate(file).HasValue)
                    yield return file;
        if (Directory.Exists(AppPaths.DataDirectory))
            foreach (var file in Directory.GetFiles(AppPaths.DataDirectory, "pos-sebelum-update-*.db"))
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0)
                    yield return file;
    }

    private static void ReplaceFile(string source, string destination)
    {
        try { File.Replace(source, destination, null); }
        catch (PlatformNotSupportedException) { ReplaceViaBackup(source, destination); }
        catch (IOException) { ReplaceViaBackup(source, destination); }
    }

    private static void ReplaceViaBackup(string source, string destination)
    {
        if (!File.Exists(destination))
        {
            File.Move(source, destination);
            return;
        }
        var previous = destination + ".bak-" + Guid.NewGuid().ToString("N");
        File.Move(destination, previous);
        try
        {
            File.Move(source, destination);
        }
        catch
        {
            if (!File.Exists(destination) && File.Exists(previous))
                File.Move(previous, destination);
            throw;
        }
        try { File.Delete(previous); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warning("backup", "Salinan backup lama gagal dihapus: " + previous + " (" + ex.Message + ")");
        }
    }

    private static void CleanupStalePartials(string folder)
    {
        foreach (var pattern in new[] { "pos-*.db.partial-*", "pos-*.db.partial-*.enc" })
        {
            foreach (var file in Directory.EnumerateFiles(folder, pattern))
            {
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Warning("backup", "File parsial backup gagal dibersihkan: " + file + " (" + ex.Message + ")");
                }
            }
        }
        if (!Directory.Exists(AppPaths.DataDirectory)) return;
        foreach (var file in Directory.EnumerateFiles(AppPaths.DataDirectory, "backup-staging-*.db"))
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Warning("backup", "Staging backup lama gagal dibersihkan: " + file + " (" + ex.Message + ")");
            }
        }
    }

    private BackupResult CreateBackup()
    {
        string? staging = null;
        string? encryptedStaging = null;
        string? published = null;
        try
        {
            if (DatabaseAccess.RestartRequired)
                throw new InvalidOperationException("Buka ulang aplikasi setelah restore sebelum membuat backup.");
            using var databaseLease = DatabaseAccess.Acquire(exclusive: false);
            var options = _settings.GetSnapshot(refresh: true);
            string Read(string key, string fallback = "") => options.TryGetValue(key, out var value) ? value : fallback;
            var folder = Read("backup.folder", AppPaths.DefaultBackupFolder);
            var quotaGb = long.TryParse(Read("backup.quota_gb"), out var configuredQuota) ? configuredQuota : 200;
            var retentionEnabled = bool.TryParse(Read("backup.retention_enabled"), out var enabled) && enabled;
            var retentionDays = long.TryParse(Read("backup.retention_days"), out var days) ? (int)Math.Clamp(days, 1, 3650) : 30;
            if (string.IsNullOrWhiteSpace(folder))
                throw new InvalidOperationException("Folder backup belum diatur.");
            Directory.CreateDirectory(folder);
            var quotaBytes = QuotaBytes(quotaGb);
            CleanupStalePartials(folder);
            // Retention may make room before the quota check, but must retain a validated
            // recovery point as well as the newest named backup, even when it is corrupt.
            var pruned = PruneOldBackups(folder, retentionEnabled, retentionDays);
            var used = GetFolderSize(folder);
            long databaseSize;
            using (var source = Db.Open())
            using (var cmd = source.CreateCommand())
            {
                cmd.CommandText = "SELECT page_count * page_size FROM pragma_page_count(), pragma_page_size()";
                databaseSize = Convert.ToInt64(cmd.ExecuteScalar());
            }
            if (used > quotaBytes || databaseSize > quotaBytes - used)
                throw new InvalidOperationException($"Ruang backup tidak cukup ({FormatSize(used)} dari {FormatSize(quotaBytes)}). " +
                    "Backup terbaru dan file dalam masa retensi tetap disimpan. Pindahkan backup lama atau tambah kuota.");

            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder)) ?? "C:\\");
            if (drive.IsReady && drive.AvailableFreeSpace < databaseSize + 50L * 1024 * 1024)
                throw new IOException("Ruang disk untuk folder backup hampir habis.");

            var encrypt = !bool.TryParse(Read("backup.encrypt", "true"), out var encryptSetting) || encryptSetting;
            var autoEncryptLegacy = !bool.TryParse(Read("backup.auto_encrypt_legacy", "true"), out var autoSetting) || autoSetting;
            var target = Path.Combine(folder, $"pos-{DateTime.Now:yyyyMMdd-HHmmss}.db");
            if (File.Exists(target))
                target = Path.Combine(folder, $"pos-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.db");
            // With encryption enabled the plaintext snapshot stays in the private
            // application data folder. Only the encrypted container is staged in
            // the backup folder, so a crash never leaves a readable database there.
            staging = encrypt
                ? Path.Combine(AppPaths.DataDirectory, "backup-staging-" + Guid.NewGuid().ToString("N") + ".db")
                : target + ".partial-" + Guid.NewGuid().ToString("N");
            var snapshotUtc = _clock.GetUtcNow();
            using (var source = Db.Open())
            using (var destination = Db.OpenKeyed(staging, Db.DatabaseKeySql!, create: true))
            {
                source.BackupDatabase(destination);
            }
            var validation = new RestoreService().Validate(staging);
            if (!validation.IsValid) throw new InvalidOperationException("Backup tidak valid: " + validation.Message);

            var publishPath = staging;
            if (encrypt)
            {
                encryptedStaging = target + ".partial-" + Guid.NewGuid().ToString("N") + ".enc";
                BackupCrypto.EncryptFile(staging, encryptedStaging);
                var encryptedValidation = new RestoreService().Validate(encryptedStaging);
                if (!encryptedValidation.IsValid)
                    throw new InvalidOperationException("Backup terenkripsi tidak valid: " + encryptedValidation.Message);
                publishPath = encryptedStaging;
                // The plaintext staging file must not be counted or left behind once
                // the encrypted container has been verified.
                File.Delete(staging);
                staging = null;
            }

            // Account for growth during the snapshot and use the actual output size.
            used = GetFolderSize(folder) - new FileInfo(publishPath).Length;
            var actualSize = new FileInfo(publishPath).Length;
            if (used > quotaBytes || actualSize > quotaBytes - used)
                throw new IOException("Hasil backup melebihi kuota. Tambah kuota atau pindahkan backup lama.");
            File.Move(publishPath, target); // Never overwrite a previous recovery point.
            staging = null;
            encryptedStaging = null;
            published = target;
            pruned += PruneOldBackups(folder, retentionEnabled, retentionDays, target);
            used = GetFolderSize(folder);
            var percent = (double)used / quotaBytes * 100;
            var message = $"Backup tersimpan: {target}";
            var warning = percent >= 80;
            try
            {
                _settings.SetMany([("backup.last_date", _clock.GetLocalNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    ("backup.last_snapshot_utc", snapshotUtc.ToString("O", CultureInfo.InvariantCulture)),
                    ("backup.last_folder", BackupSchedule.NormalizeFolder(folder))]);
            }
            catch (Exception ex)
            {
                warning = true;
                AppLog.Error("backup", "Backup tersimpan tetapi status jadwal gagal disimpan", ex);
                message += "\nStatus jadwal backup gagal disimpan; backup berikutnya dapat dijalankan ulang.";
            }
            if (pruned > 0)
                message += $"\n{pruned:N0} backup lama dihapus sesuai retensi {retentionDays:N0} hari.";
            if (percent >= 80)
                message += $"\n\nPerhatian: ruang backup sudah terpakai {percent:N0}%. Pindahkan backup lama atau tambah kuota.";
            if (encrypt)
                message += "\nBackup dienkripsi AES-256-GCM. Salin backup.key bersama backup saat memulihkan di komputer lain.";
            if (autoEncryptLegacy && encrypt)
            {
                var legacy = EncryptLegacyBackups();
                if (legacy.Encrypted > 0)
                    message += $"\n{legacy.Encrypted:N0} backup lama otomatis dienkripsi.";
                if (legacy.Failed > 0)
                {
                    warning = true;
                    message += $"\n{legacy.Failed:N0} backup lama tidak valid/gagal dienkripsi; file tidak diubah.";
                }
            }
            var destinationResults = new List<BackupDestinationResult>();
            if (BackupDestinationsService.AutoCopyEnabled(_settings) &&
                BackupDestinationsService.GetDestinations(_settings).Count > 0)
            {
                try
                {
                    destinationResults = BackupDestinationsService.CopyToAll(_settings, target);
                    foreach (var copy in destinationResults)
                    {
                        message += $"\nSalin tujuan {(copy.Success ? "OK" : "GAGAL")} {copy.Folder}: {copy.Message}";
                        if (!copy.Success) warning = true;
                    }
                }
                catch (Exception ex)
                {
                    warning = true;
                    AppLog.Error("backup", "Salin backup ke tujuan tambahan gagal", ex);
                    message += "\nSalin backup ke tujuan tambahan gagal: " + ex.Message;
                }
            }
            Audit("backup.success", target + (pruned > 0 ? $" (retensi: {pruned} file lama dihapus)" : ""));
            return new BackupResult
            {
                Performed = true, Success = true, Warning = warning, Message = message,
                Destinations = destinationResults
            };
        }
        catch (Exception ex)
        {
            if (published is not null)
            {
                AppLog.Error("backup", "Backup tersimpan; pencatatan setelah backup gagal", ex);
                Audit("backup.success", published + " (pencatatan lanjutan gagal)");
                return new BackupResult { Performed = true, Success = true, Warning = true,
                    Message = $"Backup tersimpan: {published}\nPencatatan lanjutan gagal: {ex.Message}" };
            }
            AppLog.Error("backup", "Backup gagal", ex);
            Audit("backup.failed", ex.Message);
            return new BackupResult { Success = false, Warning = true, Message = "Backup gagal: " + ex.Message };
        }
        finally
        {
            if (staging is not null)
            {
                try { File.Delete(staging); }
                catch (Exception ex) { AppLog.Error("backup", "File backup parsial gagal dibersihkan", ex); }
            }
            if (encryptedStaging is not null)
            {
                try { File.Delete(encryptedStaging); }
                catch (Exception ex) { AppLog.Error("backup", "File backup terenkripsi parsial gagal dibersihkan", ex); }
            }
        }
    }

    private static DateTime? BackupDate(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (!name.StartsWith("pos-", StringComparison.Ordinal) ||
            (name.Length != 19 && (name.Length != 52 || name[19] != '-' ||
                !Guid.TryParseExact(name[20..], "N", out _)))) return null;
        return DateTime.TryParseExact(name.Substring(4, 15), "yyyyMMdd-HHmmss",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp) ? stamp : null;
    }

    private int PruneOldBackups(string folder, bool retentionEnabled, int retentionDays, string? currentFile = null)
    {
        if (!retentionEnabled) return 0;
        try
        {
            var files = Directory.GetFiles(folder, "pos-*.db")
                .Where(f => (File.GetAttributes(f) & FileAttributes.ReparsePoint) == 0)
                .Select(f => (Path: f, Date: BackupDate(f))).Where(f => f.Date.HasValue)
                .OrderByDescending(f => f.Date).ThenByDescending(f => File.GetLastWriteTimeUtc(f.Path)).ToArray();
            var protectedFile = currentFile ?? files.FirstOrDefault(f => new RestoreService().Validate(f.Path).IsValid).Path;
            if (protectedFile is null) return 0; // No validated recovery point: do not delete anything.
            var newest = files.FirstOrDefault().Path;
            var cutoff = DateTime.Today.AddDays(-retentionDays);
            var deleted = 0;
            foreach (var file in files)
            {
                if (file.Date >= cutoff || string.Equals(file.Path, protectedFile, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(file.Path, newest, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(file.Path); deleted++; }
                catch (Exception ex) { AppLog.Error("backup", "Retensi gagal menghapus " + file.Path, ex); }
            }
            return deleted;
        }
        catch (Exception ex)
        {
            AppLog.Error("backup", "Retensi backup gagal", ex);
            return 0;
        }
    }

    private static long QuotaBytes(long quota)
    {
        if (quota < 1 || quota > MaxQuotaGb)
            throw new InvalidOperationException($"Kuota backup harus 1 sampai {MaxQuotaGb} GB.");
        return quota * 1024L * 1024L * 1024L;
    }

    private void Audit(string action, string detail)
    {
        try
        {
            _settings.AddAudit(action, detail);
        }
        catch (Exception ex)
        {
            AppLog.Error("audit", $"Gagal menulis audit backup: {action}", ex);
        }
    }

    public (double Percent, long UsedBytes, long QuotaBytes) GetUsage()
    {
        var quota = Math.Clamp(_settings.BackupQuotaGb, 1, MaxQuotaGb) * 1024L * 1024L * 1024L;
        long used = 0;
        try
        {
            if (Directory.Exists(_settings.BackupFolder))
                used = GetFolderSize(_settings.BackupFolder);
        }
        catch { /* folder tidak dapat diakses */ }
        return (quota == 0 ? 0 : (double)used / quota * 100, used, quota);
    }

    public static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        var index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }
        return $"{value:N1} {units[index]}";
    }

    private static long GetFolderSize(string folder)
    {
        if (!Directory.Exists(folder)) return 0;
        return new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.TopDirectoryOnly)
            .Where(f => !f.Name.Contains(".partial-", StringComparison.OrdinalIgnoreCase) &&
                        !f.Name.Contains(".old-", StringComparison.OrdinalIgnoreCase) &&
                        !f.Name.Contains(".bak-", StringComparison.OrdinalIgnoreCase))
            .Sum(f => f.Length);
    }
}
