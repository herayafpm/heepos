using System;
using System.IO;
using System.Security.Cryptography;
using HeePOS.Data;
using HeePOS.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class DatabaseEncryptionTests
{
    [Fact]
    public void Live_database_is_sqlcipher_and_requires_the_key()
    {
        Assert.False(Db.IsPlaintextSqliteFile(AppPaths.DatabasePath));
        Assert.StartsWith("x'", Db.DatabaseKeySql);

        using (var conn = Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA cipher_version";
            Assert.False(string.IsNullOrWhiteSpace(cmd.ExecuteScalar()?.ToString()));
        }

        using var raw = new SqliteConnection(Db.BuildConnectionString(AppPaths.DatabasePath));
        raw.Open();
        using var query = raw.CreateCommand();
        query.CommandText = "SELECT COUNT(*) FROM products";
        Assert.Throws<SqliteException>(() => query.ExecuteScalar());
    }

    [Fact]
    public void Plaintext_database_is_encrypted_and_keeps_schema_version()
    {
        var path = Path.Combine(TestBootstrap.DataDirectory, "plain-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            using (var plain = new SqliteConnection(Db.BuildConnectionString(path)))
            {
                plain.Open();
                using var cmd = plain.CreateCommand();
                cmd.CommandText = "CREATE TABLE sample(value TEXT); INSERT INTO sample VALUES('ok'); PRAGMA user_version=7;";
                cmd.ExecuteNonQuery();
            }
            Assert.True(Db.IsPlaintextSqliteFile(path));

            Db.EncryptDatabaseFile(path, Db.DatabaseKeySql!, createBackup: false);
            Assert.False(Db.IsPlaintextSqliteFile(path));

            using var encrypted = Db.OpenKeyed(path, Db.DatabaseKeySql!, create: false);
            using var check = encrypted.CreateCommand();
            check.CommandText = "SELECT value FROM sample";
            Assert.Equal("ok", check.ExecuteScalar());
            check.CommandText = "PRAGMA user_version";
            Assert.Equal(7, Convert.ToInt32(check.ExecuteScalar()));
        }
        finally
        {
            foreach (var file in new[] { path, path + "-wal", path + "-shm" })
                if (File.Exists(file)) File.Delete(file);
        }
    }

    [Fact]
    public void Exports_plaintext_schema_11_for_rollback()
    {
        var path = Path.Combine(TestBootstrap.DataDirectory, "rollback-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            Db.ExportPlaintextDatabase(path, schemaVersion: 11);
            Assert.True(Db.IsPlaintextSqliteFile(path));
            var audit = new SettingsRepository().GetAuditLogs(200)
                .FirstOrDefault(e => e.Action == "backup.export.plaintext" && e.Detail.Contains(Path.GetFullPath(path)));
            Assert.NotNull(audit);

            using var plain = new SqliteConnection(Db.BuildConnectionString(path));
            plain.Open();
            using var cmd = plain.CreateCommand();
            cmd.CommandText = "PRAGMA user_version";
            Assert.Equal(11, Convert.ToInt32(cmd.ExecuteScalar()));
            cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('products') WHERE name='scale_plu'";
            Assert.Equal(0, Convert.ToInt32(cmd.ExecuteScalar()));
            cmd.CommandText = "SELECT COUNT(*) FROM products";
            _ = cmd.ExecuteScalar();
        }
        finally
        {
            foreach (var file in new[] { path, path + "-wal", path + "-shm" })
                if (File.Exists(file)) File.Delete(file);
        }
    }

    [Fact]
    public void Rekey_moves_a_database_to_another_key_and_validates_with_key_file()
    {
        var path = Path.Combine(TestBootstrap.DataDirectory, "rekey-" + Guid.NewGuid().ToString("N") + ".db");
        var keyFile = Path.Combine(TestBootstrap.DataDirectory, "rekey-" + Guid.NewGuid().ToString("N") + ".key");
        var otherBytes = RandomNumberGenerator.GetBytes(32);
        var otherKey = "x'" + Convert.ToHexString(otherBytes).ToLowerInvariant() + "'";
        try
        {
            using (var source = Db.Open())
            using (var destination = Db.OpenKeyed(path, Db.DatabaseKeySql!, create: true))
                source.BackupDatabase(destination);

            Db.RekeyDatabaseFile(path, Db.DatabaseKeySql!, otherKey);
            using (var moved = Db.OpenKeyed(path, otherKey, create: false))
            using (var cmd = moved.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM products";
                _ = cmd.ExecuteScalar();
            }

            File.WriteAllBytes(keyFile, otherBytes);
            Assert.True(new RestoreService().Validate(path, keyFile).IsValid);

            using var old = new SqliteConnection(Db.BuildConnectionString(path));
            old.Open();
            Db.ApplyKey(old, Db.DatabaseKeySql);
            using var oldQuery = old.CreateCommand();
            oldQuery.CommandText = "SELECT COUNT(*) FROM products";
            Assert.Throws<SqliteException>(() => oldQuery.ExecuteScalar());
        }
        finally
        {
            foreach (var file in new[] { path, path + "-wal", path + "-shm", keyFile })
                if (File.Exists(file)) File.Delete(file);
        }
    }
}
