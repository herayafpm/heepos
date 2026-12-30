using System.IO;
using Microsoft.Data.Sqlite;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Services;

/// <summary>
/// Host multi-outlet: setiap outlet dapat memiliki database SQLCipher sendiri di bawah
/// folder data host. Database utama tetap menjadi outlet pusat; database outlet tambahan
/// dibuat dengan menyalin master awal (produk, satuan, batch, member, pemasok, voucher,
/// gift card, aturan harga) lalu dikelola terpisah.
/// </summary>
public static class OutletDatabaseService
{
    public static string ResolveFullPath(string configuredPath)
    {
        var path = (configuredPath ?? "").Trim();
        if (path.Length == 0) return AppPaths.DatabasePath;
        return Path.IsPathRooted(path) ? Path.GetFullPath(path) : Path.GetFullPath(Path.Combine(AppPaths.DataDirectory, path));
    }

    /// <summary>
    /// Mengembalikan path database untuk kode outlet; null berarti database utama (outlet pusat).
    /// Outlet non-pusat tanpa database terpisah ditolak agar tidak diam-diam memakai data pusat.
    /// </summary>
    /// <summary>Kode outlet pusat/default host untuk permintaan tanpa kode outlet.</summary>
    public static string GetDefaultCode()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT code FROM outlets WHERE is_default=1 LIMIT 1";
        return (cmd.ExecuteScalar() as string ?? "PUSAT").Trim().ToUpperInvariant();
    }

    // Fungsi ini memeriksa outlet di database aktif; pastikan dipanggil sebelum scope outlet berubah.
    public static string? ResolveDatabasePath(string outletCode, bool initializeDatabase = true)
    {
        string configured;
        var isDefault = false;
        using (var conn = Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            if (string.IsNullOrWhiteSpace(outletCode))
            {
                cmd.CommandText = "SELECT db_path,is_default FROM outlets WHERE is_default=1 LIMIT 1";
            }
            else
            {
                cmd.CommandText = "SELECT db_path,is_default FROM outlets WHERE code=$c COLLATE NOCASE AND active=1 LIMIT 1";
                cmd.AddParam("$c", outletCode.Trim());
            }
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) throw new InvalidOperationException($"Outlet \"{outletCode}\" tidak terdaftar di host.");
            configured = reader.IsDBNull(0) ? "" : reader.GetString(0);
            isDefault = !reader.IsDBNull(1) && reader.GetInt64(1) != 0;
        }
        if (string.IsNullOrWhiteSpace(configured))
        {
            if (isDefault) return null;
            throw new InvalidOperationException($"Outlet \"{outletCode}\" belum memiliki database terpisah.");
        }
        var full = ResolveFullPath(configured);
        if (initializeDatabase)
        {
            Db.InitializeDatabaseFile(full);
        }
        else if (!File.Exists(full))
        {
            throw new InvalidOperationException($"File database outlet \"{outletCode}\" tidak ditemukan.");
        }
        return full;
    }

    public static string CreateOutletDatabase(Outlet outlet)
    {
        OperatorSession.RequireManager();
        if (outlet.IsDefault) throw new InvalidOperationException("Outlet pusat memakai database utama host.");
        if (outlet.HasSeparateDatabase) return ResolveFullPath(outlet.DbPath);
        var relative = Path.Combine("outlets", Sanitize(outlet.Code), "pos.db");
        var full = ResolveFullPath(relative);
        if (File.Exists(full)) throw new InvalidOperationException(
            $"File database outlet sudah ada: {full}. Hapus/arsipkan file lama atau gunakan kode outlet lain.");
        Db.InitializeDatabaseFile(full);
        CopyMasterData(full, outlet);
        new OutletRepository().UpdateDbPath(outlet.Id, relative.Replace('\\', '/'));
        AppLog.Info("outlet", $"Database outlet dibuat outlet={outlet.Code} path={relative}");
        return full;
    }

    private static void CopyMasterData(string targetPath, Outlet outlet)
    {
        using var source = Db.Open();
        using var target = new SqliteConnection(Db.BuildConnectionString(targetPath));
        target.Open();
        Db.ApplyKey(target, Db.DatabaseKeySql);
        using (var pragma = target.CreateCommand())
        {
            pragma.CommandText = "PRAGMA busy_timeout=10000;";
            pragma.ExecuteNonQuery();
        }
        // Salin per tabel dari koneksi sumber agar tidak memerlukan ATTACH lintas-kunci.
        CopyTable(source, target, "categories", "name", useReplace: true);
        CopyTable(source, target, "products",
            "id,barcode,scale_plu,name,category,unit,cost_price,sell_price,stock,min_stock,track_expiry,is_active,created_at,updated_at,is_favorite,is_stockless,sync_uuid");
        CopyTable(source, target, "product_units",
            "id,product_id,name,barcode,factor,sell_price,is_active");
        CopyTable(source, target, "product_batches",
            "id,product_id,expiry_date,qty_remaining,unit_cost,created_at");
        CopyTable(source, target, "members",
            "id,code,name,phone,email,address,points,total_spend,is_active,note,created_at,updated_at,credit_limit,sync_uuid");
        CopyTable(source, target, "suppliers",
            "id,name,phone,address,note,is_active,created_at,updated_at,sync_uuid");
        CopyTable(source, target, "supplier_products",
            "product_id,supplier_id,supplier_sku,last_cost,lead_days,preferred,note,updated_at");
        CopyTable(source, target, "member_tiers",
            "id,name,min_spend,discount_percent,point_multiplier,created_at", deleteFirst: true);
        CopyTable(source, target, "vouchers",
            "id,code,name,kind,value,min_purchase,max_discount,starts_at,ends_at,active,usage_limit,used_count,member_only,sync_uuid,created_at,updated_at");
        CopyTable(source, target, "gift_cards",
            "id,code,initial_balance,balance,active,expires_at,sync_uuid,created_at,updated_at");
        CopyTable(source, target, "price_rules",
            "id,product_id,unit_id,title,min_qty,price,member_only,starts,ends,active,source_key");
        CopyTable(source, target, "markdown_rules",
            "id,name,days_before,discount_percent,active,created_at", deleteFirst: true);

        CopySettings(source, target);
        using (var outletCmd = target.CreateCommand())
        {
            outletCmd.CommandText = """
                DELETE FROM outlets;
                INSERT INTO outlets(code,name,address,phone,is_default,active,created_at,db_path)
                VALUES($c,$n,$a,$p,1,1,$now,'');
                INSERT OR REPLACE INTO settings(key,value) VALUES('outlet.current',(SELECT CAST(id AS TEXT) FROM outlets WHERE is_default=1));
                INSERT OR REPLACE INTO settings(key,value) VALUES('store.name',$n),('store.address',$a),('store.phone',$p);
                """;
            outletCmd.AddParam("$c", outlet.Code); outletCmd.AddParam("$n", outlet.Name);
            outletCmd.AddParam("$a", outlet.Address ?? ""); outletCmd.AddParam("$p", outlet.Phone ?? "");
            outletCmd.AddParam("$now", Db.Iso(DateTime.Now));
            outletCmd.ExecuteNonQuery();
        }
        using (var audit = target.CreateCommand())
        {
            audit.CommandText = "INSERT INTO audit_logs(action,detail,created_at) VALUES('outlet.init',$detail,$now)";
            audit.AddParam("$detail", $"Database outlet {outlet.Code} dibuat dari master pusat");
            audit.AddParam("$now", Db.Iso(DateTime.Now));
            audit.ExecuteNonQuery();
        }
    }

    private static void CopyTable(SqliteConnection source, SqliteConnection target, string table, string columns,
        bool useReplace = false, bool deleteFirst = false)
    {
        var list = new List<object?[]>();
        using (var read = source.CreateCommand())
        {
            read.CommandText = $"SELECT {columns} FROM {table}";
            using var reader = read.ExecuteReader();
            while (reader.Read())
            {
                var row = new object?[reader.FieldCount];
                for (var i = 0; i < row.Length; i++) row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                list.Add(row);
            }
        }
        if (list.Count == 0 && !deleteFirst) return;
        using var tx = target.BeginTransaction();
        if (deleteFirst)
        {
            using var del = target.CreateCommand();
            del.Transaction = tx;
            del.CommandText = $"DELETE FROM {table}";
            del.ExecuteNonQuery();
        }
        if (list.Count > 0)
        {
            var placeholders = string.Join(",", columns.Split(',').Select((_, i) => "$p" + i));
            using var insert = target.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = $"{(useReplace ? "INSERT OR REPLACE" : "INSERT")} INTO {table}({columns}) VALUES({placeholders})";
            var parameters = new SqliteParameter[list[0].Length];
            for (var i = 0; i < parameters.Length; i++) parameters[i] = insert.Parameters.Add("$p" + i, SqliteType.Text);
            foreach (var row in list)
            {
                for (var i = 0; i < row.Length; i++) parameters[i].Value = row[i] ?? DBNull.Value;
                insert.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    private static void CopySettings(SqliteConnection source, SqliteConnection target)
    {
        using var tx = target.BeginTransaction();
        using (var del = target.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM settings WHERE key NOT LIKE 'sync.%'";
            del.ExecuteNonQuery();
        }
        using (var copy = target.CreateCommand())
        {
            copy.Transaction = tx;
            copy.CommandText = """
                INSERT OR REPLACE INTO settings(key,value)
                VALUES('store.name',$name),('store.address',$address),('store.phone',$phone)
                """;
            using var read = source.CreateCommand();
            read.CommandText = "SELECT key,value FROM settings WHERE key IN ('store.name','store.address','store.phone')";
            var values = new Dictionary<string, string>();
            using (var r = read.ExecuteReader())
                while (r.Read()) values[r.GetString(0)] = r.GetString(1);
            copy.AddParam("$name", values.GetValueOrDefault("store.name", "Toko"));
            copy.AddParam("$address", values.GetValueOrDefault("store.address", ""));
            copy.AddParam("$phone", values.GetValueOrDefault("store.phone", ""));
            copy.ExecuteNonQuery();
        }
        // Salin pengaturan operasional penting dari sumber (tanpa identitas toko yang akan ditimpa outlet).
        var keys = new[]
        {
            "tax.enabled", "tax.rate", "tax.included", "receipt.profile", "receipt.custom_width_mm",
            "receipt.footer", "receipt.auto_print", "member.earn_every", "member.redeem_value",
            "payment.cash", "payment.qris", "payment.transfer", "transfer.accounts", "cash.rounding_step",
            "display.customer", "drawer.enabled", "drawer.printer", "drawer.pin",
            "scale.enabled", "scale.prefix", "scale.mode", "scale.value_digits", "scale.price_per",
            "qris.payload", "qris.merchant"
        };
        foreach (var key in keys)
        {
            string? value;
            using var read = source.CreateCommand();
            read.CommandText = "SELECT value FROM settings WHERE key=$k";
            read.AddParam("$k", key);
            value = read.ExecuteScalar() as string;
            if (value is null) continue;
            using var put = target.CreateCommand();
            put.Transaction = tx;
            put.CommandText = "INSERT OR REPLACE INTO settings(key,value) VALUES($k,$v)";
            put.AddParam("$k", key); put.AddParam("$v", value);
            put.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static string Sanitize(string code)
    {
        var cleaned = new string(code.Where(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-').ToArray());
        return cleaned.Length == 0 ? "OUTLET" : cleaned.ToUpperInvariant();
    }
}
