using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Documents;
using System.Windows.Media.Imaging;
using ClosedXML.Excel;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using HeePOS.ViewModels;

namespace SmokeTest;

internal static partial class Program
{
    // Dipindahkan dari Program.cs agar tiap domain test berdiri sendiri.
    private static void TestAtomicSettings(SettingsRepository settings)
    {
        settings.SetMany([("atomic.first", "old"), ("atomic.second", "old")]);
        void Sql(string sql)
        {
            using var conn = Db.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = sql; cmd.ExecuteNonQuery();
        }
        Sql("CREATE TRIGGER reject_setting BEFORE UPDATE ON settings WHEN NEW.key='atomic.second' BEGIN SELECT RAISE(ABORT,'injected setting failure'); END");
        var failed = false;
        try { settings.SetMany([("atomic.first", "new"), ("atomic.second", "new")], "atomic rollback"); }
        catch (Microsoft.Data.Sqlite.SqliteException) { failed = true; }
        finally { Sql("DROP TRIGGER reject_setting"); }
        var reloaded = new SettingsRepository();
        Check("Settings batch rollback database dan cache", failed && settings.Get("atomic.first") == "old" &&
            settings.Get("atomic.second") == "old" && reloaded.Get("atomic.first") == "old" &&
            reloaded.Get("atomic.second") == "old", "rollback batch");
        Sql("CREATE TRIGGER reject_audit BEFORE INSERT ON audit_logs BEGIN SELECT RAISE(ABORT,'injected audit failure'); END");
        failed = false;
        try { settings.SetMany([("atomic.first", "audit-failed")], "audit rollback"); }
        catch (Microsoft.Data.Sqlite.SqliteException) { failed = true; }
        finally { Sql("DROP TRIGGER reject_audit"); }
        Check("Audit gagal membatalkan settings dan cache", failed && settings.Get("atomic.first") == "old" &&
            new SettingsRepository().Get("atomic.first") == "old", "audit rollback");
        Sql("CREATE TRIGGER reject_single BEFORE UPDATE ON settings WHEN NEW.key='atomic.first' BEGIN SELECT RAISE(ABORT,'injected single failure'); END");
        failed = false;
        try { settings.Set("atomic.first", "single-failed"); }
        catch (Microsoft.Data.Sqlite.SqliteException) { failed = true; }
        finally { Sql("DROP TRIGGER reject_single"); }
        Check("Set tunggal gagal tidak mencemari cache", failed && settings.Get("atomic.first") == "old", "cache unchanged");
        settings.SetMany([("atomic.first", "committed"), ("atomic.second", 1.25m)], "atomic committed");
        Check("Settings batch commit memakai kultur invariant", settings.Get("atomic.first") == "committed" &&
            new SettingsRepository().Get("atomic.second") == "1.25" &&
            settings.GetAuditLogs().Any(a => a.Detail.Contains("atomic committed")), "commit + audit");
        Parallel.For(0, 24, i =>
        {
            settings.Set("parallel." + i, i);
            if (settings.GetLong("parallel." + i) != i) throw new InvalidOperationException("cache race");
        });
        Check("Cache settings aman saat baca/tulis serentak", new SettingsRepository().GetLong("parallel.23") == 23, "parallel cache");
    }

    private static void TestBackupQuota(SettingsRepository settings)
    {
        var folder = Path.Combine(AppPaths.DataDirectory, "backup-quota-tests");
        Directory.CreateDirectory(folder);
        settings.SetMany([("backup.folder", folder), ("backup.quota_gb", 1),
            ("backup.retention_enabled", true), ("backup.retention_days", 30), ("backup.last_date", "")]);
        var service = new BackupService(settings);
        var first = service.BackupNow();
        Check("Backup diterbitkan hanya setelah validasi", first.Success && Directory.GetFiles(folder, "pos-*.db").All(
            f => new RestoreService().Validate(f).IsValid), first.Message);
        var current = Directory.GetFiles(folder, "pos-*.db").Single();
        var recovery = Path.Combine(folder, "pos-20010101-120000.db");
        File.Move(current, recovery);
        var newestCorrupt = Path.Combine(folder, "pos-20020101-120000.db");
        File.WriteAllText(newestCorrupt, "corrupt newest backup");
        var unrelated = Path.Combine(folder, "pos-custom.db");
        File.WriteAllText(unrelated, "leave unrelated file alone");
        var filler = Path.Combine(folder, "pos-20000101-120000.db");
        var blocker = Path.Combine(folder, "unrelated-large.bin");
        try
        {
            using (var stream = File.Create(filler)) stream.SetLength(1024L * 1024 * 1024);
            settings.BackupRetentionEnabled = false;
            settings.BackupLastDate = "";
            var denied = service.BackupNow();
            Check("Kuota penuh tanpa retensi tidak menghapus backup", !denied.Success && File.Exists(filler) &&
                File.Exists(recovery) && settings.BackupLastDate == "", denied.Message);
            settings.BackupRetentionEnabled = true;
            File.Move(filler, blocker);
            File.WriteAllText(filler, "expired backup");
            var stillFull = service.BackupNow();
            Check("Retensi melindungi recovery point saat backup baru gagal", !stillFull.Success &&
                !File.Exists(filler) && File.Exists(recovery) && File.Exists(newestCorrupt) && File.Exists(blocker), stillFull.Message);
            File.Delete(blocker);
            using (var stream = File.Create(filler)) stream.SetLength(1024L * 1024 * 1024);
            var recovered = service.BackupNow();
            Check("Retensi membebaskan kuota sebelum backup", recovered.Success && !File.Exists(filler), recovered.Message);
            Check("Retensi sesudah backup menyimpan pengganti valid dan file asing", File.Exists(unrelated) &&
                Directory.GetFiles(folder, "pos-*.db").Any(f => new RestoreService().Validate(f).IsValid), "valid replacement");
            var count = Directory.GetFiles(folder, "pos-*.db").Length;
            Check("Backup berulang tidak menimpa file lama", service.BackupNow().Success &&
                Directory.GetFiles(folder, "pos-*.db").Length == count + 1, "unique target");
            Check("File backup parsial dibersihkan", Directory.GetFiles(folder, "*.partial-*").Length == 0, "staging cleanup");
        }
        finally
        {
            if (File.Exists(filler)) File.Delete(filler);
            if (File.Exists(blocker)) File.Delete(blocker);
        }

        var invalidFolder = Path.Combine(folder, "invalid-only");
        Directory.CreateDirectory(invalidFolder);
        settings.BackupFolder = invalidFolder;
        var invalid = Path.Combine(invalidFolder, "pos-20000101-120000.db");
        File.WriteAllText(invalid, "invalid backup");
        // Invalid backups must not authorize pruning before a valid replacement exists.
        var invalidFiller = Path.Combine(invalidFolder, "unrelated.bin");
        try
        {
            using (var stream = File.Create(invalidFiller)) stream.SetLength(1024L * 1024 * 1024);
            var result = service.BackupNow();
            Check("Tanpa recovery point valid retensi tidak menghapus data", !result.Success && File.Exists(invalid), result.Message);
        }
        finally { File.Delete(invalidFiller); }
        settings.BackupQuotaGb = long.MaxValue;
        var overflow = service.BackupNow();
        Check("Kuota tidak valid ditolak tanpa overflow", !overflow.Success && overflow.Message.Contains("Kuota"), overflow.Message);
        settings.SetMany([("backup.folder", Path.Combine(AppPaths.DataDirectory, "backup")),
            ("backup.quota_gb", 1), ("backup.retention_enabled", false), ("backup.last_date", "")]);
    }

    private static void TestBackgroundBackup(SettingsRepository settings)
    {
        var folder = Path.Combine(AppPaths.DataDirectory, "async-backup");
        settings.SetMany([("backup.folder", folder), ("backup.quota_gb", 1), ("backup.last_date", ""),
            ("backup.retention_enabled", false)]);
        using var scheduler = new BackupScheduler(new BackupService(settings), settings);
        var dispatcherThread = Environment.CurrentManagedThreadId;
        var frame = new System.Windows.Threading.DispatcherFrame(); var notifiedOnUi = false;
        scheduler.BackupCompleted += result => { notifiedOnUi = result.Success && Environment.CurrentManagedThreadId == dispatcherThread; frame.Continue = false; };
        var first = scheduler.CheckNowAsync(); var second = scheduler.CheckNowAsync();
        Task.WaitAll(first, second);
        var timeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timeout.Tick += (_, _) => frame.Continue = false;
        timeout.Start(); System.Windows.Threading.Dispatcher.PushFrame(frame); timeout.Stop();
        Check("Backup otomatis melapor kembali pada dispatcher UI", first.Result.Success && notifiedOnUi, "background backup event");
        scheduler.RunOnExit();
        Check("Permintaan backup serentak dan keluar tidak menggandakan snapshot", Directory.GetFiles(folder, "pos-*.db").Length == 1 &&
            settings.BackupLastDate == DateTime.Today.ToString("yyyy-MM-dd"), "deduplicated automatic backup");
        Check("Backup otomatis hasil worker tetap valid", new RestoreService().Validate(Directory.GetFiles(folder, "pos-*.db").Single()).IsValid, "valid background backup");
    }

    private static void TestBackup(SettingsRepository settings)
    {
        var backup = new BackupService(settings);
        var result = backup.BackupNow();
        Check("Backup berhasil", result.Success, result.Message);
        var files = Directory.Exists(settings.BackupFolder)
            ? Directory.GetFiles(settings.BackupFolder, "pos-*.db")
            : Array.Empty<string>();
        Check("File backup ada", files.Length >= 1, files.Length.ToString());
    }

    private static void TestBackupScheduler(SettingsRepository settings)
    {
        var folder = Path.Combine(Path.GetTempPath(), "heepos-sched-" + Guid.NewGuid().ToString("N"));
        settings.BackupFolder = folder;
        settings.BackupQuotaGb = 1;
        settings.BackupLastDate = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd");

        using var scheduler = new BackupScheduler(new BackupService(settings), settings);
        scheduler.RunOnExit();

        var files = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "pos-*.db")
            : Array.Empty<string>();
        Check("Backup saat keluar", files.Length == 1, $"jumlah={files.Length}");
        Check("Tanggal backup tercatat",
            settings.BackupLastDate == DateTime.Today.ToString("yyyy-MM-dd"),
            settings.BackupLastDate);

        scheduler.RunOnExit();
        files = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "pos-*.db")
            : Array.Empty<string>();
        Check("Backup keluar tidak dobel", files.Length == 1, $"jumlah={files.Length}");

        var check = scheduler.CheckNow();
        Check("Scheduler tidak backup ulang", !check.Performed && check.Success,
            $"performed={check.Performed} success={check.Success}");
    }

    private static void TestBackupIntervals(SettingsRepository settings)
    {
        var keys = new[] { "backup.folder", "backup.quota_gb", "backup.retention_enabled", "backup.retention_days", "backup.interval_minutes",
            "backup.last_date", "backup.last_snapshot_utc", "backup.last_folder" };
        var snapshot = settings.GetSnapshot(refresh: true);
        var original = keys.Select(k => (k, (object)(snapshot.TryGetValue(k, out var value) ? value : k == "backup.interval_minutes" ? "1440" : ""))).ToArray();
        var folder = Path.Combine(AppPaths.DataDirectory, "interval-backup");
        var secondFolder = Path.Combine(AppPaths.DataDirectory, "interval-backup-new");
        var clock = new BackupTestClock(new DateTimeOffset(2026, 11, 9, 8, 0, 0, TimeSpan.Zero));
        try
        {
            settings.SetMany([("backup.folder", folder), ("backup.quota_gb", 1), ("backup.retention_enabled", false), ("backup.interval_minutes", 60)]);
            var service = new BackupService(settings, clock);
            var first = service.RunScheduledBackupIfNeeded();
            Check("Jadwal baru membuat baseline snapshot UTC", first.Success && first.Performed &&
                DateTimeOffset.Parse(settings.Get("backup.last_snapshot_utc"), CultureInfo.InvariantCulture) == clock.Now, first.Message);
            Check("Jadwal tidak menggandakan backup sebelum interval", !service.RunScheduledBackupIfNeeded().Performed, "skip within interval");
            clock.Now += TimeSpan.FromMinutes(60) - TimeSpan.FromSeconds(1);
            Check("Backup belum due satu detik sebelum interval", !service.RunScheduledBackupIfNeeded().Performed, "interval lower bound");
            clock.Now += TimeSpan.FromSeconds(1);
            Check("Backup due tepat pada batas interval", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true }, "interval boundary");
            var reopened = new BackupService(new SettingsRepository(), clock);
            Check("Restart membaca waktu snapshot yang persisten", !reopened.RunScheduledBackupIfNeeded().Performed, "persistent schedule");
            clock.Now += TimeSpan.FromMinutes(60);
            var concurrentServices = new[] { new BackupService(new SettingsRepository(), clock), new BackupService(new SettingsRepository(), clock) };
            using (var gate = new ManualResetEventSlim(false))
            {
                var requests = concurrentServices.Select(svc => Task.Run(() => { gate.Wait(); return svc.RunScheduledBackupIfNeeded(); })).ToArray();
                var countBefore = Directory.GetFiles(folder, "pos-*.db").Length;
                gate.Set(); Task.WaitAll(requests);
                Check("Dua service dengan cache lama hanya membuat satu snapshot due", requests.All(t => t.Result.Success) &&
                    requests.Count(t => t.Result.Performed) == 1 && Directory.GetFiles(folder, "pos-*.db").Length == countBefore + 1, "fresh persisted deduplication");
            }
            new SettingsRepository().BackupIntervalMinutes = 15;
            clock.Now += TimeSpan.FromMinutes(15);
            Check("Perubahan interval dari instance lain langsung terbaca", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true } &&
                settings.BackupIntervalMinutes == 15, "refreshed schedule settings");
            clock.Now += TimeSpan.FromMinutes(5); var manual = service.BackupNow();
            Check("Backup manual menetapkan baseline interval baru", manual.Success && !service.RunScheduledBackupIfNeeded().Performed, manual.Message);
            clock.Now += TimeSpan.FromMinutes(15);
            Check("Interval pendek dapat membuat lebih dari satu backup sehari", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true } &&
                Directory.GetFiles(folder, "pos-*.db").Length >= 4, "multiple daily snapshots");
            new SettingsRepository().BackupFolder = secondFolder;
            var reset = new SettingsRepository();
            Check("Folder baru menghapus penanda jadwal lama secara atomik", reset.Get("backup.last_snapshot_utc") == "" && reset.BackupLastDate == "", "folder schedule reset");
            Check("Folder baru segera mendapat snapshot tanpa menunggu interval", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true } &&
                Directory.GetFiles(secondFolder, "pos-*.db").Length == 1, "new folder baseline");
            clock.Now += TimeSpan.FromMinutes(15);
            using (var conn = Db.Open()) using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE settings SET value='invalid' WHERE key='backup.interval_minutes'"; cmd.ExecuteNonQuery();
            }
            var stamp = settings.Get("backup.last_snapshot_utc"); var invalid = service.RunScheduledBackupIfNeeded();
            Check("Jadwal korup gagal jelas tanpa menggeser timestamp", !invalid.Success && invalid.Message.Contains("Interval") &&
                settings.Get("backup.last_snapshot_utc") == stamp, invalid.Message);
            settings.BackupIntervalMinutes = 15;
            Check("Perbaikan konfigurasi mencoba ulang jadwal yang sudah due", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true }, "retry due snapshot");
            clock.Now += TimeSpan.FromMinutes(15);
            var priorStamp = settings.Get("backup.last_snapshot_utc");
            var priorCount = Directory.GetFiles(secondFolder, "pos-*.db").Length;
            using (var conn = Db.Open()) using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "CREATE TRIGGER unsupported_backup_trigger AFTER INSERT ON audit_logs BEGIN SELECT 1; END"; cmd.ExecuteNonQuery();
            }
            BackupResult invalidSnapshot;
            try { invalidSnapshot = service.RunScheduledBackupIfNeeded(); }
            finally
            {
                using var conn = Db.Open(); using var cmd = conn.CreateCommand();
                cmd.CommandText = "DROP TRIGGER unsupported_backup_trigger"; cmd.ExecuteNonQuery();
            }
            Check("Snapshot gagal validasi tidak menggeser jadwal sukses", !invalidSnapshot.Success && settings.Get("backup.last_snapshot_utc") == priorStamp &&
                Directory.GetFiles(secondFolder, "pos-*.db").Length == priorCount, "snapshot failure keeps schedule");
            Check("Snapshot gagal dapat dicoba ulang tanpa menunggu interval", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true } &&
                Directory.GetFiles(secondFolder, "*.partial-*").Length == 0, "validation retry");
            var blockedPath = Path.Combine(AppPaths.DataDirectory, "backup-path-is-file"); File.WriteAllText(blockedPath, "not a folder");
            settings.BackupFolder = blockedPath;
            var failed = service.RunScheduledBackupIfNeeded();
            Check("Backup gagal tidak ditandai sudah berhasil", !failed.Success && settings.Get("backup.last_snapshot_utc") == "", failed.Message);
            settings.BackupFolder = secondFolder;
            Check("Folder diperbaiki dapat dicoba ulang langsung", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true }, "folder retry");
            clock.Now -= TimeSpan.FromHours(1);
            Check("Jam mundur tidak menunda backup tanpa batas", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true }, "clock rollback");
            settings.Set("backup.last_snapshot_utc", "malformed");
            Check("Timestamp rusak membuat baseline aman yang baru", service.RunScheduledBackupIfNeeded() is { Success: true, Performed: true }, "invalid timestamp");

            clock.Now += TimeSpan.FromMinutes(15);
            var beforeExit = Directory.GetFiles(secondFolder, "pos-*.db").Length;
            using (var exitScheduler = new BackupScheduler(service, settings)) exitScheduler.RunOnExit();
            Check("Keluar aplikasi memeriksa interval meski sudah backup pada hari yang sama", Directory.GetFiles(secondFolder, "pos-*.db").Length == beforeExit + 1,
                "exit interval schedule");

            var legacy = new Dictionary<string, string> { ["backup.folder"] = folder,
                ["backup.last_date"] = clock.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            Check("Data lama tetap memakai harian sebelum baseline presisi", !BackupSchedule.IsDue(legacy, clock.Now, TimeZoneInfo.Utc) &&
                BackupSchedule.IsDue(legacy, clock.Now.AddDays(1), TimeZoneInfo.Utc), "legacy date compatibility");
            legacy["backup.interval_minutes"] = "15";
            Check("Interval pendek pada data lama meminta baseline segera", BackupSchedule.IsDue(legacy, clock.Now, TimeZoneInfo.Utc), "legacy shorter interval");
            legacy.Remove("backup.interval_minutes"); legacy["backup.last_snapshot_utc"] = clock.Now.ToString("O", CultureInfo.InvariantCulture);
            legacy["backup.last_folder"] = folder.ToUpperInvariant() + Path.DirectorySeparatorChar;
            Check("Default 24 jam memakai UTC dan normalisasi folder", !BackupSchedule.IsDue(legacy, clock.Now.AddHours(24).AddSeconds(-1), TimeZoneInfo.Utc) &&
                BackupSchedule.IsDue(legacy, clock.Now.AddHours(24), TimeZoneInfo.Utc), "24-hour rolling schedule");
            Check("Backup jadwal interval tetap lolos validasi restore", new RestoreService().Validate(Directory.GetFiles(secondFolder, "pos-*.db").Last()).IsValid,
                "valid scheduled backup");
        }
        finally
        {
            settings.SetMany(original.Where(v => v.k is not ("backup.last_date" or "backup.last_snapshot_utc" or "backup.last_folder")).ToArray());
            settings.SetMany(original.Where(v => v.k is "backup.last_date" or "backup.last_snapshot_utc" or "backup.last_folder").ToArray());
        }
    }

    private static void TestBackupRetention(SettingsRepository settings)
    {
        var folder = Path.Combine(Path.GetTempPath(), "heepos-retention-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        settings.BackupFolder = folder;
        settings.BackupQuotaGb = 5;
        settings.BackupRetentionEnabled = true;
        settings.BackupRetentionDays = 30;

        var oldFile = Path.Combine(folder, "pos-20200101-120000.db");
        File.WriteAllText(oldFile, "backup lama");
        var recentDate = DateTime.Today.AddDays(-5);
        var recentFile = Path.Combine(folder, $"pos-{recentDate:yyyyMMdd}-120000.db");
        File.WriteAllText(recentFile, "backup baru");

        var result = new BackupService(settings).BackupNow();
        Check("Backup dengan retensi berhasil", result.Success, result.Message);
        Check("Backup lama dihapus", !File.Exists(oldFile), "masih ada");
        Check("Backup dalam batas retensi disimpan", File.Exists(recentFile), "terhapus");
        Check("Pesan retensi backup", result.Message.Contains("backup lama dihapus"), result.Message);

        settings.BackupRetentionEnabled = false;
    }

}
