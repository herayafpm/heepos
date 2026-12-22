using System.IO;
using HeePOS.Data;
using Microsoft.Data.Sqlite;

namespace SmokeTest;

/// <summary>
/// Membangun database pada skema lama dari nol memakai skrip migrasi resmi.
/// Menurunkan skema database penuh dengan DROP tidak mungkin untuk kolom ber-FK,
/// sehingga fixture skema lama harus dibuat langsung pada versi target.
/// </summary>
internal static class LegacySchema
{
    public static void Create(string path, int version)
    {
        if (version < 1 || version > Db.CurrentSchemaVersion)
            throw new ArgumentOutOfRangeException(nameof(version));

        DeleteFiles(path);
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false
        }.ToString());
        connection.Open();

        for (var i = 0; i < version; i++)
        {
            using var migration = connection.CreateCommand();
            migration.CommandText = Db.MigrationScripts[i];
            migration.ExecuteNonQuery();
        }

        using var pragma = connection.CreateCommand();
        pragma.CommandText = $"PRAGMA user_version = {version}";
        pragma.ExecuteNonQuery();
    }

    /// <summary>
    /// Membangun database skema lama pada <paramref name="targetPath"/> lalu menyalin data
    /// dari database skema terkini. Hanya kolom yang ada pada skema lama yang disalin,
    /// sehingga fixture tetap berisi data bisnis tanpa kolom/tabel versi baru.
    /// </summary>
    public static void CreateFromDatabase(string targetPath, int version, string sourcePath)
    {
        Create(targetPath, version);
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = targetPath,
            Pooling = false
        }.ToString());
        connection.Open();

        using (var off = connection.CreateCommand())
        { off.CommandText = "PRAGMA foreign_keys=OFF;"; off.ExecuteNonQuery(); }

        using (var attach = connection.CreateCommand())
        {
            var key = Db.IsPlaintextSqliteFile(sourcePath) ? "" : " KEY \"" + Db.DatabaseKeySql + "\"";
            attach.CommandText = "ATTACH DATABASE $path AS src" + key;
            attach.Parameters.AddWithValue("$path", sourcePath);
            attach.ExecuteNonQuery();
        }

        var tables = new List<string>();
        using (var list = connection.CreateCommand())
        {
            list.CommandText = "SELECT name FROM main.sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
            using var reader = list.ExecuteReader();
            while (reader.Read()) tables.Add(reader.GetString(0));
        }

        foreach (var table in tables)
        {
            if (!TableExists(connection, "src", table)) continue;
            var targetColumns = ColumnNames(connection, "main", table);
            var sourceColumns = ColumnNames(connection, "src", table);
            var common = targetColumns.Where(sourceColumns.Contains).Select(Quote).ToList();
            if (common.Count == 0) continue;

            var columns = string.Join(",", common);
            using var copy = connection.CreateCommand();
            // Migrasi seed (mis. pecahan kas, tier, lokasi utama) sudah mengisi baris dengan PK sama;
            // data baseline tetap disalin dan baris seed yang identik tidak boleh menggagalkan fixture.
            copy.CommandText = $"INSERT OR IGNORE INTO main.{Quote(table)}({columns}) SELECT {columns} FROM src.{Quote(table)}";
            copy.ExecuteNonQuery();
        }

        using (var detach = connection.CreateCommand())
        { detach.CommandText = "DETACH DATABASE src"; detach.ExecuteNonQuery(); }
        using (var on = connection.CreateCommand())
        { on.CommandText = "PRAGMA foreign_keys=ON;"; on.ExecuteNonQuery(); }
    }

    private static bool TableExists(SqliteConnection connection, string schema, string table)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {schema}.sqlite_master WHERE type='table' AND name=$name";
        cmd.Parameters.AddWithValue("$name", table);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    private static List<string> ColumnNames(SqliteConnection connection, string schema, string table)
    {
        var names = new List<string>();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT name FROM pragma_table_info($table, $schema)";
        cmd.Parameters.AddWithValue("$table", table);
        cmd.Parameters.AddWithValue("$schema", schema);
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) names.Add(reader.GetString(0));
        return names;
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    public static void DeleteFiles(string path)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var file = path + suffix;
            if (File.Exists(file)) File.Delete(file);
        }
    }
}
