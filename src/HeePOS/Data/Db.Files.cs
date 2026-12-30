using System.Diagnostics;
using System.IO;
using HeePOS.Infrastructure;
using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

public static partial class Db
{
    /// <summary>
    /// Opens an existing database file, selecting plaintext or SQLCipher based on
    /// its header. Used by restore/validation paths that run before Initialize.
    /// </summary>
    public static SqliteConnection OpenFile(string path, bool readWrite = true, string? keyPath = null,
        bool create = false)
    {
        var keySql = create || !File.Exists(path) || IsPlaintextSqliteFile(path)
            ? null
            : BackupCrypto.GetRawKeySql(keyPath);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            DefaultTimeout = 30,
            Pooling = false,
            Mode = create ? SqliteOpenMode.ReadWriteCreate : readWrite ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly
        }.ToString());
        try
        {
            connection.Open();
            ApplyKey(connection, keySql);
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000; PRAGMA synchronous={SynchronousMode};";
            cmd.ExecuteNonQuery();
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    /// <summary>
    /// Re-encrypt a plaintext SQLite database with SQLCipher. The original file is
    /// replaced only after the encrypted staging copy passes integrity_check.
    /// </summary>
    public static void EncryptDatabaseFile(string path, string keySql, bool createBackup)
    {
        var staging = path + ".enc-" + Guid.NewGuid().ToString("N");
        try
        {
            int userVersion;
            using (var plaintext = new SqliteConnection(BuildConnectionString(path)))
            {
                plaintext.Open();
                userVersion = GetUserVersion(plaintext);
                using (var checkpoint = plaintext.CreateCommand())
                {
                    checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
                    checkpoint.ExecuteNonQuery();
                }
                using var attach = plaintext.CreateCommand();
                attach.CommandText =
                    $"ATTACH DATABASE '{EscapeSql(staging)}' AS encrypted KEY \"{keySql}\"; " +
                    "SELECT sqlcipher_export('encrypted'); DETACH DATABASE encrypted;";
                attach.ExecuteNonQuery();
            }

            using (var check = new SqliteConnection(BuildConnectionString(staging)))
            {
                check.Open();
                ApplyKey(check, keySql);
                using (var version = check.CreateCommand())
                {
                    // sqlcipher_export copies schema and data, not PRAGMA user_version.
                    version.CommandText = $"PRAGMA user_version = {userVersion}";
                    version.ExecuteNonQuery();
                }
                using var integrity = check.CreateCommand();
                integrity.CommandText = "PRAGMA integrity_check";
                if (!string.Equals(integrity.ExecuteScalar()?.ToString(), "ok", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Database hasil enkripsi tidak lolos pemeriksaan integritas.");
            }

            if (createBackup)
            {
                var backupPath = Path.Combine(AppPaths.DataDirectory,
                    $"pos-sebelum-enkripsi-{DateTime.Now:yyyyMMdd-HHmmss}.db");
                if (File.Exists(backupPath))
                    backupPath = Path.Combine(AppPaths.DataDirectory,
                        $"pos-sebelum-enkripsi-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.db");
                var plaintextCopy = Path.Combine(Path.GetTempPath(), "heepos-plaintext-" + Guid.NewGuid().ToString("N") + ".db");
                try
                {
                    File.Copy(path, plaintextCopy, true);
                    BackupCrypto.EncryptFile(plaintextCopy, backupPath);
                }
                finally
                {
                    try { if (File.Exists(plaintextCopy)) File.Delete(plaintextCopy); } catch { }
                }
            }

            File.Replace(staging, path, null);
            DeleteIfExists(path + "-wal");
            DeleteIfExists(path + "-shm");
        }
        finally
        {
            try { if (File.Exists(staging)) File.Delete(staging); } catch { }
        }
    }

    /// <summary>
    /// Export a plaintext copy for rollback/inspection. When schemaVersion is 11
    /// the scale_plu column/index is removed so a 1.2.7 binary can open it.
    /// The resulting file is NOT encrypted; store it securely.
    /// </summary>
    public static void ExportPlaintextDatabase(string targetPath, int? schemaVersion = null)
    {
        if (string.Equals(Path.GetFullPath(targetPath), Path.GetFullPath(AppPaths.DatabasePath),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Jangan mengekspor plaintext ke file database aktif.");
        var temp = targetPath + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var source = Open())
            using (var export = source.CreateCommand())
            {
                export.CommandText =
                    $"ATTACH DATABASE '{EscapeSql(temp)}' AS plaintext KEY ''; " +
                    "SELECT sqlcipher_export('plaintext'); DETACH DATABASE plaintext;";
                export.ExecuteNonQuery();
            }

            if (schemaVersion.HasValue)
            {
                using var plaintext = new SqliteConnection(BuildConnectionString(temp));
                plaintext.Open();
                using var adjust = plaintext.CreateCommand();
                if (schemaVersion.Value == 11)
                {
                    adjust.CommandText = """
                        DROP INDEX IF EXISTS ix_products_scale_plu;
                        ALTER TABLE products DROP COLUMN scale_plu;
                        PRAGMA user_version = 11;
                        """;
                }
                else
                {
                    adjust.CommandText = $"PRAGMA user_version = {schemaVersion.Value}";
                }
                adjust.ExecuteNonQuery();
                using var integrity = plaintext.CreateCommand();
                integrity.CommandText = "PRAGMA integrity_check";
                if (!string.Equals(integrity.ExecuteScalar()?.ToString(), "ok", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Hasil ekspor plaintext tidak lolos pemeriksaan integritas.");
            }

            File.Move(temp, targetPath, overwrite: true);
            try
            {
                using var auditConn = Open();
                using var auditTx = auditConn.BeginTransaction();
                using var audit = auditConn.CreateCommand();
                audit.Transaction = auditTx;
                audit.CommandText = "INSERT INTO audit_logs(action,detail,created_at) VALUES('backup.export.plaintext',$detail,$now)";
                audit.AddParam("$detail",
                    $"Ekspor database plaintext skema {schemaVersion?.ToString() ?? "terkini"} ke {Path.GetFullPath(targetPath)}");
                audit.AddParam("$now", Db.Iso(DateTime.Now));
                audit.ExecuteNonQuery();
                auditTx.Commit();
            }
            catch (Exception ex)
            {
                try { if (File.Exists(targetPath)) File.Delete(targetPath); } catch { }
                throw new InvalidOperationException("Audit ekspor database plaintext gagal; file ekspor dibatalkan.", ex);
            }
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    /// <summary>Re-encrypt an existing SQLCipher database with a new passphrase.</summary>
    public static void RekeyDatabaseFile(string path, string oldKeySql, string newKeySql)
    {
        if (string.Equals(oldKeySql, newKeySql, StringComparison.Ordinal)) return;
        using var connection = new SqliteConnection(BuildConnectionString(path));
        connection.Open();
        ApplyKey(connection, oldKeySql);
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA rekey = \"{newKeySql}\"";
        command.ExecuteNonQuery();
    }

    private static string EscapeSql(string value) => value.Replace("'", "''");

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}
