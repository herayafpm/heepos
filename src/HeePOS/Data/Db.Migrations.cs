using System.Diagnostics;
using System.IO;
using HeePOS.Infrastructure;
using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

public static partial class Db
{
    // Tambahkan SQL migrasi baru di akhir array ini dan naikkan CurrentSchemaVersion.
    // Index 0 = migrasi ke versi 1, index 1 = migrasi ke versi 2, dan seterusnya.
    private static readonly string[] Migrations = { Schema, Migration2, Migration3, Migration4, Migration5, Migration6, Migration7, Migration8, Migration9, Migration10, Migration11, Migration12, Migration13, Migration14, Migration15, Migration16, Migration17, Migration18, Migration19, Migration20, Migration21, Migration22 };

    // Diekspos untuk harness pengujian agar dapat membangun database skema lama dari nol.
    internal static IReadOnlyList<string> MigrationScripts => Migrations;

    private const string Migration7 = """
        CREATE TABLE member_point_history(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            member_id INTEGER NOT NULL REFERENCES members(id),
            earned INTEGER NOT NULL, redeemed INTEGER NOT NULL,
            balance INTEGER NOT NULL, kind TEXT NOT NULL,
            reference TEXT NOT NULL DEFAULT '', created_at TEXT NOT NULL
        );
        CREATE INDEX ix_member_points ON member_point_history(member_id,id DESC);
        INSERT INTO member_point_history(member_id,earned,redeemed,balance,kind,created_at)
        SELECT id,points,0,points,'Saldo awal migrasi',strftime('%Y-%m-%dT%H:%M:%f','now','localtime') FROM members;
        """;

    private const string Migration6 = """
        ALTER TABLE stock_opnames ADD COLUMN revision INTEGER NOT NULL DEFAULT 0;
        CREATE TABLE product_price_history(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            product_id INTEGER NOT NULL REFERENCES products(id),
            old_cost INTEGER NULL,
            new_cost INTEGER NOT NULL,
            old_sell INTEGER NULL,
            new_sell INTEGER NOT NULL,
            kind TEXT NOT NULL,
            changed_at TEXT NOT NULL
        );
        CREATE INDEX ix_price_history_product ON product_price_history(product_id, id DESC);
        INSERT INTO product_price_history(product_id, new_cost, new_sell, kind, changed_at)
        SELECT id, cost_price, sell_price, 'Baseline', strftime('%Y-%m-%dT%H:%M:%f','now','localtime') FROM products;
        CREATE TRIGGER product_price_insert AFTER INSERT ON products BEGIN
            INSERT INTO product_price_history(product_id,new_cost,new_sell,kind,changed_at)
            VALUES(NEW.id,NEW.cost_price,NEW.sell_price,'Created',NEW.created_at);
        END;
        CREATE TRIGGER product_price_update AFTER UPDATE OF cost_price,sell_price ON products
        WHEN OLD.cost_price != NEW.cost_price OR OLD.sell_price != NEW.sell_price BEGIN
            INSERT INTO product_price_history(product_id,old_cost,new_cost,old_sell,new_sell,kind,changed_at)
            VALUES(NEW.id,OLD.cost_price,NEW.cost_price,OLD.sell_price,NEW.sell_price,'Changed',NEW.updated_at);
        END;
        """;

    public static void Initialize()
    {
        AppPaths.EnsureCreated();
        var databaseExisted = File.Exists(AppPaths.DatabasePath);

        if (!databaseExisted)
        {
            _databaseKeySql = BackupCrypto.GetOrCreateRawKeySql();
        }
        else if (IsPlaintextSqliteFile(AppPaths.DatabasePath))
        {
            _databaseKeySql = BackupCrypto.GetOrCreateRawKeySql();
            AppLog.Info("db", "Mengenkripsi database plaintext dengan SQLCipher...");
            EncryptDatabaseFile(AppPaths.DatabasePath, _databaseKeySql, createBackup: true);
            AppLog.Info("db", "Database utama berhasil dienkripsi.");
        }
        else
        {
            if (!BackupCrypto.HasKey)
                throw new InvalidOperationException(
                    "Database terenkripsi ditemukan, tetapi backup.key tidak ada. " +
                    "Salin backup.key dari cadangan ke folder data HeePOS sebelum membuka aplikasi.");
            _databaseKeySql = BackupCrypto.GetRawKeySql();
        }

        _connectionString = BuildConnectionString(AppPaths.DatabasePath);

        using var conn = Open();
        using var cmd = conn.CreateCommand();
        // FULL memastikan transaksi yang sudah commit tetap aman jika listrik mati.
        cmd.CommandText = $"PRAGMA journal_mode=WAL; PRAGMA synchronous={SynchronousMode};";
        cmd.ExecuteNonQuery();

        var version = GetUserVersion(conn);
        if (version > CurrentSchemaVersion)
            throw new InvalidOperationException(
                $"Database dibuat oleh versi aplikasi yang lebih baru (skema {version}). " +
                "Perbarui aplikasi terlebih dahulu; jangan membuka data dengan versi lama.");

        if (databaseExisted && version < CurrentSchemaVersion)
        {
            var backupWatch = Stopwatch.StartNew();
            try
            {
                BackupBeforeMigration(conn);
                AppLog.Info("db", $"Backup pra-migrasi skema {version} dibuat dalam {backupWatch.ElapsedMilliseconds} ms.");
            }
            catch (Exception ex)
            {
                AppLog.Error("db", $"Backup pra-migrasi skema {version} gagal", ex);
                throw;
            }
        }

        var migrationWatch = Stopwatch.StartNew();
        try
        {
            ApplyMigrations(conn, version);
            if (version < CurrentSchemaVersion)
                AppLog.Info("db", $"Migrasi skema {version} -> {CurrentSchemaVersion} selesai dalam {migrationWatch.ElapsedMilliseconds} ms.");
        }
        catch (Exception ex)
        {
            AppLog.Error("db", $"Migrasi skema {version} -> {CurrentSchemaVersion} gagal", ex);
            throw;
        }

        // Sinkronkan kategori lama dari produk yang sudah ada.
        cmd.CommandText = """
            INSERT OR IGNORE INTO categories(name)
            SELECT DISTINCT TRIM(category) FROM products WHERE TRIM(category) <> '';
            """;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Menyiapkan database outlet terpisah (enkripsi kunci utama, migrasi skema, backup pra-migrasi).
    /// Dipakai host multi-outlet; tidak mengubah database utama proses.
    /// </summary>
    public static void InitializeDatabaseFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path database outlet kosong.", nameof(path));
        if (string.IsNullOrWhiteSpace(_databaseKeySql))
            throw new InvalidOperationException("Database utama belum diinisialisasi.");
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var existed = File.Exists(full);
        if (existed && IsPlaintextSqliteFile(full))
            EncryptDatabaseFile(full, _databaseKeySql, createBackup: false);
        using var conn = new SqliteConnection(BuildConnectionString(full));
        conn.Open();
        try
        {
            ApplyKey(conn, _databaseKeySql);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000; PRAGMA journal_mode=WAL; PRAGMA synchronous={SynchronousMode};";
            cmd.ExecuteNonQuery();
            var version = GetUserVersion(conn);
            if (version > CurrentSchemaVersion)
                throw new InvalidOperationException(
                    $"Database outlet dibuat oleh versi aplikasi yang lebih baru (skema {version}).");
            if (existed && version < CurrentSchemaVersion)
                BackupBeforeMigration(conn);
            ApplyMigrations(conn, version);
            using var category = conn.CreateCommand();
            category.CommandText = """
                INSERT OR IGNORE INTO categories(name)
                SELECT DISTINCT TRIM(category) FROM products WHERE TRIM(category) <> '';
                """;
            category.ExecuteNonQuery();
        }
        finally { conn.Dispose(); }
    }

    public static int GetSchemaVersion()
    {
        using var conn = Open();
        return GetUserVersion(conn);
    }

    public static DatabaseCheckResult CheckIntegrity()
    {
        var watch = Stopwatch.StartNew();
        try
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check";
            var result = cmd.ExecuteScalar()?.ToString() ?? "";
            watch.Stop();
            var ok = string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
            return new DatabaseCheckResult(
                ok,
                ok
                    ? $"Database sehat. Pemeriksaan selesai dalam {watch.ElapsedMilliseconds:N0} ms."
                    : "Ditemukan masalah pada database:\n" + result,
                watch.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            watch.Stop();
            return new DatabaseCheckResult(false,
                "Pemeriksaan database gagal: " + ex.Message, watch.ElapsedMilliseconds);
        }
    }

    private static int GetUserVersion(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }

    private static void ApplyMigrations(SqliteConnection conn, int currentVersion)
    {
        for (var version = currentVersion; version < Migrations.Length; version++)
        {
            // Migrasi 15 membangun ulang tabel operators yang dirujuk sales: foreign key dimatikan
            // di luar transaksi, lalu diperiksa sebelum commit.
            var rebuild = version == 14;
            if (rebuild) SetForeignKeys(conn, false);
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            if (version == 4)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM cash_shifts WHERE status='Open'";
                if (Convert.ToInt64(cmd.ExecuteScalar()) > 1)
                    throw new InvalidOperationException("Data lama memiliki lebih dari satu shift kas terbuka. Rekonsiliasi shift pada salinan database sebelum migrasi; data asli tidak ditutup otomatis.");
            }
            cmd.CommandText = Migrations[version];
            cmd.ExecuteNonQuery();
            cmd.CommandText = $"PRAGMA user_version = {version + 1}";
            cmd.ExecuteNonQuery();
            if (rebuild)
            {
                cmd.CommandText = "PRAGMA foreign_key_check(sales)";
                using var broken = cmd.ExecuteReader();
                if (broken.Read()) throw new InvalidOperationException("Migrasi akun operator merusak referensi penjualan.");
            }
            tx.Commit();
            if (rebuild) SetForeignKeys(conn, true);
        }
    }

    private static void SetForeignKeys(SqliteConnection conn, bool on)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = on ? "PRAGMA foreign_keys=ON" : "PRAGMA foreign_keys=OFF";
        cmd.ExecuteNonQuery();
    }
}
