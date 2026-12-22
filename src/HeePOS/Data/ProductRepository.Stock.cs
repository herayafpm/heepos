using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed partial class ProductRepository
{
    public void SetActive(long id, bool active)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE products SET is_active = $a, updated_at = $u WHERE id = $id";
        cmd.AddParam("$a", active ? 1 : 0);
        cmd.AddParam("$u", Db.Iso(DateTime.Now));
        cmd.AddParam("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Data tidak ditemukan.");
        using var sync = conn.CreateCommand();
        sync.Transaction = tx;
        sync.CommandText = "SELECT sync_uuid FROM products WHERE id=$id";
        sync.AddParam("$id", id);
        var uuid = sync.ExecuteScalar() as string ?? "";
        SyncRepository.EnqueueOutbox(conn, tx, "product", uuid, id.ToString());
        AuditLog.Write(conn, tx, "product.active", $"#product {id}, aktif={active}");
        tx.Commit();
    }

    /// <summary>Produk untuk tombol cepat di Kasir.</summary>
    public List<Product> GetFavorites(int limit = 60)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM products WHERE is_active = 1 AND is_favorite = 1 ORDER BY name COLLATE NOCASE LIMIT $limit";
        cmd.AddParam("$limit", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<Product>();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    internal static void RequireStocked(Product product)
    {
        if (product.IsStockless)
            throw new InvalidOperationException($"\"{product.Name}\" adalah jasa (tanpa stok); persediaannya tidak dicatat.");
    }

    /// <summary>
    /// Penerimaan banyak barang sekaligus (hasil scan gudang). Jumlah kemasan dikalikan isi satuan,
    /// harga beli per kemasan dibagi ke satuan dasar. Semua baris tersimpan atau tidak sama sekali.
    /// </summary>
    public void ReceiveGoods(IReadOnlyList<GoodsReceiptLine> lines, string supplier)
    {
        if (lines.Count == 0) throw new InvalidOperationException("Belum ada barang yang di-scan.");

        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);

        foreach (var line in lines)
        {
            if (line.Packs <= 0 || line.PackCost < 0)
                throw new InvalidOperationException("Jumlah harus lebih dari nol dan harga beli tidak negatif.");

            var note = "";
            if (line.UnitId is long unitId)
            {
                var unit = ProductUnitRepository.Get(conn, tx, unitId);
                if (unit is null || !unit.IsActive || unit.ProductId != line.ProductId || unit.Factor != line.Factor)
                    throw new InvalidOperationException("Satuan barang berubah atau nonaktif. Scan ulang barang tersebut.");
                note = $"{line.Packs:N0} {unit.Name} (isi {unit.Factor:N0})";
            }
            else if (line.Factor != 1)
                throw new InvalidOperationException("Isi satuan dasar harus 1.");

            // Pembulatan setengah ke atas ke rupiah penuh per satuan dasar.
            var unitCost = checked(line.PackCost + line.Factor / 2) / line.Factor;
            ApplyStockIn(conn, tx, line.ProductId, checked(line.Packs * line.Factor), unitCost,
                supplier, line.Expiry, note);
        }
        tx.Commit();
        AppLog.Info("stock", $"Terima barang: {lines.Count} baris");
    }

    private static void ApplyStockIn(SqliteConnection conn, SqliteTransaction tx, long productId, long qty,
        long unitCost, string supplier, DateTime? expiry, string note)
    {
        var product = GetForUpdate(conn, tx, productId)
            ?? throw new InvalidOperationException("Produk tidak ditemukan.");
        RequireStocked(product);

        var newStock = product.Stock + qty;
        var newCost = unitCost > 0
            ? EqWeightedCost(product.Stock, product.CostPrice, qty, unitCost)
            : product.CostPrice;

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE products SET stock = $stock, cost_price = $cost, updated_at = $u WHERE id = $id
                """;
            cmd.AddParam("$stock", newStock);
            cmd.AddParam("$cost", newCost);
            cmd.AddParam("$u", Db.Iso(DateTime.Now));
            cmd.AddParam("$id", productId);
            cmd.ExecuteNonQuery();
        }

        var reference = string.IsNullOrWhiteSpace(supplier) ? "" : $"Pemasok: {supplier}";
        InsertMovement(conn, productId, qty, "in", reference, unitCost, note, tx);

        StockBatchLedger.Add(conn, tx, productId, qty, unitCost, expiry);
        if (expiry.HasValue)
        {
            using var tracking = conn.CreateCommand(); tracking.Transaction = tx;
            tracking.CommandText = "UPDATE products SET track_expiry=1 WHERE id=$id";
            tracking.AddParam("$id", productId); tracking.ExecuteNonQuery();
        }

        AuditLog.Write(conn, tx, "stock.in", $"{product.Name} +{qty:N0}" +
            (unitCost > 0 ? $", biaya {unitCost:N0}" : "") +
            (expiry.HasValue ? $", kedaluwarsa {expiry.Value:dd/MM/yyyy}" : ""));
    }

    public void StockIn(long productId, long qty, long unitCost, string supplier, DateTime? expiry, string note)
    {
        if (qty <= 0) throw new ArgumentException("Jumlah stok masuk harus lebih dari nol.");

        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);

        ApplyStockIn(conn, tx, productId, qty, unitCost, supplier, expiry, note);
        tx.Commit();

    }

    public void AdjustStock(long productId, long delta, string note)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        var product = GetForUpdate(conn, tx, productId)
            ?? throw new InvalidOperationException("Produk tidak ditemukan.");
        RequireStocked(product);
        if (product.Stock + delta < 0)
            throw new InvalidOperationException("Stok tidak boleh menjadi negatif.");

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE products SET stock = stock + $d, updated_at = $u WHERE id = $id";
            cmd.AddParam("$d", delta);
            cmd.AddParam("$u", Db.Iso(DateTime.Now));
            cmd.AddParam("$id", productId);
            cmd.ExecuteNonQuery();
        }

        StockBatchLedger.Adjust(conn, tx, product, delta);
        InsertMovement(conn, productId, delta, "adjust", "", product.CostPrice, note, tx);
        AuditLog.Write(conn, tx, "stock.adjust", $"{product.Name} {(delta >= 0 ? "+" : "")}{delta:N0}" +
            (string.IsNullOrWhiteSpace(note) ? "" : $" ({note.Trim()})"));
        tx.Commit();

    }

    public List<ProductBatch> GetBatches(long? productId = null, bool onlyAvailable = true, DateTime? expiresBefore = null)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        var availability = onlyAvailable ? " AND b.qty_remaining > 0" : "";
        cmd.CommandText = $"""
            SELECT b.*, p.name FROM product_batches b
            JOIN products p ON p.id = b.product_id
            WHERE ($pid = 0 OR b.product_id = $pid){availability}
              AND ($expiry IS NULL OR b.expiry_date < $expiry)
            ORDER BY CASE WHEN b.expiry_date IS NULL THEN 1 ELSE 0 END, b.expiry_date, b.id
            """;
        cmd.AddParam("$pid", productId ?? 0);
        cmd.AddParam("$expiry", expiresBefore.HasValue ? Db.Iso(expiresBefore.Value) : null);
        using var reader = cmd.ExecuteReader();
        var list = new List<ProductBatch>();
        while (reader.Read())
        {
            list.Add(new ProductBatch
            {
                Id = reader.GetInt64(reader.GetOrdinal("id")),
                ProductId = reader.GetInt64(reader.GetOrdinal("product_id")),
                ProductName = reader.GetString(reader.GetOrdinal("name")),
                ExpiryDate = reader.IsDBNull(reader.GetOrdinal("expiry_date"))
                    ? null
                    : Db.ParseDate(reader.GetString(reader.GetOrdinal("expiry_date"))),
                QtyRemaining = reader.GetInt64(reader.GetOrdinal("qty_remaining")),
                UnitCost = reader.GetInt64(reader.GetOrdinal("unit_cost")),
                CreatedAt = Db.ParseDate(reader.GetString(reader.GetOrdinal("created_at")))
            });
        }
        return list;
    }

    public List<StockMovement> GetMovements(int limit = 200, long? productId = null, long? beforeId = null)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        var productFilter = productId.HasValue ? "m.product_id = $product" : "1 = 1";
        cmd.CommandText = $"""
            SELECT m.*, p.name, p.barcode FROM stock_movements m
            JOIN products p ON p.id = m.product_id
            WHERE {productFilter} AND m.id < $before
            ORDER BY m.id DESC LIMIT $limit
            """;
        cmd.AddParam("$limit", Math.Clamp(limit, 1, 1001));
        cmd.AddParam("$product", productId);
        cmd.AddParam("$before", beforeId ?? long.MaxValue);
        using var reader = cmd.ExecuteReader();
        var list = new List<StockMovement>();
        while (reader.Read())
        {
            list.Add(new StockMovement
            {
                Id = reader.GetInt64(reader.GetOrdinal("id")),
                ProductId = reader.GetInt64(reader.GetOrdinal("product_id")),
                ProductName = reader.GetString(reader.GetOrdinal("name")),
                Barcode = reader.GetString(reader.GetOrdinal("barcode")),
                QtyDelta = reader.GetInt64(reader.GetOrdinal("qty_delta")),
                Type = reader.GetString(reader.GetOrdinal("type")),
                Reference = reader.GetString(reader.GetOrdinal("reference")),
                UnitCost = reader.GetInt64(reader.GetOrdinal("unit_cost")),
                Note = reader.GetString(reader.GetOrdinal("note")),
                CreatedAt = Db.ParseDate(reader.GetString(reader.GetOrdinal("created_at")))
            });
        }
        return list;
    }

    internal static Product? GetForUpdate(SqliteConnection conn, SqliteTransaction tx, long id)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT * FROM products WHERE id = $id";
        cmd.AddParam("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    internal static void InsertMovement(SqliteConnection conn, long productId, long delta, string type,
        string reference, long unitCost, string note, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        if (tx is not null) cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO stock_movements(product_id, qty_delta, type, reference, unit_cost, note, created_at)
            VALUES($p, $d, $t, $r, $c, $n, $now)
            """;
        cmd.AddParam("$p", productId);
        cmd.AddParam("$d", delta);
        cmd.AddParam("$t", type);
        cmd.AddParam("$r", reference);
        cmd.AddParam("$c", unitCost);
        cmd.AddParam("$n", note);
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
    }

    internal static long EqWeightedCost(long oldQty, long oldCost, long inQty, long inCost)
    {
        if (oldQty <= 0) return inCost;
        var total = (decimal)oldQty * oldCost + (decimal)inQty * inCost;
        return (long)Math.Round(total / (oldQty + inQty), MidpointRounding.AwayFromZero);
    }

    internal static Product Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        Barcode = r.GetString(r.GetOrdinal("barcode")),
        ScalePlu = r.IsDBNull(r.GetOrdinal("scale_plu")) ? "" : r.GetString(r.GetOrdinal("scale_plu")),
        Name = r.GetString(r.GetOrdinal("name")),
        Category = r.GetString(r.GetOrdinal("category")),
        Unit = r.GetString(r.GetOrdinal("unit")),
        CostPrice = r.GetInt64(r.GetOrdinal("cost_price")),
        SellPrice = r.GetInt64(r.GetOrdinal("sell_price")),
        Stock = r.GetInt64(r.GetOrdinal("stock")),
        MinStock = r.GetInt64(r.GetOrdinal("min_stock")),
        TrackExpiry = r.GetInt64(r.GetOrdinal("track_expiry")) != 0,
        IsFavorite = r.GetInt64(r.GetOrdinal("is_favorite")) != 0,
        IsStockless = r.GetInt64(r.GetOrdinal("is_stockless")) != 0,
        IsActive = r.GetInt64(r.GetOrdinal("is_active")) != 0,
        CreatedAt = Db.ParseDate(r.GetString(r.GetOrdinal("created_at"))),
        UpdatedAt = Db.ParseDate(r.GetString(r.GetOrdinal("updated_at")))
    };
}
