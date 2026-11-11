using System.IO;
using Microsoft.Data.Sqlite;
using HeePOS.Services;

namespace HeePOS.Data;

// Validasi dan migrasi salinan backup, dipakai oleh alur restore aplikasi dan helper.
public static partial class Db
{
    internal static void PrepareBackup(SqliteConnection backup)
    {
        var version = GetUserVersion(backup);
        if (version < 0 || version > CurrentSchemaVersion)
            throw new InvalidOperationException("Versi skema backup tidak didukung.");
        using (var safety = backup.CreateCommand())
        {
            safety.CommandText = "PRAGMA trusted_schema=OFF; PRAGMA foreign_keys=ON;";
            safety.ExecuteNonQuery();
        }
        using var expected = new SqliteConnection("Data Source=:memory:");
        expected.Open();
        // Version 0 is the original, unversioned schema, not permission to repair missing tables.
        for (var i = 0; i < Math.Max(1, version); i++)
        {
            using var schema = expected.CreateCommand();
            schema.CommandText = Migrations[i];
            schema.ExecuteNonQuery();
        }
        VerifyBackupStructure(backup, expected);
        ApplyMigrations(backup, version);
        for (var i = Math.Max(1, version); i < CurrentSchemaVersion; i++)
        {
            using var schema = expected.CreateCommand();
            schema.CommandText = Migrations[i];
            schema.ExecuteNonQuery();
        }
        VerifyBackupStructure(backup, expected);
        using var check = backup.CreateCommand();
        check.CommandText = "PRAGMA foreign_key_check";
        using var reader = check.ExecuteReader();
        if (reader.Read()) throw new InvalidOperationException("Backup memiliki referensi data yang tidak valid.");
    }

    private static void VerifyBackupStructure(SqliteConnection backup, SqliteConnection expected)
    {
        static List<string> Rows(SqliteConnection conn, string sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            using var reader = cmd.ExecuteReader();
            var rows = new List<string>();
            while (reader.Read())
                rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount)
                    .Select(i => reader.GetValue(i).ToString())));
            return rows;
        }
        const string programs = "SELECT type,name,sql FROM sqlite_master WHERE type IN ('trigger','view') ORDER BY type,name";
        if (!Rows(expected, programs).SequenceEqual(Rows(backup, programs)))
            throw new InvalidOperationException("Backup memuat view atau trigger yang tidak didukung atau sudah diubah.");
        foreach (var table in Rows(expected, "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'"))
        {
            var quoted = "'" + table.Replace("'", "''") + "'";
            var columns = $"SELECT name,upper(type),[notnull],pk,COALESCE(dflt_value,'<NULL>') FROM pragma_table_info({quoted}) ORDER BY cid";
            if (!Rows(expected, columns).SequenceEqual(Rows(backup, columns)))
                throw new InvalidOperationException($"Struktur tabel backup tidak sesuai: {table}.");
            var foreignKeys = $"SELECT [table],[from],[to],on_update,on_delete FROM pragma_foreign_key_list({quoted}) ORDER BY id,seq";
            if (!Rows(expected, foreignKeys).SequenceEqual(Rows(backup, foreignKeys)))
                throw new InvalidOperationException($"Relasi tabel backup tidak sesuai: {table}.");
            var expectedIndexes = Rows(expected, $"SELECT name FROM pragma_index_list({quoted}) WHERE [unique]=1 ORDER BY name");
            foreach (var index in expectedIndexes)
            {
                var indexQuoted = "'" + index.Replace("'", "''") + "'";
                var indexColumns = $"SELECT name,coll FROM pragma_index_xinfo({indexQuoted}) ORDER BY seqno";
                var actualIndexes = Rows(backup, $"SELECT name FROM pragma_index_list({quoted}) WHERE [unique]=1");
                if (!actualIndexes.Contains(index) || !Rows(expected, indexColumns).SequenceEqual(Rows(backup, indexColumns)))
                    throw new InvalidOperationException($"Indeks unik backup tidak sesuai: {index}.");
                var definition = $"SELECT sql FROM sqlite_master WHERE type='index' AND name={indexQuoted}";
                if (!Rows(expected, definition).SequenceEqual(Rows(backup, definition)))
                    throw new InvalidOperationException($"Definisi indeks unik backup tidak sesuai: {index}.");
            }
        }
    }

    private static void BackupBeforeMigration(SqliteConnection source)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var path = Path.Combine(AppPaths.DataDirectory, $"pos-sebelum-update-{stamp}.db");
        if (File.Exists(path))
            path = Path.Combine(AppPaths.DataDirectory, $"pos-sebelum-update-{stamp}-{Guid.NewGuid():N}.db");
        var staging = path + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var destination = new SqliteConnection($"Data Source={staging};Pooling=False"))
            {
                destination.Open();
                source.BackupDatabase(destination);
            }
            try { BackupCrypto.EncryptFile(staging, path); }
            catch
            {
                if (File.Exists(path)) File.Delete(path);
                throw;
            }
        }
        finally
        {
            if (File.Exists(staging)) File.Delete(staging);
        }
    }
}
