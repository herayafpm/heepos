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
    private static void TestRestore(SettingsRepository settings)
    {
        var backupFolder = Path.Combine(Path.GetTempPath(), "heepos-restore-" + Guid.NewGuid().ToString("N"));
        settings.BackupFolder = backupFolder;
        settings.BackupQuotaGb = 1;
        var backupResult = new BackupService(settings).BackupNow();
        Check("Backup untuk restore", backupResult.Success, backupResult.Message);

        var backupFile = Directory.Exists(backupFolder)
            ? Directory.GetFiles(backupFolder, "pos-*.db").OrderByDescending(f => f).FirstOrDefault()
            : null;
        Check("File backup restore tersedia", backupFile is not null, backupFile ?? "null");
        if (backupFile is null) return;

        var products = new ProductRepository();
        var marker = new Product
        {
            Barcode = "RESTORE-TEST",
            Name = "Produk Sebelum Restore",
            Unit = "pcs",
            CostPrice = 1000,
            SellPrice = 2000,
            Stock = 1
        };
        products.Save(marker);
        Check("Produk penanda dibuat", products.GetByBarcode(marker.Barcode) is not null, "tidak ada");

        var service = new RestoreService();
        var validation = service.Validate(backupFile);
        Check("Backup tervalidasi", validation.IsValid, validation.Message);
        Check("Metadata backup", validation.ProductCount >= 0 && validation.SaleCount >= 0,
            $"produk={validation.ProductCount} sales={validation.SaleCount}");

        var result = service.Restore(backupFile);
        Check("Restore database", result.Success, result.Message);
        Check("Data kembali ke backup", products.GetByBarcode(marker.Barcode) is null,
            "produk penanda masih ada");

        var badFile = Path.Combine(Path.GetTempPath(), "bukan-backup-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(badFile, "bukan database");
        Check("File bukan backup ditolak", !service.Validate(badFile).IsValid, "file teks diterima");
        File.Delete(badFile);
    }

    private static void TestRestoreValidation(string temp)
    {
        var original = Path.Combine(temp, "restore-valid-source.db");
        using (var source = Db.Open())
        using (var destination = Db.OpenKeyed(original, Db.DatabaseKeySql!, create: true))
        {
            source.BackupDatabase(destination);
        }
        string Candidate(string name, string sql)
        {
            var file = Path.Combine(temp, name + ".db");
            File.Copy(original, file);
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection(
                Db.BuildConnectionString(file, foreignKeys: false));
            conn.Open();
            Db.ApplyKey(conn, Db.DatabaseKeySql);
            using var cmd = conn.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
            return file;
        }
        var service = new RestoreService();
        var old = Path.Combine(temp, "restore-v2.db");
        LegacySchema.CreateFromDatabase(old, 2, AppPaths.DatabasePath);
        var before = UpdateService.ComputeSha256(old);
        var validation = service.Validate(old);
        Check("Backup v2 dimigrasi pada salinan tanpa mengubah sumber", validation.IsValid &&
            validation.SchemaVersion == 2 && UpdateService.ComputeSha256(old) == before, validation.Message);
        foreach (var pair in new[] {
            ("missing-table", "DROP TABLE member_sale_reversals"),
            ("missing-column", "ALTER TABLE products DROP COLUMN min_stock"),
            ("missing-unique", "DROP INDEX ix_suppliers_name"),
            ("orphan", "UPDATE sale_items SET sale_id=-999 WHERE id=(SELECT MIN(id) FROM sale_items)"),
            ("future-schema", "PRAGMA user_version=999"),
            ("unsafe-trigger", "CREATE TRIGGER unexpected AFTER UPDATE ON settings BEGIN DELETE FROM products; END"),
            ("wrong-version", "PRAGMA user_version=1") })
        {
            var candidate = Candidate(pair.Item1, pair.Item2);
            var activeHash = UpdateService.ComputeSha256(AppPaths.DatabasePath);
            var rejected = service.Validate(candidate);
            var result = service.Restore(candidate);
            Check("Backup tidak kompatibel ditolak sebelum data aktif berubah: " + pair.Item1,
                !rejected.IsValid && !result.Success &&
                UpdateService.ComputeSha256(AppPaths.DatabasePath) == activeHash, rejected.Message);
        }
        var minimal = Path.Combine(temp, "minimal-fake.db");
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + minimal))
        {
            conn.Open(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE products(id INTEGER); CREATE TABLE sales(created_at TEXT); CREATE TABLE sale_items(id INTEGER); CREATE TABLE settings(key TEXT,value TEXT); PRAGMA user_version=3";
            cmd.ExecuteNonQuery();
        }
        Check("Empat tabel saja bukan backup valid", !service.Validate(minimal).IsValid, "backup minimal");
        var migratedRestore = service.Restore(old);
        Check("Restore v2 memasang salinan yang sudah dimigrasi", migratedRestore.Success &&
            Db.GetSchemaVersion() == Db.CurrentSchemaVersion && UpdateService.ComputeSha256(old) == before,
            migratedRestore.Message);
    }

    private static void TestAtomicRestore(string temp)
    {
        var sourceFile = Path.Combine(temp, "restore-valid-source.db");
        var service = new RestoreService();
        using (var connection = Db.Open())
        {
            var result = service.Restore(sourceFile);
            Check("Restore ditolak ketika koneksi aplikasi terbuka", !result.Success &&
                result.Message.Contains("sedang dipakai"), result.Message);
        }
        using (var lockedFile = new FileStream(AppPaths.DatabasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var hash = UpdateService.ComputeSha256(AppPaths.DatabasePath);
            var result = service.Restore(sourceFile);
            Check("File terkunci menggagalkan restore tanpa menghapus database", !result.Success &&
                File.Exists(AppPaths.DatabasePath) && UpdateService.ComputeSha256(AppPaths.DatabasePath) == hash, result.Message);
        }
        var shell = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe"))
            ? "pwsh" : "powershell.exe";
        var childInfo = new System.Diagnostics.ProcessStartInfo(shell)
        { RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
        childInfo.ArgumentList.Add("-NoProfile"); childInfo.ArgumentList.Add("-Command");
        var lockPath = Path.Combine(AppPaths.DataDirectory, "database-access.lock").Replace("'", "''");
        childInfo.ArgumentList.Add("$handle=[IO.FileStream]::new('" + lockPath +
            "',[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None); [Console]::WriteLine('ready'); [Console]::ReadLine() | Out-Null; $handle.Dispose()");
        using (var child = System.Diagnostics.Process.Start(childInfo)!)
        {
            try
            {
                var ready = child.StandardOutput.ReadLineAsync();
                if (!ready.Wait(TimeSpan.FromSeconds(15)) || ready.Result != "ready")
                    throw new InvalidOperationException("Proses pengunci uji tidak siap.");
                var blocked = false;
                try { using var connection = Db.Open(); } catch (InvalidOperationException) { blocked = true; }
                Check("Proses lain mengunci akses database dan restore", blocked && !service.Restore(sourceFile).Success, "lease lintas proses");
            }
            finally
            {
                child.StandardInput.WriteLine("stop");
                if (!child.WaitForExit(5000)) { child.Kill(); child.WaitForExit(); }
            }
        }
        var products = new ProductRepository();
        var marker = new Product { Barcode = "ATOMIC-RESTORE", Name = "Marker atomik", SellPrice = 1_000, Stock = 1 };
        products.Save(marker);
        var restored = service.Restore(sourceFile);
        Check("Restore atomik memasang backup dan menyimpan database lama", restored.Success &&
            products.GetByBarcode(marker.Barcode) is null &&
            service.Validate(Path.Combine(restored.BackupFolder, "pos.db")).IsValid, restored.Message);
        using var old = Db.OpenFile(Path.Combine(restored.BackupFolder, "pos.db"), readWrite: false);
        using var cmd = old.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM products WHERE barcode='ATOMIC-RESTORE'";
        Check("Backup atomik mempertahankan data tepat sebelum restore", Convert.ToInt64(cmd.ExecuteScalar()) == 1, "marker lama");
        Check("File staging dibersihkan", Directory.GetFiles(AppPaths.DataDirectory, "restore-*.tmp").Length == 0, "staging");
        var infoPath = Path.Combine(AppPaths.DataDirectory, "restore-info.txt");
        var savedInfo = Path.Combine(temp, "restore-info-saved.txt");
        File.Move(infoPath, savedInfo);
        Directory.CreateDirectory(infoPath);
        try
        {
            var result = service.Restore(sourceFile);
            Check("Gagal menulis metadata setelah commit tidak membatalkan restore", result.Success &&
                Db.CheckIntegrity().Ok, result.Message);
        }
        finally
        {
            Directory.Delete(infoPath);
            File.Move(savedInfo, infoPath);
        }
    }

    private static void TestInstallerRestoreCommand(string temp)
    {
        var source = Path.Combine(temp, "backup dengan spasi.db");
        File.Copy(Path.Combine(temp, "restore-valid-source.db"), source);
        var reportDirectory = Path.Combine(Path.GetTempPath(), "heepos-smoke-report-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportDirectory);
        var report = Path.Combine(reportDirectory, "hasil restore.txt");
        try
        {
            var hash = UpdateService.ComputeSha256(source);
            Check("Perintah installer memvalidasi backup dengan spasi", RestoreCommand.Run(new[] {
                "validate", source, AppPaths.DataDirectory, report }) == 0 && File.ReadAllText(report).Contains("valid") &&
                UpdateService.ComputeSha256(source) == hash, "validate CLI");
            var activeHash = UpdateService.ComputeSha256(AppPaths.DatabasePath);
            Check("Perintah installer menolak input tidak valid", RestoreCommand.Run(new[] {
                "restore", Path.Combine(temp, "missing-table.db"), AppPaths.DataDirectory, report }) == 1 &&
                UpdateService.ComputeSha256(AppPaths.DatabasePath) == activeHash, File.ReadAllText(report));
            Check("Perintah installer memakai restore atomik yang sama", RestoreCommand.Run(new[] {
                "restore", source, AppPaths.DataDirectory, report }) == 0 && Db.CheckIntegrity().Ok &&
                File.ReadAllText(report).Contains("Cadangan data lama:"), "restore CLI");
            Check("Argumen CLI salah ditolak", RestoreCommand.Run(new[] { "restore" }) == 2 &&
                RestoreCommand.Run(new[] { "validate", "relative.db", AppPaths.DataDirectory, report }) == 2, "argumen CLI");
            Check("Laporan di folder data ditolak", RestoreCommand.Run(new[] {
                "validate", source, AppPaths.DataDirectory, Path.Combine(AppPaths.DataDirectory, "laporan.txt") }) == 2, "laporan data");
        }
        finally
        {
            try { if (Directory.Exists(reportDirectory)) Directory.Delete(reportDirectory, true); } catch (IOException) { }
        }
    }

    private static void TestRestoreRequiresRestart(string temp)
    {
        var result = new RestoreService().Restore(Path.Combine(temp, "restore-valid-source.db"), stopDatabaseAccess: true);
        var blocked = false;
        try { using var connection = Db.Open(); } catch (InvalidOperationException) { blocked = true; }
        Check("Restore UI menghentikan akses database sampai restart", result.Success && blocked && DatabaseAccess.RestartRequired,
            result.Message);
    }

}
