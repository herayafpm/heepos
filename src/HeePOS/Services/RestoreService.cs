using System.IO;
using Microsoft.Data.Sqlite;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

public sealed class RestoreValidation
{
    public bool IsValid { get; init; }
    public string Message { get; init; } = "";
    public string StoreName { get; init; } = "";
    public int ProductCount { get; init; }
    public int SaleCount { get; init; }
    public DateTime? LastSale { get; init; }
    public int SchemaVersion { get; init; }
}

public sealed class RestoreResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    public string BackupFolder { get; init; } = "";
}

/// <summary>Validasi dan pemulihan database dari file backup saat aplikasi berjalan.</summary>
public sealed class RestoreService
{
    public RestoreValidation Validate(string path, string? keyPath = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new RestoreValidation { IsValid = false, Message = "File backup tidak ditemukan." };

        var tempPath = Path.Combine(Path.GetTempPath(),
            "heepos-validate-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            if (BackupCrypto.IsEncrypted(path))
                BackupCrypto.DecryptToFile(path, tempPath, keyPath);
            else
                File.Copy(path, tempPath, true);
            return ValidateCore(tempPath);
        }
        catch (Exception ex)
        {
            return new RestoreValidation { IsValid = false, Message = "Backup tidak dapat dibaca: " + ex.Message };
        }
        finally
        {
            DeleteIfExists(tempPath);
            DeleteIfExists(tempPath + "-wal");
            DeleteIfExists(tempPath + "-shm");
        }
    }

    private RestoreValidation ValidateCore(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return new RestoreValidation { IsValid = false, Message = "File backup tidak ditemukan." };

            if (!HasSqliteHeader(path))
                return new RestoreValidation { IsValid = false, Message = "File bukan database SQLite yang valid." };

            using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
            conn.Open();

            using (var integrity = conn.CreateCommand())
            {
                integrity.CommandText = "PRAGMA integrity_check";
                var result = integrity.ExecuteScalar()?.ToString() ?? "";
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                    return new RestoreValidation
                    {
                        IsValid = false,
                        Message = "Pemeriksaan integritas backup gagal: " + result
                    };
            }

            int version;
            using (var versionCmd = conn.CreateCommand())
            {
                versionCmd.CommandText = "PRAGMA user_version";
                version = Convert.ToInt32(versionCmd.ExecuteScalar() ?? 0);
            }

            if (version > Db.CurrentSchemaVersion)
                return new RestoreValidation
                {
                    IsValid = false,
                    Message = $"Backup menggunakan skema versi {version}, lebih baru dari aplikasi ini " +
                              $"(versi {Db.CurrentSchemaVersion}). Perbarui aplikasi terlebih dahulu."
                };

            Db.PrepareBackup(conn);

            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var tableCmd = conn.CreateCommand())
            {
                tableCmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table'";
                using var reader = tableCmd.ExecuteReader();
                while (reader.Read()) tables.Add(reader.GetString(0));
            }

            foreach (var required in new[] { "products", "sales", "sale_items", "settings" })
            {
                if (!tables.Contains(required))
                    return new RestoreValidation
                    {
                        IsValid = false,
                        Message = $"File bukan backup HeePOS: tabel \"{required}\" tidak ditemukan."
                    };
            }

            var storeName = "";
            using (var storeCmd = conn.CreateCommand())
            {
                storeCmd.CommandText = "SELECT value FROM settings WHERE key = 'store.name' LIMIT 1";
                storeName = storeCmd.ExecuteScalar()?.ToString() ?? "";
            }

            var products = Count(conn, "products");
            var sales = Count(conn, "sales");
            DateTime? lastSale = null;
            using (var lastCmd = conn.CreateCommand())
            {
                lastCmd.CommandText = "SELECT MAX(created_at) FROM sales";
                var value = lastCmd.ExecuteScalar()?.ToString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    var parsed = Db.ParseDate(value);
                    if (parsed > DateTime.MinValue) lastSale = parsed;
                }
            }

            return new RestoreValidation
            {
                IsValid = true,
                Message = "Backup valid.",
                StoreName = string.IsNullOrWhiteSpace(storeName) ? "(tanpa nama)" : storeName,
                ProductCount = products,
                SaleCount = sales,
                LastSale = lastSale,
                SchemaVersion = version
            };
        }
        catch (Exception ex)
        {
            return new RestoreValidation
            {
                IsValid = false,
                Message = "Backup tidak dapat dibaca: " + ex.Message
            };
        }
    }

    public RestoreResult Restore(string path, bool stopDatabaseAccess = false, string? keyPath = null)
    {
        var dataDir = AppPaths.DataDirectory;
        var tempFile = Path.Combine(dataDir, "restore-" + Guid.NewGuid().ToString("N") + ".tmp");
        var databasePath = AppPaths.DatabasePath;
        var backupFolder = "";
        try
        {
            Directory.CreateDirectory(dataDir);
            if (BackupCrypto.IsEncrypted(path))
                BackupCrypto.DecryptToFile(path, tempFile, keyPath);
            else
                File.Copy(path, tempFile, false);
            File.SetAttributes(tempFile, FileAttributes.Normal);
            var validation = ValidateCore(tempFile);
            if (!validation.IsValid) throw new InvalidOperationException(validation.Message);

            // All connections opened through Db hold a shared file lease. The exclusive
            // lease rejects concurrent users and stays held through the atomic replacement.
            using var access = DatabaseAccess.Acquire(exclusive: true);
            using (var staged = OpenFile(tempFile))
            {
                using var cmd = staged.CreateCommand();
                cmd.CommandText = "PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL;";
                cmd.ExecuteNonQuery();
                cmd.CommandText = "INSERT INTO audit_logs(action, detail, created_at) VALUES('restore.success', $d, $c)";
                cmd.AddParam("$d", "Dipulihkan dari " + path);
                cmd.AddParam("$c", Db.Iso(DateTime.Now));
                cmd.ExecuteNonQuery();
            }
            using (var flushed = new FileStream(tempFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                flushed.Flush(flushToDisk: true);

            if (File.Exists(databasePath))
            {
                using (var current = OpenFile(databasePath))
                {
                    using var checkpoint = current.CreateCommand();
                    checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
                    using var result = checkpoint.ExecuteReader();
                    if (result.Read() && result.GetInt64(0) != 0)
                        throw new InvalidOperationException("Database masih dipakai proses lain. Restore dibatalkan.");
                }
                // Reject handles held by tools which do not participate in our file lease.
                using (var probe = new FileStream(databasePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                DeleteIfExists(databasePath + "-wal");
                DeleteIfExists(databasePath + "-shm");
                backupFolder = Path.Combine(dataDir, "sebelum-restore-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")
                    + "-" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(backupFolder);
                File.Replace(tempFile, databasePath, Path.Combine(backupFolder, "pos.db"));
            }
            else
            {
                if (File.Exists(databasePath + "-wal") || File.Exists(databasePath + "-shm"))
                    throw new InvalidOperationException("Ditemukan file jurnal tanpa database. Periksa data sebelum restore.");
                File.Move(tempFile, databasePath);
            }
            // Replacement is the commit point. Housekeeping failures must never roll back
            // a successfully installed database or report that the restore failed.
            if (stopDatabaseAccess) DatabaseAccess.RequireRestart();
            try { BackupCrypto.ImportKeyIfMissing(keyPath); }
            catch (Exception ex) { AppLog.Warning("restore", "Kunci backup tidak dapat disimpan: " + ex.Message); }
            try
            {
                File.WriteAllText(Path.Combine(dataDir, "restore-info.txt"),
                    "Dipulihkan pada " + Db.Iso(DateTime.Now) + Environment.NewLine +
                    "Sumber: " + path + Environment.NewLine + "Data lama: " + backupFolder);
            }
            catch (Exception ex) { AppLog.Warning("restore", "Catatan pemulihan tidak dapat ditulis: " + ex.Message); }
            AppLog.Info("restore", "Data dipulihkan dari " + path + "; data lama: " + backupFolder);
            return new RestoreResult { Success = true, Message = "Data berhasil dipulihkan.", BackupFolder = backupFolder };
        }
        catch (Exception ex)
        {
            AppLog.Error("restore", "Pemulihan data gagal", ex);
            return new RestoreResult { Success = false, Message = "Pemulihan gagal: " + ex.Message, BackupFolder = backupFolder };
        }
        finally
        {
            foreach (var file in new[] { tempFile, tempFile + "-wal", tempFile + "-shm" })
            {
                try { DeleteIfExists(file); } catch { /* Temporary files can be removed later. */ }
            }
        }
    }

    private static SqliteConnection OpenFile(string path)
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 1 }.ToString());
        try { conn.Open(); return conn; }
        catch { conn.Dispose(); throw; }
    }

    private static int Count(SqliteConnection conn, string table)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {table}";
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }

    private static bool HasSqliteHeader(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length < 512) return false;
        Span<byte> header = stackalloc byte[16];
        var read = stream.Read(header);
        return read == 16 && System.Text.Encoding.ASCII.GetString(header[..15]) == "SQLite format 3";
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}
