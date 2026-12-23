using System.Diagnostics;
using System.IO;
using HeePOS.Infrastructure;
using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

public sealed record DatabaseCheckResult(bool Ok, string Message, long ElapsedMs);

public static class AppPaths
{
    private static readonly string LocalAppData =
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string DefaultDataDirectory => Path.Combine(LocalAppData, "HeePOS");
    public static string LegacyDataDirectory => Path.Combine(LocalAppData, "MinimarketPos");
    public static string DataDirectory { get; } = ResolveDataDirectory();

    private static string ResolveDataDirectory()
    {
        var overridePath = Environment.GetEnvironmentVariable("HEEPOS_DATA");
        if (string.IsNullOrWhiteSpace(overridePath))
            overridePath = Environment.GetEnvironmentVariable("MINIMARKETPOS_DATA");
        return string.IsNullOrWhiteSpace(overridePath) ? DefaultDataDirectory : overridePath;
    }

    public static string DatabasePath => Path.Combine(DataDirectory, "pos.db");
    public static string DefaultBackupFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Backup HeePOS");

    public static string SupportKeyFolder => Path.Combine(DataDirectory, "Support");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(DataDirectory);
        MigrateLegacyDataIfNeeded();
    }

    /// <summary>Pindahkan data dari folder aplikasi lama (MinimarketPos) ke HeePOS.</summary>
    private static void MigrateLegacyDataIfNeeded()
    {
        if (!string.Equals(DataDirectory, DefaultDataDirectory, StringComparison.OrdinalIgnoreCase))
            return;
        if (File.Exists(DatabasePath)) return;

        var legacyDb = Path.Combine(LegacyDataDirectory, "pos.db");
        if (!File.Exists(legacyDb)) return;

        try
        {
            foreach (var name in new[] { "pos.db", "pos.db-wal", "pos.db-shm", "restore-info.txt" })
            {
                var source = Path.Combine(LegacyDataDirectory, name);
                if (File.Exists(source))
                    File.Copy(source, Path.Combine(DataDirectory, name), true);
            }

            var legacySupport = Path.Combine(LegacyDataDirectory, "Support");
            if (Directory.Exists(legacySupport))
            {
                var targetSupport = Path.Combine(DataDirectory, "Support");
                Directory.CreateDirectory(targetSupport);
                foreach (var file in Directory.GetFiles(legacySupport))
                    File.Copy(file, Path.Combine(targetSupport, Path.GetFileName(file)), true);
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "Data lama ditemukan di " + LegacyDataDirectory +
                ", tetapi gagal dipindahkan ke " + DataDirectory +
                ". Tutup aplikasi lain, pastikan file tidak terkunci, lalu coba lagi. Detail: " + ex.Message, ex);
        }
    }
}

public static partial class Db
{
    private static string _connectionString = "";
    private static string? _databaseKeySql;
    private static readonly AsyncLocal<string?> _outletDatabasePath = new();

    private sealed class DatabaseScope : IDisposable
    {
        private readonly string? _previous;
        private bool _disposed;
        public DatabaseScope(string? path) { _previous = _outletDatabasePath.Value; _outletDatabasePath.Value = path; }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _outletDatabasePath.Value = _previous;
        }
    }

    /// <summary>Mengarahkan Db.Open() pada thread/async ini ke database outlet tertentu (host multi-outlet).</summary>
    public static IDisposable UseOutletDatabase(string? path) => new DatabaseScope(path);

    public static string? CurrentDatabasePath => _outletDatabasePath.Value ?? AppPaths.DatabasePath;

    public const int CurrentSchemaVersion = 22;

    public static string? DatabaseKeySql => _databaseKeySql;

    // Production keeps FULL durability. Test harnesses may opt into NORMAL to
    // avoid an fsync per transaction while exercising the same code paths.
    private static readonly string SynchronousMode =
        string.Equals(Environment.GetEnvironmentVariable("HEEPOS_SQLITE_SYNCHRONOUS"),
            "NORMAL", StringComparison.OrdinalIgnoreCase) ? "NORMAL" : "FULL";

    public static string BuildConnectionString(string path, bool foreignKeys = true)
        => new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = foreignKeys,
            DefaultTimeout = 30,
            Pooling = false
        }.ToString();

    public static void ApplyKey(SqliteConnection connection, string? keySql)
    {
        if (string.IsNullOrWhiteSpace(keySql)) return;
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"PRAGMA key = \"{keySql}\"";
        cmd.ExecuteNonQuery();
    }

    public static SqliteConnection OpenKeyed(string path, string keySql, bool create = true, bool readWrite = true)
    {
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

    public static bool IsPlaintextSqliteFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length < 16) return false;
            Span<byte> header = stackalloc byte[16];
            stream.ReadExactly(header);
            return System.Text.Encoding.ASCII.GetString(header[..15]) == "SQLite format 3";
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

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

    public static SqliteConnection Open()
    {
        if (DatabaseAccess.RestartRequired)
            throw new InvalidOperationException("Data telah dipulihkan. Tutup dan buka kembali aplikasi.");
        var access = DatabaseAccess.Acquire(exclusive: false);
        var scopedPath = _outletDatabasePath.Value;
        if (scopedPath is not null)
        {
            var scopedConnection = new SqliteConnection(BuildConnectionString(scopedPath));
            scopedConnection.StateChange += (_, e) => { if (e.CurrentState == System.Data.ConnectionState.Closed) access.Dispose(); };
            try
            {
                scopedConnection.Open();
                ApplyKey(scopedConnection, _databaseKeySql);
                using var scopedCmd = scopedConnection.CreateCommand();
                scopedCmd.CommandText = $"PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000; PRAGMA synchronous={SynchronousMode};";
                scopedCmd.ExecuteNonQuery();
                return scopedConnection;
            }
            catch { scopedConnection.Dispose(); access.Dispose(); throw; }
        }
        if (string.IsNullOrEmpty(_connectionString))
            _connectionString = BuildConnectionString(AppPaths.DatabasePath);

        var conn = new SqliteConnection(_connectionString);
        conn.StateChange += (_, e) => { if (e.CurrentState == System.Data.ConnectionState.Closed) access.Dispose(); };
        try
        {
            conn.Open();
            ApplyKey(conn, _databaseKeySql);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000; PRAGMA synchronous={SynchronousMode};";
            cmd.ExecuteNonQuery();
            return conn;
        }
        catch { conn.Dispose(); access.Dispose(); throw; }
    }

    public static void AddParam(this SqliteCommand cmd, string name, object? value)
        => cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);

    public static string Iso(DateTime value)
        => value.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    public static DateTime ParseDate(string value)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var styles = System.Globalization.DateTimeStyles.None;
        string[] formats =
        {
            "yyyy-MM-dd HH:mm:ss",
            "yyyy-MM-dd HH.mm.ss",
            "yyyy-MM-dd HH:mm",
            "yyyy-MM-dd HH.mm",
            "yyyy-MM-dd"
        };

        if (DateTime.TryParseExact(value, formats, invariant, styles, out var exact)) return exact;
        if (DateTime.TryParse(value, invariant, styles, out exact)) return exact;
        return DateTime.TryParse(value, out exact) ? exact : DateTime.MinValue;
    }

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS products(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            barcode TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL,
            category TEXT NOT NULL DEFAULT '',
            unit TEXT NOT NULL DEFAULT 'pcs',
            cost_price INTEGER NOT NULL DEFAULT 0,
            sell_price INTEGER NOT NULL DEFAULT 0,
            stock INTEGER NOT NULL DEFAULT 0,
            min_stock INTEGER NOT NULL DEFAULT 0,
            track_expiry INTEGER NOT NULL DEFAULT 0,
            is_active INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_products_name ON products(name);
        CREATE INDEX IF NOT EXISTS ix_products_active ON products(is_active);

        CREATE TABLE IF NOT EXISTS categories(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL UNIQUE
        );

        CREATE TABLE IF NOT EXISTS product_batches(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            product_id INTEGER NOT NULL REFERENCES products(id),
            expiry_date TEXT NULL,
            qty_remaining INTEGER NOT NULL,
            unit_cost INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_batches_product ON product_batches(product_id);

        CREATE TABLE IF NOT EXISTS stock_movements(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            product_id INTEGER NOT NULL REFERENCES products(id),
            qty_delta INTEGER NOT NULL,
            type TEXT NOT NULL,
            reference TEXT NOT NULL DEFAULT '',
            unit_cost INTEGER NOT NULL DEFAULT 0,
            note TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_movements_product ON stock_movements(product_id);
        CREATE INDEX IF NOT EXISTS ix_movements_created ON stock_movements(created_at);

        CREATE TABLE IF NOT EXISTS sales(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL UNIQUE,
            created_at TEXT NOT NULL,
            subtotal INTEGER NOT NULL,
            item_discount_total INTEGER NOT NULL,
            transaction_discount INTEGER NOT NULL,
            discount_label TEXT NOT NULL DEFAULT '',
            tax_rate TEXT NOT NULL DEFAULT '0',
            tax_included INTEGER NOT NULL DEFAULT 0,
            tax_amount INTEGER NOT NULL DEFAULT 0,
            total INTEGER NOT NULL,
            paid_amount INTEGER NOT NULL,
            change_amount INTEGER NOT NULL,
            payment_method TEXT NOT NULL,
            payment_detail TEXT NOT NULL DEFAULT '',
            cost_total INTEGER NOT NULL DEFAULT 0,
            status TEXT NOT NULL DEFAULT 'Completed',
            note TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_sales_created ON sales(created_at);
        CREATE INDEX IF NOT EXISTS ix_sales_status ON sales(status);

        CREATE TABLE IF NOT EXISTS sale_items(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            sale_id INTEGER NOT NULL REFERENCES sales(id) ON DELETE CASCADE,
            product_id INTEGER NOT NULL,
            barcode TEXT NOT NULL,
            name TEXT NOT NULL,
            qty INTEGER NOT NULL,
            unit_price INTEGER NOT NULL,
            unit_cost INTEGER NOT NULL,
            discount_amount INTEGER NOT NULL,
            line_total INTEGER NOT NULL,
            returned_qty INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX IF NOT EXISTS ix_sale_items_sale ON sale_items(sale_id);

        CREATE TABLE IF NOT EXISTS sale_payments(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            sale_id INTEGER NOT NULL REFERENCES sales(id) ON DELETE CASCADE,
            method TEXT NOT NULL,
            amount INTEGER NOT NULL,
            detail TEXT NOT NULL DEFAULT ''
        );

        CREATE TABLE IF NOT EXISTS sale_returns(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            sale_id INTEGER NOT NULL REFERENCES sales(id),
            created_at TEXT NOT NULL,
            refund_amount INTEGER NOT NULL,
            restocked INTEGER NOT NULL,
            note TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_returns_sale ON sale_returns(sale_id);

        CREATE TABLE IF NOT EXISTS sale_return_items(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            return_id INTEGER NOT NULL REFERENCES sale_returns(id) ON DELETE CASCADE,
            sale_item_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            qty INTEGER NOT NULL,
            amount INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS settings(
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS audit_logs(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            action TEXT NOT NULL,
            detail TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );
        """;

    private const string Migration5 = """
        CREATE UNIQUE INDEX ux_cash_one_open ON cash_shifts(status) WHERE status='Open';
        """;

    private const string Migration4 = """
        CREATE TABLE sale_item_batches(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            sale_item_id INTEGER NOT NULL REFERENCES sale_items(id) ON DELETE CASCADE,
            batch_id INTEGER NOT NULL REFERENCES product_batches(id),
            qty INTEGER NOT NULL CHECK(qty > 0)
        );
        CREATE INDEX ix_sale_item_batches_item ON sale_item_batches(sale_item_id);
        UPDATE product_batches SET qty_remaining=MAX(0,qty_remaining);
        WITH balances AS (
            SELECT b.id,b.qty_remaining,p.stock,
                SUM(b.qty_remaining) OVER (PARTITION BY product_id ORDER BY expiry_date IS NULL,expiry_date,b.id)
                    - b.qty_remaining AS preceding
            FROM product_batches b JOIN products p ON p.id=b.product_id
        )
        UPDATE product_batches SET qty_remaining=(SELECT MIN(qty_remaining,MAX(0,stock-preceding))
            FROM balances WHERE balances.id=product_batches.id);
        INSERT INTO product_batches(product_id,expiry_date,qty_remaining,unit_cost,created_at)
        SELECT p.id,NULL,p.stock-COALESCE(SUM(b.qty_remaining),0),p.cost_price,p.updated_at
        FROM products p LEFT JOIN product_batches b ON b.product_id=p.id
        GROUP BY p.id HAVING p.stock>COALESCE(SUM(b.qty_remaining),0);
        """;

    private const string Migration3 = """
        CREATE TABLE member_sale_reversals(
            sale_id INTEGER PRIMARY KEY REFERENCES sales(id),
            earned_reversed INTEGER NOT NULL DEFAULT 0,
            redeemed_restored INTEGER NOT NULL DEFAULT 0,
            spend_reversed INTEGER NOT NULL DEFAULT 0
        );
        """;

    private const string Migration2 = """
        CREATE TABLE IF NOT EXISTS suppliers(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL,
            phone TEXT NOT NULL DEFAULT '',
            address TEXT NOT NULL DEFAULT '',
            note TEXT NOT NULL DEFAULT '',
            is_active INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ix_suppliers_name ON suppliers(name COLLATE NOCASE);

        CREATE TABLE IF NOT EXISTS purchase_orders(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL UNIQUE,
            supplier_id INTEGER NOT NULL REFERENCES suppliers(id),
            status TEXT NOT NULL DEFAULT 'Draft',
            order_date TEXT NOT NULL,
            expected_date TEXT NULL,
            received_at TEXT NULL,
            note TEXT NOT NULL DEFAULT '',
            total INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_po_supplier ON purchase_orders(supplier_id);
        CREATE INDEX IF NOT EXISTS ix_po_status ON purchase_orders(status);

        CREATE TABLE IF NOT EXISTS purchase_order_items(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            purchase_order_id INTEGER NOT NULL REFERENCES purchase_orders(id) ON DELETE CASCADE,
            product_id INTEGER NOT NULL,
            barcode TEXT NOT NULL,
            name TEXT NOT NULL,
            qty INTEGER NOT NULL,
            unit_cost INTEGER NOT NULL,
            received_qty INTEGER NOT NULL DEFAULT 0,
            line_total INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_po_items_po ON purchase_order_items(purchase_order_id);

        CREATE TABLE IF NOT EXISTS members(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            code TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL,
            phone TEXT NOT NULL DEFAULT '',
            email TEXT NOT NULL DEFAULT '',
            address TEXT NOT NULL DEFAULT '',
            points INTEGER NOT NULL DEFAULT 0,
            total_spend INTEGER NOT NULL DEFAULT 0,
            is_active INTEGER NOT NULL DEFAULT 1,
            note TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_members_name ON members(name COLLATE NOCASE);
        CREATE INDEX IF NOT EXISTS ix_members_phone ON members(phone);

        CREATE TABLE IF NOT EXISTS stock_opnames(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL UNIQUE,
            status TEXT NOT NULL DEFAULT 'Completed',
            note TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            completed_at TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS stock_opname_items(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            stock_opname_id INTEGER NOT NULL REFERENCES stock_opnames(id) ON DELETE CASCADE,
            product_id INTEGER NOT NULL,
            barcode TEXT NOT NULL,
            name TEXT NOT NULL,
            system_stock INTEGER NOT NULL,
            physical_stock INTEGER NOT NULL,
            difference INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_so_items_so ON stock_opname_items(stock_opname_id);

        CREATE TABLE IF NOT EXISTS cash_shifts(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            opened_at TEXT NOT NULL,
            opened_by TEXT NOT NULL DEFAULT 'Pemilik',
            opening_cash INTEGER NOT NULL,
            closed_at TEXT NULL,
            closing_cash INTEGER NULL,
            expected_cash INTEGER NULL,
            difference INTEGER NULL,
            note TEXT NOT NULL DEFAULT '',
            status TEXT NOT NULL DEFAULT 'Open'
        );
        CREATE INDEX IF NOT EXISTS ix_cash_shifts_status ON cash_shifts(status);

        CREATE TABLE IF NOT EXISTS cash_movements(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            shift_id INTEGER NOT NULL REFERENCES cash_shifts(id) ON DELETE CASCADE,
            type TEXT NOT NULL,
            amount INTEGER NOT NULL,
            note TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_cash_movements_shift ON cash_movements(shift_id);

        ALTER TABLE sales ADD COLUMN member_id INTEGER NULL REFERENCES members(id);
        ALTER TABLE sales ADD COLUMN member_name TEXT NOT NULL DEFAULT '';
        ALTER TABLE sales ADD COLUMN member_discount INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE sales ADD COLUMN points_earned INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE sales ADD COLUMN points_redeemed INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE sales ADD COLUMN shift_id INTEGER NULL REFERENCES cash_shifts(id);
        """;
}
