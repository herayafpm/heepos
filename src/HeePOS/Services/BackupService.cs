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
}

public sealed class BackupService
{
    private readonly SettingsRepository _settings;

    public BackupService(SettingsRepository settings) => _settings = settings;

    public BackupResult RunDailyBackupIfNeeded()
    {
        if (_settings.BackupLastDate == DateTime.Today.ToString("yyyy-MM-dd"))
            return new BackupResult { Performed = false, Success = true };

        return BackupNow();
    }

    public BackupResult BackupNow()
    {
        try
        {
            var folder = _settings.BackupFolder;
            if (string.IsNullOrWhiteSpace(folder))
                return new BackupResult { Performed = false, Success = false, Message = "Folder backup belum diatur." };

            Directory.CreateDirectory(folder);

            var quotaBytes = Math.Max(1, _settings.BackupQuotaGb) * 1024L * 1024L * 1024L;
            var used = GetFolderSize(folder);
            var databaseSize = new FileInfo(AppPaths.DatabasePath).Length;
            var warning = false;

            if (used + databaseSize > quotaBytes)
            {
                const string quotaMessage = "Ruang backup hampir penuh. Hapus atau pindahkan file backup lama, lalu backup ulang.";
                Audit("backup.failed", quotaMessage);
                return new BackupResult
                {
                    Performed = false,
                    Success = false,
                    Warning = true,
                    Message = $"Ruang backup hampir penuh ({FormatSize(used)} dari {FormatSize(quotaBytes)}). " +
                              "Hapus atau pindahkan file backup lama, lalu backup ulang."
                };
            }

            if (used >= quotaBytes * 0.8m) warning = true;

            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder)) ?? "C:\\");
            if (drive.IsReady && drive.AvailableFreeSpace < databaseSize + 50L * 1024 * 1024)
            {
                const string diskMessage = "Ruang disk untuk folder backup hampir habis.";
                Audit("backup.failed", diskMessage);
                return new BackupResult
                {
                    Performed = false,
                    Success = false,
                    Warning = true,
                    Message = $"Ruang disk untuk folder backup hampir habis. Tersedia {FormatSize(drive.AvailableFreeSpace)}."
                };
            }

            var target = Path.Combine(folder, $"pos-{DateTime.Now:yyyyMMdd-HHmmss}.db");

            using (var source = Db.Open())
            using (var destination = new SqliteConnection($"Data Source={target};Pooling=False"))
            {
                destination.Open();
                source.BackupDatabase(destination);
            }

            _settings.BackupLastDate = DateTime.Today.ToString("yyyy-MM-dd");
            var pruned = PruneOldBackups(folder, target);

            var percent = quotaBytes == 0 ? 0 : (double)(used + databaseSize) / quotaBytes * 100;
            var message = $"Backup tersimpan: {target}";
            if (pruned > 0)
                message += $"\n{pruned:N0} backup lama dihapus sesuai retensi {_settings.BackupRetentionDays:N0} hari.";
            if (warning || percent >= 80)
            {
                message += $"\n\nPerhatian: ruang backup sudah terpakai {percent:N0}% dari batas " +
                           $"{_settings.BackupQuotaGb:N0} GB. Hapus atau pindahkan backup lama.";
            }

            Audit("backup.success", target +
                (pruned > 0 ? $" (retensi: {pruned} file lama dihapus)" : ""));

            return new BackupResult
            {
                Performed = true,
                Success = true,
                Warning = warning || percent >= 80,
                Message = message
            };
        }
        catch (Exception ex)
        {
            AppLog.Error("backup", "Backup gagal", ex);
            Audit("backup.failed", ex.Message);
            return new BackupResult
            {
                Performed = false,
                Success = false,
                Warning = true,
                Message = "Backup gagal: " + ex.Message
            };
        }
    }

    private int PruneOldBackups(string folder, string currentFile)
    {
        if (!_settings.BackupRetentionEnabled) return 0;

        var days = Math.Clamp(_settings.BackupRetentionDays, 1, 3650);
        var cutoff = DateTime.Now.Date.AddDays(-days);
        var deleted = 0;
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(folder, "pos-*.db");
        }
        catch
        {
            return 0;
        }

        foreach (var file in files)
        {
            if (string.Equals(file, currentFile, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var stamp = DateTime.MinValue;
                var parsed = name.Length == 19 &&
                             DateTime.TryParseExact(name.Substring(4), "yyyyMMdd-HHmmss",
                                 CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp);
                var created = parsed ? stamp : File.GetLastWriteTime(file);
                if (created >= cutoff) continue;
                File.Delete(file);
                deleted++;
            }
            catch
            {
                // File sedang dipakai atau tidak dapat dihapus; biarkan untuk percobaan berikutnya.
            }
        }
        return deleted;
    }

    private void Audit(string action, string detail)
    {
        try
        {
            _settings.AddAudit(action, detail);
        }
        catch
        {
            // Audit tidak boleh menggagalkan backup.
        }
    }

    public (double Percent, long UsedBytes, long QuotaBytes) GetUsage()
    {
        var quota = Math.Max(1, _settings.BackupQuotaGb) * 1024L * 1024L * 1024L;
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
            .Sum(f => f.Length);
    }
}
