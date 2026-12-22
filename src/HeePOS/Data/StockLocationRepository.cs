using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed class StockLocationRepository
{
    public List<StockLocation> GetLocations(bool includeInactive = false)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,code,name,is_default,active,created_at,kind FROM stock_locations" +
                          (includeInactive ? "" : " WHERE active=1") + " ORDER BY is_default DESC, name COLLATE NOCASE";
        using var reader = cmd.ExecuteReader();
        var list = new List<StockLocation>();
        while (reader.Read())
        {
            list.Add(new StockLocation
            {
                Id = reader.GetInt64(0), Code = reader.GetString(1), Name = reader.GetString(2),
                IsDefault = reader.GetInt64(3) != 0, Active = reader.GetInt64(4) != 0,
                CreatedAt = Db.ParseDate(reader.GetString(5)), Kind = reader.GetString(6)
            });
        }
        return list;
    }

    public long GetDefaultLocationId(SqliteConnection conn, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id FROM stock_locations WHERE is_default=1 LIMIT 1";
        var value = cmd.ExecuteScalar();
        if (value is null or DBNull)
            throw new InvalidOperationException("Lokasi stok utama belum tersedia. Pulihkan atau periksa database.");
        return Convert.ToInt64(value);
    }

    public StockLocation SaveLocation(StockLocation location)
    {
        OperatorSession.RequireManager();
        var code = (location.Code ?? "").Trim().ToUpperInvariant();
        var name = (location.Name ?? "").Trim();
        if (code.Length is < 2 or > 20 || name.Length == 0)
            throw new InvalidOperationException("Kode lokasi 2-20 karakter dan nama wajib diisi.");
        var kind = location.Kind == "gudang" ? "gudang" : "outlet";
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT id FROM stock_locations WHERE code=$c COLLATE NOCASE AND id<>$id LIMIT 1";
            check.AddParam("$c", code); check.AddParam("$id", location.Id);
            if (check.ExecuteScalar() is not null) throw new InvalidOperationException($"Kode lokasi {code} sudah dipakai.");
        }
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        if (location.Id == 0)
        {
            cmd.CommandText = "INSERT INTO stock_locations(code,name,is_default,active,created_at,kind) VALUES($c,$n,0,1,$now,$kind)";
            cmd.AddParam("$now", Db.Iso(DateTime.Now));
        }
        else
        {
            cmd.CommandText = "UPDATE stock_locations SET code=$c, name=$n, active=$a, kind=$kind WHERE id=$id AND is_default=0";
            cmd.AddParam("$a", location.Active ? 1 : 0);
            cmd.AddParam("$id", location.Id);
        }
        cmd.AddParam("$c", code);
        cmd.AddParam("$n", name);
        cmd.AddParam("$kind", kind);
        try
        {
            if (cmd.ExecuteNonQuery() == 0 && location.Id != 0)
                throw new InvalidOperationException("Lokasi utama tidak dapat diubah. Lokasi lain harus ada.");
        }
        catch (SqliteException) { throw new InvalidOperationException("Kode lokasi sudah dipakai."); }
        AuditLog.Write(conn, tx, "location.save", $"{code} — {name}");
        tx.Commit();
        return GetLocations(true).First(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    public void SetActive(long id, bool active)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT is_default FROM stock_locations WHERE id=$id";
            check.AddParam("$id", id);
            var value = check.ExecuteScalar();
            if (value is null) throw new InvalidOperationException("Lokasi tidak ditemukan.");
            if (Convert.ToInt64(value) == 1 && !active) throw new InvalidOperationException("Lokasi utama tidak dapat dinonaktifkan.");
        }
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE stock_locations SET active=$a WHERE id=$id";
        cmd.AddParam("$a", active ? 1 : 0); cmd.AddParam("$id", id);
        cmd.ExecuteNonQuery();
        AuditLog.Write(conn, tx, "location.active", $"#{id} aktif={active}");
        tx.Commit();
    }

    public List<ProductStock> GetProductStock(long productId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT ps.product_id, p.name, p.barcode, p.unit, ps.location_id, l.name, l.code,
                   ps.stock, ps.min_stock, ps.updated_at
            FROM product_stock ps
            JOIN products p ON p.id=ps.product_id
            JOIN stock_locations l ON l.id=ps.location_id
            WHERE ps.product_id=$p
            ORDER BY l.is_default DESC, l.name COLLATE NOCASE
            """;
        cmd.AddParam("$p", productId);
        using var reader = cmd.ExecuteReader();
        var list = new List<ProductStock>();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public List<ProductStock> GetLocationInventory(long locationId, string query = "", int limit = 500)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT ps.product_id, p.name, p.barcode, p.unit, ps.location_id, l.name, l.code,
                   ps.stock, ps.min_stock, ps.updated_at
            FROM product_stock ps
            JOIN products p ON p.id=ps.product_id
            JOIN stock_locations l ON l.id=ps.location_id
            WHERE ps.location_id=$l AND p.is_active=1
              AND ($q='' OR p.name LIKE $like OR p.barcode LIKE $like)
            ORDER BY p.name COLLATE NOCASE LIMIT $limit
            """;
        cmd.AddParam("$l", locationId);
        cmd.AddParam("$q", (query ?? "").Trim());
        cmd.AddParam("$like", $"%{(query ?? "").Trim()}%");
        cmd.AddParam("$limit", Math.Clamp(limit, 1, 1000));
        using var reader = cmd.ExecuteReader();
        var list = new List<ProductStock>();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    /// <summary>Transfer stok antar lokasi secara atomik; stok produk utama tetap sinkron dengan lokasi utama.</summary>
    public StockTransfer Transfer(long productId, long fromLocationId, long toLocationId, long qty, string note = "")
    {
        OperatorSession.RequireManager();
        if (qty <= 0) throw new InvalidOperationException("Jumlah transfer harus lebih dari nol.");
        if (fromLocationId == toLocationId) throw new InvalidOperationException("Lokasi asal dan tujuan harus berbeda.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        Product? product;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT * FROM products WHERE id=$id";
            cmd.AddParam("$id", productId);
            using var reader = cmd.ExecuteReader();
            product = reader.Read() ? ProductRepository.Map(reader) : null;
        }
        if (product is null) throw new InvalidOperationException("Produk tidak ditemukan.");
        if (product.IsStockless) throw new InvalidOperationException("Produk jasa tidak memiliki stok untuk ditransfer.");
        var defaultId = GetDefaultLocationId(conn, tx);
        var from = GetLocation(conn, tx, fromLocationId);
        var to = GetLocation(conn, tx, toLocationId);
        if (from is null || !from.Active || to is null || !to.Active)
            throw new InvalidOperationException("Lokasi asal/tujuan tidak ditemukan atau nonaktif.");

        var sourceStock = fromLocationId == defaultId
            ? Scalar(conn, tx, "SELECT stock FROM products WHERE id=$p", productId)
            : Scalar(conn, tx, "SELECT COALESCE((SELECT stock FROM product_stock WHERE product_id=$p AND location_id=$l),0)", productId, fromLocationId);
        if (sourceStock < qty)
            throw new InvalidOperationException($"Stok {product.Name} di {from.Name} hanya {sourceStock:N0} {product.Unit}.");

        var now = Db.Iso(DateTime.Now);
        if (fromLocationId == defaultId)
        {
            Exec(conn, tx, "UPDATE products SET stock=stock-$q, updated_at=$now WHERE id=$p", ("$q", qty), ("$now", now), ("$p", productId));
            StockBatchLedger.Take(conn, tx, productId, qty);
        }
        else
        {
            Exec(conn, tx, "UPDATE product_stock SET stock=stock-$q, updated_at=$now WHERE product_id=$p AND location_id=$l",
                ("$q", qty), ("$now", now), ("$p", productId), ("$l", fromLocationId));
        }

        if (toLocationId == defaultId)
        {
            Exec(conn, tx, "UPDATE products SET stock=stock+$q, updated_at=$now WHERE id=$p", ("$q", qty), ("$now", now), ("$p", productId));
            StockBatchLedger.Add(conn, tx, productId, qty, product.CostPrice);
        }
        else
        {
            Exec(conn, tx, """
                INSERT INTO product_stock(product_id,location_id,stock,min_stock,updated_at)
                VALUES($p,$l,$q,0,$now)
                ON CONFLICT(product_id,location_id) DO UPDATE SET stock=stock+excluded.stock, updated_at=excluded.updated_at
                """, ("$p", productId), ("$l", toLocationId), ("$q", qty), ("$now", now));
        }

        var number = DocumentNumbers.Next(conn, tx, "TRF", DateTime.Now);
        var uuid = SyncIds.NewUuid();
        long transferId;
        var operatorName = OperatorSession.Current?.Name ?? "Pemilik lokal";
        using (var insert = conn.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO stock_transfers(number,product_id,from_location_id,to_location_id,qty,unit_cost,note,operator_name,sync_uuid,created_at)
                VALUES($n,$p,$f,$t,$q,$c,$note,$op,$uuid,$now)
                RETURNING id
                """;
            insert.AddParam("$n", number); insert.AddParam("$p", productId);
            insert.AddParam("$f", fromLocationId); insert.AddParam("$t", toLocationId);
            insert.AddParam("$q", qty); insert.AddParam("$c", product.CostPrice);
            insert.AddParam("$note", (note ?? "").Trim()); insert.AddParam("$op", operatorName);
            insert.AddParam("$uuid", uuid); insert.AddParam("$now", now);
            transferId = Convert.ToInt64(insert.ExecuteScalar());
        }
        if (fromLocationId == defaultId)
            ProductRepository.InsertMovement(conn, productId, -qty, "transfer", number, product.CostPrice, $"Transfer ke {to.Name}", tx);
        if (toLocationId == defaultId)
            ProductRepository.InsertMovement(conn, productId, qty, "transfer", number, product.CostPrice, $"Transfer dari {from.Name}", tx);
        SyncRepository.LogChange(conn, tx, "stock_transfer", uuid, "upsert",
            new { number, productId, qty, from = from.Code, to = to.Code });
        SyncRepository.EnqueueOutbox(conn, tx, "stock_transfer", uuid, transferId.ToString());
        AuditLog.Write(conn, tx, "stock.transfer", $"{number}: {product.Name} {qty:N0} {from.Name} → {to.Name} {note}".Trim());
        tx.Commit();
        return GetTransfers(1, productId).FirstOrDefault() ?? throw new InvalidOperationException("Transfer tersimpan tetapi gagal dibaca.");
    }

    public List<StockTransfer> GetTransfers(int limit = 200, long? productId = null)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT t.id,t.number,t.product_id,p.name,p.unit,t.from_location_id,lf.name,
                   t.to_location_id,lt.name,t.qty,t.unit_cost,t.note,t.operator_name,t.sync_uuid,t.created_at
            FROM stock_transfers t
            JOIN products p ON p.id=t.product_id
            JOIN stock_locations lf ON lf.id=t.from_location_id
            JOIN stock_locations lt ON lt.id=t.to_location_id
            WHERE ($p IS NULL OR t.product_id=$p)
            ORDER BY t.id DESC LIMIT $limit
            """;
        cmd.AddParam("$p", productId);
        cmd.AddParam("$limit", Math.Clamp(limit, 1, 1000));
        using var reader = cmd.ExecuteReader();
        var list = new List<StockTransfer>();
        while (reader.Read())
        {
            list.Add(new StockTransfer
            {
                Id = reader.GetInt64(0), Number = reader.GetString(1), ProductId = reader.GetInt64(2),
                ProductName = reader.GetString(3), Unit = reader.GetString(4),
                FromLocationId = reader.GetInt64(5), FromLocationName = reader.GetString(6),
                ToLocationId = reader.GetInt64(7), ToLocationName = reader.GetString(8),
                Qty = reader.GetInt64(9), UnitCost = reader.GetInt64(10), Note = reader.GetString(11),
                OperatorName = reader.GetString(12), SyncUuid = reader.GetString(13),
                CreatedAt = Db.ParseDate(reader.GetString(14))
            });
        }
        return list;
    }

    public List<LocationValuation> GetValuationReport()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT l.id,l.code,l.name,l.is_default,l.kind,
                COALESCE((SELECT COUNT(*) FROM product_stock ps JOIN products p ON p.id=ps.product_id
                          WHERE ps.location_id=l.id AND p.is_active=1 AND p.is_stockless=0),0),
                COALESCE((SELECT SUM(ps.stock) FROM product_stock ps JOIN products p ON p.id=ps.product_id
                          WHERE ps.location_id=l.id AND p.is_active=1 AND p.is_stockless=0),0),
                COALESCE((SELECT SUM(ps.stock * p.cost_price) FROM product_stock ps JOIN products p ON p.id=ps.product_id
                          WHERE ps.location_id=l.id AND p.is_active=1 AND p.is_stockless=0),0),
                COALESCE((SELECT COUNT(*) FROM product_stock ps JOIN products p ON p.id=ps.product_id
                          WHERE ps.location_id=l.id AND p.is_active=1 AND p.is_stockless=0
                            AND ps.stock <= CASE WHEN l.is_default=1 THEN p.min_stock ELSE ps.min_stock END),0),
                COALESCE((SELECT SUM(CASE WHEN t.to_location_id=l.id THEN t.qty ELSE 0 END -
                                     CASE WHEN t.from_location_id=l.id THEN t.qty ELSE 0 END)
                          FROM stock_transfers t WHERE t.from_location_id=l.id OR t.to_location_id=l.id),0),
                CASE WHEN l.is_default=1 THEN
                    COALESCE((SELECT SUM(ABS(ps.stock - p.stock)) FROM product_stock ps JOIN products p ON p.id=ps.product_id
                              WHERE ps.location_id=l.id AND p.is_active=1 AND p.is_stockless=0),0)
                ELSE
                    COALESCE((SELECT SUM(ps.stock) FROM product_stock ps WHERE ps.location_id=l.id),0) -
                    COALESCE((SELECT SUM(CASE WHEN t.to_location_id=l.id THEN t.qty ELSE 0 END -
                                         CASE WHEN t.from_location_id=l.id THEN t.qty ELSE 0 END)
                              FROM stock_transfers t WHERE t.from_location_id=l.id OR t.to_location_id=l.id),0)
                END
            FROM stock_locations l WHERE l.active=1 ORDER BY l.is_default DESC, l.name COLLATE NOCASE
            """;
        using var reader = cmd.ExecuteReader();
        var list = new List<LocationValuation>();
        while (reader.Read())
        {
            list.Add(new LocationValuation
            {
                LocationId = reader.GetInt64(0), Code = reader.GetString(1), Name = reader.GetString(2),
                IsDefault = reader.GetInt64(3) != 0, Kind = reader.GetString(4),
                ProductCount = reader.GetInt32(5), TotalQty = reader.GetInt64(6), TotalValue = reader.GetInt64(7),
                LowStockCount = reader.GetInt32(8), NetTransferQty = reader.GetInt64(9), VarianceQty = reader.GetInt64(10)
            });
        }
        return list;
    }

    private static StockLocation? GetLocation(SqliteConnection conn, SqliteTransaction tx, long id)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id,code,name,is_default,active,created_at,kind FROM stock_locations WHERE id=$id";
        cmd.AddParam("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? new StockLocation
        {
            Id = reader.GetInt64(0), Code = reader.GetString(1), Name = reader.GetString(2),
            IsDefault = reader.GetInt64(3) != 0, Active = reader.GetInt64(4) != 0,
            CreatedAt = Db.ParseDate(reader.GetString(5)), Kind = reader.GetString(6)
        } : null;
    }

    private static long Scalar(SqliteConnection conn, SqliteTransaction tx, string sql, long productId, long? locationId = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx; cmd.CommandText = sql;
        cmd.AddParam("$p", productId);
        if (locationId.HasValue) cmd.AddParam("$l", locationId.Value);
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    private static void Exec(SqliteConnection conn, SqliteTransaction tx, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx; cmd.CommandText = sql;
        foreach (var arg in args) cmd.AddParam(arg.Name, arg.Value);
        cmd.ExecuteNonQuery();
    }

    private static ProductStock Map(SqliteDataReader r) => new()
    {
        ProductId = r.GetInt64(0), ProductName = r.GetString(1), Barcode = r.GetString(2), Unit = r.GetString(3),
        LocationId = r.GetInt64(4), LocationName = r.GetString(5), LocationCode = r.GetString(6),
        Stock = r.GetInt64(7), MinStock = r.GetInt64(8), UpdatedAt = Db.ParseDate(r.GetString(9))
    };
}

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
