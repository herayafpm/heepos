using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed class SupplierProductRepository
{
    public List<SupplierProduct> GetForProduct(long productId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT sp.product_id, sp.supplier_id, s.name, p.name, p.unit, sp.supplier_sku, sp.last_cost,
                   sp.lead_days, sp.preferred, sp.note, sp.updated_at,
                   COALESCE((SELECT CAST(ROUND(poi.unit_cost * 1.0 / MAX(1, poi.unit_factor)) AS INTEGER)
                        FROM purchase_order_items poi JOIN purchase_orders po ON po.id=poi.purchase_order_id
                        WHERE poi.product_id=sp.product_id AND po.supplier_id=sp.supplier_id
                        ORDER BY po.id DESC LIMIT 1),0) AS latest_cost,
                   (SELECT po.order_date FROM purchase_order_items poi JOIN purchase_orders po ON po.id=poi.purchase_order_id
                        WHERE poi.product_id=sp.product_id AND po.supplier_id=sp.supplier_id
                        ORDER BY po.id DESC LIMIT 1) AS latest_date
            FROM supplier_products sp
            JOIN suppliers s ON s.id=sp.supplier_id
            JOIN products p ON p.id=sp.product_id
            WHERE sp.product_id=$p
            ORDER BY sp.preferred DESC, CASE WHEN sp.last_cost>0 THEN sp.last_cost ELSE 999999999999 END, s.name COLLATE NOCASE
            """;
        cmd.AddParam("$p", productId);
        using var reader = cmd.ExecuteReader();
        var list = new List<SupplierProduct>();
        while (reader.Read())
        {
            list.Add(new SupplierProduct
            {
                ProductId = reader.GetInt64(0), SupplierId = reader.GetInt64(1), SupplierName = reader.GetString(2),
                ProductName = reader.GetString(3), Unit = reader.GetString(4), SupplierSku = reader.GetString(5),
                LastCost = reader.GetInt64(6), LeadDays = reader.GetInt32(7), Preferred = reader.GetInt64(8) != 0,
                Note = reader.GetString(9), UpdatedAt = Db.ParseDate(reader.GetString(10)),
                LatestPoCost = reader.GetInt64(11),
                LatestPoDate = reader.IsDBNull(12) ? null : Db.ParseDate(reader.GetString(12))
            });
        }
        return list;
    }

    public List<SupplierProduct> GetAll()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT sp.product_id, sp.supplier_id, s.name, p.name, p.unit, sp.supplier_sku, sp.last_cost,
                   sp.lead_days, sp.preferred, sp.note, sp.updated_at, 0, NULL
            FROM supplier_products sp
            JOIN suppliers s ON s.id=sp.supplier_id
            JOIN products p ON p.id=sp.product_id
            ORDER BY p.name COLLATE NOCASE, sp.preferred DESC
            """;
        using var reader = cmd.ExecuteReader();
        var list = new List<SupplierProduct>();
        while (reader.Read())
        {
            list.Add(new SupplierProduct
            {
                ProductId = reader.GetInt64(0), SupplierId = reader.GetInt64(1), SupplierName = reader.GetString(2),
                ProductName = reader.GetString(3), Unit = reader.GetString(4), SupplierSku = reader.GetString(5),
                LastCost = reader.GetInt64(6), LeadDays = reader.GetInt32(7), Preferred = reader.GetInt64(8) != 0,
                Note = reader.GetString(9), UpdatedAt = Db.ParseDate(reader.GetString(10))
            });
        }
        return list;
    }

    public void Save(long productId, long supplierId, string sku, long lastCost, int leadDays, bool preferred, string note)
    {
        OperatorSession.RequireManager();
        if (lastCost < 0 || leadDays < 0) throw new InvalidOperationException("Harga dan lead time tidak boleh negatif.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT (SELECT COUNT(*) FROM products WHERE id=$p) + (SELECT COUNT(*) FROM suppliers WHERE id=$s)";
            check.AddParam("$p", productId); check.AddParam("$s", supplierId);
            if (Convert.ToInt64(check.ExecuteScalar()) != 2) throw new InvalidOperationException("Produk atau pemasok tidak ditemukan.");
        }
        if (preferred)
        {
            using var clear = conn.CreateCommand();
            clear.Transaction = tx;
            clear.CommandText = "UPDATE supplier_products SET preferred=0 WHERE product_id=$p";
            clear.AddParam("$p", productId);
            clear.ExecuteNonQuery();
        }
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO supplier_products(product_id,supplier_id,supplier_sku,last_cost,lead_days,preferred,note,updated_at)
            VALUES($p,$s,$sku,$cost,$lead,$pref,$note,$now)
            ON CONFLICT(product_id,supplier_id) DO UPDATE SET supplier_sku=excluded.supplier_sku,
                last_cost=excluded.last_cost, lead_days=excluded.lead_days, preferred=excluded.preferred,
                note=excluded.note, updated_at=excluded.updated_at
            """;
        cmd.AddParam("$p", productId); cmd.AddParam("$s", supplierId); cmd.AddParam("$sku", (sku ?? "").Trim());
        cmd.AddParam("$cost", lastCost); cmd.AddParam("$lead", leadDays); cmd.AddParam("$pref", preferred ? 1 : 0);
        cmd.AddParam("$note", (note ?? "").Trim()); cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
        AuditLog.Write(conn, tx, "supplier.product", $"produk #{productId}, pemasok #{supplierId}, harga {lastCost:N0}");
        tx.Commit();
    }

    public void Remove(long productId, long supplierId)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM supplier_products WHERE product_id=$p AND supplier_id=$s";
        cmd.AddParam("$p", productId); cmd.AddParam("$s", supplierId);
        if (cmd.ExecuteNonQuery() == 0) throw new InvalidOperationException("Relasi produk-pemasok tidak ditemukan.");
        AuditLog.Write(conn, tx, "supplier.product.remove", $"produk #{productId}, pemasok #{supplierId}");
        tx.Commit();
    }

    internal static void RecordPurchasePrice(SqliteConnection conn, SqliteTransaction tx, long productId,
        long supplierId, long baseUnitCost, string sku = "")
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO supplier_products(product_id,supplier_id,supplier_sku,last_cost,lead_days,preferred,note,updated_at)
            VALUES($p,$s,$sku,$cost,0,0,'Harga dari penerimaan PO',$now)
            ON CONFLICT(product_id,supplier_id) DO UPDATE SET last_cost=excluded.last_cost,
                supplier_sku=CASE WHEN excluded.supplier_sku<>'' THEN excluded.supplier_sku ELSE supplier_sku END,
                updated_at=excluded.updated_at
            """;
        cmd.AddParam("$p", productId); cmd.AddParam("$s", supplierId); cmd.AddParam("$sku", sku ?? "");
        cmd.AddParam("$cost", baseUnitCost); cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
    }
}
