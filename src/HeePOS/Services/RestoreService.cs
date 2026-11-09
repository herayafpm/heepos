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
    public RestoreValidation Validate(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new RestoreValidation { IsValid = false, Message = "File backup tidak ditemukan." };

        if (!HasSqliteHeader(path))
            return new RestoreValidation { IsValid = false, Message = "File bukan database SQLite yang valid." };

        var tempPath = Path.Combine(Path.GetTempPath(),
            "heepos-validate-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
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

            using var conn = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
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

    public RestoreResult Restore(string path)
    {
        var validation = Validate(path);
        if (!validation.IsValid)
            return new RestoreResult { Success = false, Message = validation.Message };

        var dataDir = AppPaths.DataDirectory;
        Directory.CreateDirectory(dataDir);
        var tempFile = Path.Combine(dataDir, "restore-source.tmp");
        var databasePath = Path.Combine(dataDir, "pos.db");
        var backupFolder = "";

        try
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
            File.Copy(path, tempFile, false);

            if (File.Exists(databasePath))
            {
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                backupFolder = Path.Combine(dataDir, "sebelum-restore-" + stamp);
                Directory.CreateDirectory(backupFolder);
                CopyIfExists(databasePath, Path.Combine(backupFolder, "pos.db"));
                CopyIfExists(databasePath + "-wal", Path.Combine(backupFolder, "pos.db-wal"));
                CopyIfExists(databasePath + "-shm", Path.Combine(backupFolder, "pos.db-shm"));
            }

            DeleteIfExists(databasePath);
            DeleteIfExists(databasePath + "-wal");
            DeleteIfExists(databasePath + "-shm");
            File.Move(tempFile, databasePath);

            var info = "Data dipulihkan pada " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss") + Environment.NewLine +
                       "Sumber: " + path + Environment.NewLine;
            if (backupFolder.Length > 0)
                info += "Data lama dicadangkan di: " + backupFolder + Environment.NewLine;
            File.WriteAllText(Path.Combine(dataDir, "restore-info.txt"), info);

            try
            {
                using var restored = new SqliteConnection($"Data Source={databasePath};Pooling=False");
                restored.Open();
                using var audit = restored.CreateCommand();
                audit.CommandText = "INSERT INTO audit_logs(action, detail, created_at) VALUES('restore.success', $d, $c)";
                audit.AddParam("$d", "Dipulihkan dari " + path +
                    (backupFolder.Length > 0 ? "; data lama: " + backupFolder : ""));
                audit.AddParam("$c", Db.Iso(DateTime.Now));
                audit.ExecuteNonQuery();
            }
            catch
            {
                // Audit di database hasil restore bersifat opsional.
            }

            AppLog.Info("restore", "Data dipulihkan dari " + path +
                (backupFolder.Length > 0 ? "; data lama: " + backupFolder : ""));

            return new RestoreResult
            {
                Success = true,
                Message = "Data berhasil dipulihkan.",
                BackupFolder = backupFolder
            };
        }
        catch (Exception ex)
        {
            AppLog.Error("restore", "Pemulihan data gagal", ex);
            // Kembalikan data lama jika penggantian gagal di tengah jalan.
            if (backupFolder.Length > 0 && Directory.Exists(backupFolder))
            {
                try
                {
                    CopyIfExists(Path.Combine(backupFolder, "pos.db"), databasePath);
                    CopyIfExists(Path.Combine(backupFolder, "pos.db-wal"), databasePath + "-wal");
                    CopyIfExists(Path.Combine(backupFolder, "pos.db-shm"), databasePath + "-shm");
                }
                catch { /* biarkan pengguna memakai folder cadangan secara manual */ }
            }

            DeleteIfExists(tempFile);
            return new RestoreResult
            {
                Success = false,
                Message = "Pemulihan gagal: " + ex.Message,
                BackupFolder = backupFolder
            };
        }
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

    private static void CopyIfExists(string source, string destination)
    {
        if (File.Exists(source)) File.Copy(source, destination, true);
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}
