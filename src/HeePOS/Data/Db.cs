using System.Diagnostics;
using System.IO;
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

    public const int CurrentSchemaVersion = 11;

    // Tambahkan SQL migrasi baru di akhir array ini dan naikkan CurrentSchemaVersion.
    // Index 0 = migrasi ke versi 1, index 1 = migrasi ke versi 2, dan seterusnya.
    private static readonly string[] Migrations = { Schema, Migration2, Migration3, Migration4, Migration5, Migration6, Migration7, Migration8, Migration9, Migration10, Migration11 };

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

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = AppPaths.DatabasePath,
            ForeignKeys = true,
            DefaultTimeout = 30,
            Pooling = false
        }.ToString();

        using var conn = Open();
        using var cmd = conn.CreateCommand();
        // FULL memastikan transaksi yang sudah commit tetap aman jika listrik mati.
        cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL;";
        cmd.ExecuteNonQuery();

        var version = GetUserVersion(conn);
        if (version > CurrentSchemaVersion)
            throw new InvalidOperationException(
                $"Database dibuat oleh versi aplikasi yang lebih baru (skema {version}). " +
                "Perbarui aplikasi terlebih dahulu; jangan membuka data dengan versi lama.");

        if (databaseExisted && version < CurrentSchemaVersion)
            BackupBeforeMigration(conn);

        ApplyMigrations(conn, version);

        // Sinkronkan kategori lama dari produk yang sudah ada.
        cmd.CommandText = """
            INSERT OR IGNORE INTO categories(name)
            SELECT DISTINCT TRIM(category) FROM products WHERE TRIM(category) <> '';
            """;
        cmd.ExecuteNonQuery();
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
            tx.Commit();
        }
    }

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
        using var destination = new SqliteConnection($"Data Source={path};Pooling=False");
        destination.Open();
        source.BackupDatabase(destination);
    }

    public static SqliteConnection Open()
    {
        if (DatabaseAccess.RestartRequired)
            throw new InvalidOperationException("Data telah dipulihkan. Tutup dan buka kembali aplikasi.");
        var access = DatabaseAccess.Acquire(exclusive: false);
        if (string.IsNullOrEmpty(_connectionString))
        {
            _connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = AppPaths.DatabasePath,
                ForeignKeys = true,
                DefaultTimeout = 30,
                Pooling = false
            }.ToString();
        }

        var conn = new SqliteConnection(_connectionString);
        conn.StateChange += (_, e) => { if (e.CurrentState == System.Data.ConnectionState.Closed) access.Dispose(); };
        try
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000; PRAGMA synchronous=FULL;";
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
