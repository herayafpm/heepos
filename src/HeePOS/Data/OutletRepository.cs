using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

/// <summary>Outlet/toko untuk atribusi penjualan, kas, biaya, pembelian, dan laporan konsolidasi.</summary>
public sealed class OutletRepository
{
    public List<Outlet> GetAll(bool includeInactive = false)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,code,name,address,phone,is_default,active,created_at,db_path FROM outlets" +
                          (includeInactive ? "" : " WHERE active=1") + " ORDER BY is_default DESC, name COLLATE NOCASE";
        using var reader = cmd.ExecuteReader();
        var list = new List<Outlet>();
        while (reader.Read())
        {
            list.Add(new Outlet
            {
                Id = reader.GetInt64(0), Code = reader.GetString(1), Name = reader.GetString(2),
                Address = reader.GetString(3), Phone = reader.GetString(4), IsDefault = reader.GetInt64(5) != 0,
                Active = reader.GetInt64(6) != 0, CreatedAt = Db.ParseDate(reader.GetString(7)), DbPath = reader.GetString(8)
            });
        }
        return list;
    }

    public static long GetDefaultId(SqliteConnection conn, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id FROM outlets WHERE is_default=1 LIMIT 1";
        var value = cmd.ExecuteScalar();
        return value is null or DBNull ? 1 : Convert.ToInt64(value);
    }

    public static long GetCurrentId(SqliteConnection conn, SqliteTransaction? tx = null)
    {
        string? raw;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT value FROM settings WHERE key='outlet.current'";
            raw = cmd.ExecuteScalar() as string;
        }
        if (long.TryParse(raw, out var id))
        {
            using var check = conn.CreateCommand();
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM outlets WHERE id=$id AND active=1";
            check.AddParam("$id", id);
            if (Convert.ToInt64(check.ExecuteScalar()) == 1) return id;
        }
        return GetDefaultId(conn, tx);
    }

    public Outlet? GetByCode(string code)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,code,name,address,phone,is_default,active,created_at,db_path FROM outlets WHERE code=$c COLLATE NOCASE LIMIT 1";
        cmd.AddParam("$c", (code ?? "").Trim());
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        return new Outlet
        {
            Id = reader.GetInt64(0), Code = reader.GetString(1), Name = reader.GetString(2),
            Address = reader.GetString(3), Phone = reader.GetString(4), IsDefault = reader.GetInt64(5) != 0,
            Active = reader.GetInt64(6) != 0, CreatedAt = Db.ParseDate(reader.GetString(7)), DbPath = reader.GetString(8)
        };
    }

    public void UpdateDbPath(long id, string dbPath)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE outlets SET db_path=$p WHERE id=$id";
        cmd.AddParam("$p", dbPath ?? ""); cmd.AddParam("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Outlet tidak ditemukan.");
        AuditLog.Write(conn, tx, "outlet.db", $"Outlet #{id} database terpisah: {dbPath}");
        tx.Commit();
    }

    public Outlet? GetById(long id)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,code,name,address,phone,is_default,active,created_at,db_path FROM outlets WHERE id=$id";
        cmd.AddParam("$id", id);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        return new Outlet
        {
            Id = reader.GetInt64(0), Code = reader.GetString(1), Name = reader.GetString(2),
            Address = reader.GetString(3), Phone = reader.GetString(4), IsDefault = reader.GetInt64(5) != 0,
            Active = reader.GetInt64(6) != 0, CreatedAt = Db.ParseDate(reader.GetString(7)), DbPath = reader.GetString(8)
        };
    }

    public void SetCurrent(long id)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM outlets WHERE id=$id AND active=1";
            check.AddParam("$id", id);
            if (Convert.ToInt64(check.ExecuteScalar()) != 1) throw new InvalidOperationException("Outlet tidak ditemukan atau nonaktif.");
        }
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO settings(key,value) VALUES('outlet.current',$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
        cmd.AddParam("$v", id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
        AuditLog.Write(conn, tx, "outlet.current", $"Outlet aktif #{id}");
        tx.Commit();
    }

    public Outlet Save(Outlet outlet)
    {
        OperatorSession.RequireManager();
        var code = (outlet.Code ?? "").Trim().ToUpperInvariant();
        var name = (outlet.Name ?? "").Trim();
        if (code.Length is < 2 or > 20 || name.Length == 0)
            throw new InvalidOperationException("Kode outlet 2-20 karakter dan nama wajib diisi.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        if (outlet.Id == 0)
        {
            using var check = conn.CreateCommand();
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM outlets WHERE code=$c COLLATE NOCASE";
            check.AddParam("$c", code);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) throw new InvalidOperationException($"Kode outlet {code} sudah dipakai.");
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO outlets(code,name,address,phone,is_default,active,created_at)
                VALUES($c,$n,$a,$p,0,$active,$now)
                """;
            insert.AddParam("$c", code); insert.AddParam("$n", name);
            insert.AddParam("$a", (outlet.Address ?? "").Trim()); insert.AddParam("$p", (outlet.Phone ?? "").Trim());
            insert.AddParam("$active", outlet.Active ? 1 : 0); insert.AddParam("$now", Db.Iso(DateTime.Now));
            insert.ExecuteNonQuery();
            AuditLog.Write(conn, tx, "outlet.add", $"{code} - {name}");
        }
        else
        {
            var current = GetByIdInternal(conn, tx, outlet.Id) ?? throw new InvalidOperationException("Outlet tidak ditemukan.");
            if (current.IsDefault && (!outlet.Active || !code.Equals(current.Code, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Outlet pusat tidak dapat dinonaktifkan atau diubah kodenya.");
            using var check = conn.CreateCommand();
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM outlets WHERE code=$c COLLATE NOCASE AND id<>$id";
            check.AddParam("$c", code); check.AddParam("$id", outlet.Id);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) throw new InvalidOperationException($"Kode outlet {code} sudah dipakai.");
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = "UPDATE outlets SET code=$c,name=$n,address=$a,phone=$p,active=$active WHERE id=$id";
            update.AddParam("$c", code); update.AddParam("$n", name);
            update.AddParam("$a", (outlet.Address ?? "").Trim()); update.AddParam("$p", (outlet.Phone ?? "").Trim());
            update.AddParam("$active", outlet.Active ? 1 : 0); update.AddParam("$id", outlet.Id);
            update.ExecuteNonQuery();
            AuditLog.Write(conn, tx, "outlet.update", $"{code} - {name}");
        }
        tx.Commit();
        return GetAll(true).First(o => o.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    public List<OutletReportRow> GetReport(DateTime from, DateTime to)
    {
        if (to.Date < from.Date) throw new InvalidOperationException("Periode tidak valid.");
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT o.id,o.code,o.name,
                COALESCE((SELECT COUNT(*) FROM sales s WHERE s.outlet_id=o.id AND s.status='Completed'
                          AND s.created_at>=$f AND s.created_at<$t),0),
                COALESCE((SELECT SUM(s.total) FROM sales s WHERE s.outlet_id=o.id AND s.status='Completed'
                          AND s.created_at>=$f AND s.created_at<$t),0),
                COALESCE((SELECT SUM(s.total-s.tax_amount-s.cost_total) FROM sales s WHERE s.outlet_id=o.id AND s.status='Completed'
                          AND s.created_at>=$f AND s.created_at<$t),0),
                COALESCE((SELECT SUM(CASE WHEN s.payment_method='Tunai' THEN s.total ELSE 0 END) FROM sales s
                          WHERE s.outlet_id=o.id AND s.status='Completed' AND s.created_at>=$f AND s.created_at<$t),0),
                COALESCE((SELECT SUM(e.amount) FROM operating_expenses e
                          LEFT JOIN expense_cancellations x ON x.expense_id=e.id
                          WHERE e.outlet_id=o.id AND x.id IS NULL AND e.created_at>=$f AND e.created_at<$t),0),
                COALESCE((SELECT SUM(s.opening_cash + COALESCE((SELECT SUM(m.amount) FROM cash_movements m WHERE m.shift_id=s.id),0))
                          FROM cash_shifts s WHERE s.outlet_id=o.id AND s.status='Open'),0)
            FROM outlets o WHERE o.active=1 ORDER BY o.is_default DESC, o.name COLLATE NOCASE
            """;
        cmd.AddParam("$f", Db.Iso(from.Date)); cmd.AddParam("$t", Db.Iso(to.Date.AddDays(1)));
        using var reader = cmd.ExecuteReader();
        var list = new List<OutletReportRow>();
        while (reader.Read())
        {
            list.Add(new OutletReportRow
            {
                OutletId = reader.GetInt64(0), Code = reader.GetString(1), Name = reader.GetString(2),
                Transactions = reader.GetInt32(3), NetSales = reader.GetInt64(4), Profit = reader.GetInt64(5),
                CashSales = reader.GetInt64(6), Expenses = reader.GetInt64(7), OpenShiftCash = reader.GetInt64(8)
            });
        }
        return list;
    }

    private static Outlet? GetByIdInternal(SqliteConnection conn, SqliteTransaction tx, long id)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id,code,name,address,phone,is_default,active,created_at,db_path FROM outlets WHERE id=$id";
        cmd.AddParam("$id", id);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        return new Outlet
        {
            Id = reader.GetInt64(0), Code = reader.GetString(1), Name = reader.GetString(2),
            Address = reader.GetString(3), Phone = reader.GetString(4), IsDefault = reader.GetInt64(5) != 0,
            Active = reader.GetInt64(6) != 0, CreatedAt = Db.ParseDate(reader.GetString(7)), DbPath = reader.GetString(8)
        };
    }
}
