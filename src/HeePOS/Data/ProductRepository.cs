using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed partial class ProductRepository
{
    public List<Product> GetAll(bool includeInactive = false, string query = "", int? limit = null, int offset = 0,
        CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        var q = (query ?? "").Trim();
        if (q.Length == 0)
        {
            // Jalur katalog tanpa filter memakai indeks urutan nama (COLLATE NOCASE, id)
            // sehingga LIMIT/OFFSET tidak perlu mengurutkan seluruh tabel.
            cmd.CommandText = includeInactive
                ? "SELECT * FROM products ORDER BY name COLLATE NOCASE, id LIMIT $limit OFFSET $offset"
                : "SELECT * FROM products WHERE is_active = 1 ORDER BY name COLLATE NOCASE, id LIMIT $limit OFFSET $offset";
        }
        else
        {
            cmd.CommandText = includeInactive
                ? """
                  SELECT * FROM products
                  WHERE instr(lower(name), lower($q)) > 0
                     OR instr(lower(barcode), lower($q)) > 0 OR instr(lower(category), lower($q)) > 0
                     OR EXISTS(SELECT 1 FROM product_units u WHERE u.product_id=products.id AND instr(lower(u.barcode),lower($q))>0)
                  ORDER BY name COLLATE NOCASE, id LIMIT $limit OFFSET $offset
                  """
                : """
                  SELECT * FROM products
                  WHERE is_active = 1
                    AND (instr(lower(name), lower($q)) > 0
                         OR instr(lower(barcode), lower($q)) > 0 OR instr(lower(category), lower($q)) > 0
                         OR EXISTS(SELECT 1 FROM product_units u WHERE u.product_id=products.id AND instr(lower(u.barcode),lower($q))>0))
                  ORDER BY name COLLATE NOCASE, id LIMIT $limit OFFSET $offset
                  """;
            cmd.AddParam("$q", q);
        }
        cmd.AddParam("$limit", limit.HasValue ? Math.Clamp(limit.Value, 1, 1001) : -1);
        cmd.AddParam("$offset", Math.Max(0, offset));
        using var reader = cmd.ExecuteReader();
        var list = new List<Product>();
        while (reader.Read())
        {
            cancellation.ThrowIfCancellationRequested();
            list.Add(Map(reader));
        }
        cancellation.ThrowIfCancellationRequested();
        return list;
    }

    public List<Product> Search(string query, int limit = 40, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        var q = (query ?? "").Trim();
        if (q.Length == 0)
        {
            cmd.CommandText = "SELECT * FROM products WHERE is_active = 1 ORDER BY name COLLATE NOCASE LIMIT $limit";
        }
        else
        {
            cmd.CommandText = """
                SELECT * FROM products
                WHERE is_active = 1 AND (barcode = $q OR barcode LIKE $like OR name LIKE $like OR category LIKE $like OR EXISTS(SELECT 1 FROM product_units u WHERE u.product_id=products.id AND u.is_active=1 AND u.barcode LIKE $like))
                ORDER BY CASE WHEN barcode = $q THEN 0 ELSE 1 END, name COLLATE NOCASE
                LIMIT $limit
                """;
            cmd.AddParam("$like", $"%{q}%");
        }
        cmd.AddParam("$q", q);
        cmd.AddParam("$limit", limit);

        using var reader = cmd.ExecuteReader();
        var list = new List<Product>();
        while (reader.Read())
        {
            cancellation.ThrowIfCancellationRequested();
            list.Add(Map(reader));
        }
        cancellation.ThrowIfCancellationRequested();
        return list;
    }

    public Product? GetByBarcode(string barcode, bool includeInactive = false)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM products WHERE barcode = $b" +
                          (includeInactive ? "" : " AND is_active = 1") + " LIMIT 1";
        cmd.AddParam("$b", barcode.Trim());
        Product? product;
        using (var reader = cmd.ExecuteReader()) product = reader.Read() ? Map(reader) : null;
        if (product is not null) return product;
        cmd.CommandText = "SELECT p.* FROM products p JOIN product_units u ON u.product_id=p.id WHERE u.barcode=$b AND u.barcode<>'' AND u.is_active=1" + (includeInactive ? "" : " AND p.is_active=1");
        using (var reader = cmd.ExecuteReader()) product = reader.Read() ? Map(reader) : null;
        if (product is null) return null;
        cmd.CommandText = "SELECT * FROM product_units WHERE barcode=$b";
        using (var reader = cmd.ExecuteReader()) if (reader.Read()) product.SaleUnit=ProductUnitRepository.Map(reader);
        return product;
    }

    public Product? GetById(long id)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM products WHERE id = $id LIMIT 1";
        cmd.AddParam("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public Product? GetByScalePlu(string plu)
    {
        var value = (plu ?? "").Trim();
        if (value.Length == 0) return null;
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM products WHERE scale_plu = $plu AND is_active = 1 LIMIT 1";
        cmd.AddParam("$plu", value);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Save(Product product)
    {
        var isNew = product.Id == 0;
        var productId = product.Id;
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);

        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT id FROM products WHERE barcode = $b AND id <> $id LIMIT 1";
            check.AddParam("$b", product.Barcode.Trim());
            check.AddParam("$id", productId);
            var existing = check.ExecuteScalar();
            if (existing is not null) throw new DuplicateBarcodeException(product.Barcode.Trim());
        }
        var scalePlu = (product.ScalePlu ?? "").Trim();
        if (scalePlu.Length > 0)
        {
            using var check = conn.CreateCommand();
            check.Transaction = tx;
            check.CommandText = "SELECT id FROM products WHERE scale_plu = $plu AND id <> $id LIMIT 1";
            check.AddParam("$plu", scalePlu);
            check.AddParam("$id", productId);
            if (check.ExecuteScalar() is not null)
                throw new InvalidOperationException($"PLU timbangan \"{scalePlu}\" sudah dipakai produk lain.");
        }

        if (product.IsStockless)
        {
            if (productId != 0 && GetForUpdate(conn, tx, productId) is { Stock: not 0 })
                throw new InvalidOperationException("Stok produk masih ada. Kosongkan lewat Koreksi Stok sebelum menjadikannya jasa (tanpa stok).");
            product.Stock = 0;
            product.MinStock = 0;
            product.TrackExpiry = false;
        }

        var syncUuid = SyncIds.NewUuid();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        if (productId == 0)
        {
            cmd.CommandText = """
                INSERT INTO products(barcode, scale_plu, name, category, unit, cost_price, sell_price, stock, min_stock,
                    track_expiry, is_active, created_at, updated_at, is_favorite, is_stockless, sync_uuid)
                VALUES($barcode, $scalePlu, $name, $category, $unit, $cost, $sell, $stock, $min, $track, $active, $created, $updated, $favorite, $stockless, $uuid)
                """;
            cmd.AddParam("$uuid", syncUuid);
        }
        else
        {
            cmd.CommandText = """
                UPDATE products SET barcode = $barcode, scale_plu = $scalePlu, name = $name,
                    category = $category, unit = $unit, cost_price = $cost, sell_price = $sell,
                    min_stock = $min, track_expiry = $track, updated_at = $updated,
                    is_favorite = $favorite, is_stockless = $stockless
                WHERE id = $id
                """;
            cmd.AddParam("$id", productId);
        }

        cmd.AddParam("$barcode", product.Barcode.Trim());
        cmd.AddParam("$scalePlu", scalePlu);
        cmd.AddParam("$name", product.Name.Trim());
        cmd.AddParam("$category", product.Category.Trim());
        cmd.AddParam("$unit", string.IsNullOrWhiteSpace(product.Unit) ? "pcs" : product.Unit.Trim());
        cmd.AddParam("$cost", product.CostPrice);
        cmd.AddParam("$sell", product.SellPrice);
        cmd.AddParam("$min", product.MinStock);
        cmd.AddParam("$track", product.TrackExpiry ? 1 : 0);
        cmd.AddParam("$updated", Db.Iso(DateTime.Now));
        cmd.AddParam("$favorite", product.IsFavorite ? 1 : 0);
        cmd.AddParam("$stockless", product.IsStockless ? 1 : 0);
        if (productId == 0)
        {
            cmd.AddParam("$stock", product.Stock);
            cmd.AddParam("$active", 1);
            cmd.AddParam("$created", Db.Iso(DateTime.Now));
        }
        cmd.ExecuteNonQuery();

        if (productId == 0)
        {
            using var idCmd = conn.CreateCommand();
            idCmd.Transaction = tx;
            idCmd.CommandText = "SELECT last_insert_rowid()";
            productId = (long)(idCmd.ExecuteScalar() ?? 0L);
            if (product.Stock != 0)
                InsertMovement(conn, productId, product.Stock, "opening", "", product.CostPrice, "Stok awal", tx);
            StockBatchLedger.Add(conn, tx, productId, product.Stock, product.CostPrice);
        }
        else
        {
            using var uuidCmd = conn.CreateCommand();
            uuidCmd.Transaction = tx;
            uuidCmd.CommandText = "SELECT sync_uuid FROM products WHERE id=$id";
            uuidCmd.AddParam("$id", productId);
            syncUuid = uuidCmd.ExecuteScalar() as string ?? "";
        }

        using (var locationStock = conn.CreateCommand())
        {
            locationStock.Transaction = tx;
            locationStock.CommandText = """
                UPDATE product_stock SET min_stock=$min, stock=$stock, updated_at=$updated
                WHERE product_id=$id AND location_id=(SELECT id FROM stock_locations WHERE is_default=1)
                """;
            locationStock.AddParam("$min", product.MinStock);
            locationStock.AddParam("$stock", isNew ? product.Stock : 0);
            locationStock.AddParam("$updated", Db.Iso(DateTime.Now));
            locationStock.AddParam("$id", productId);
            if (!isNew)
            {
                locationStock.CommandText = "UPDATE product_stock SET min_stock=$min, updated_at=$updated WHERE product_id=$id AND location_id=(SELECT id FROM stock_locations WHERE is_default=1)";
                locationStock.Parameters.RemoveAt("$stock");
            }
            locationStock.ExecuteNonQuery();
        }

        using (var category = conn.CreateCommand())
        {
            category.Transaction = tx;
            category.CommandText = "INSERT OR IGNORE INTO categories(name) SELECT $name WHERE $name <> ''";
            category.AddParam("$name", product.Category.Trim());
            if (category.ExecuteNonQuery() == 1)
                AuditLog.Write(conn, tx, "category.add", product.Category.Trim() + " (produk)");
        }
        AuditLog.Write(conn, tx, isNew ? "product.add" : "product.update",
            $"{product.Name.Trim()} ({product.Barcode.Trim()}), harga jual {product.SellPrice:N0}");
        SyncRepository.LogChange(conn, tx, "product", syncUuid, "upsert",
            new { barcode = product.Barcode.Trim(), name = product.Name.Trim(), sell_price = product.SellPrice });
        SyncRepository.EnqueueOutbox(conn, tx, "product", syncUuid, productId.ToString());
        tx.Commit();
        product.Id = productId;

    }

    /// <summary>
    /// Simpan banyak produk dalam satu koneksi dan satu transaksi. Dipakai oleh impor Excel
    /// agar ribuan baris tidak membuka koneksi/commit satu per satu.
    /// Produk dengan Id 0 akan ditambahkan; produk dengan Id &gt; 0 akan diperbarui tanpa mengubah stok.
    /// </summary>
    public void SaveBatch(IReadOnlyCollection<Product> items, CancellationToken cancellationToken = default,
        Action<int>? reportProgress = null, string? auditDetail = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (items.Count == 0) return;

        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        var now = Db.Iso(DateTime.Now);

        using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO products(barcode, scale_plu, name, category, unit, cost_price, sell_price, stock, min_stock,
                track_expiry, is_active, created_at, updated_at, sync_uuid)
            VALUES($barcode, $scalePlu, $name, $category, $unit, $cost, $sell, $stock, $min, $track, 1, $created, $updated, $uuid)
            """;
        var iUuid = insert.Parameters.Add("$uuid", SqliteType.Text);
        var iBarcode = insert.Parameters.Add("$barcode", SqliteType.Text);
        var iScalePlu = insert.Parameters.Add("$scalePlu", SqliteType.Text);
        var iName = insert.Parameters.Add("$name", SqliteType.Text);
        var iCategory = insert.Parameters.Add("$category", SqliteType.Text);
        var iUnit = insert.Parameters.Add("$unit", SqliteType.Text);
        var iCost = insert.Parameters.Add("$cost", SqliteType.Integer);
        var iSell = insert.Parameters.Add("$sell", SqliteType.Integer);
        var iStock = insert.Parameters.Add("$stock", SqliteType.Integer);
        var iMin = insert.Parameters.Add("$min", SqliteType.Integer);
        var iTrack = insert.Parameters.Add("$track", SqliteType.Integer);
        var iCreated = insert.Parameters.Add("$created", SqliteType.Text);
        var iUpdated = insert.Parameters.Add("$updated", SqliteType.Text);

        using var update = conn.CreateCommand();
        update.Transaction = tx;
        update.CommandText = """
            UPDATE products SET barcode = $barcode, scale_plu = $scalePlu, name = $name,
                category = $category, unit = $unit, cost_price = $cost, sell_price = $sell,
                min_stock = $min, track_expiry = $track, updated_at = $updated
            WHERE id = $id
            """;
        var uBarcode = update.Parameters.Add("$barcode", SqliteType.Text);
        var uScalePlu = update.Parameters.Add("$scalePlu", SqliteType.Text);
        var uName = update.Parameters.Add("$name", SqliteType.Text);
        var uCategory = update.Parameters.Add("$category", SqliteType.Text);
        var uUnit = update.Parameters.Add("$unit", SqliteType.Text);
        var uCost = update.Parameters.Add("$cost", SqliteType.Integer);
        var uSell = update.Parameters.Add("$sell", SqliteType.Integer);
        var uMin = update.Parameters.Add("$min", SqliteType.Integer);
        var uTrack = update.Parameters.Add("$track", SqliteType.Integer);
        var uUpdated = update.Parameters.Add("$updated", SqliteType.Text);
        var uId = update.Parameters.Add("$id", SqliteType.Integer);

        using var movement = conn.CreateCommand();
        movement.Transaction = tx;
        movement.CommandText = """
            INSERT INTO stock_movements(product_id, qty_delta, type, reference, unit_cost, note, created_at)
            VALUES($p, $d, 'opening', '', $c, 'Stok awal', $now)
            """;
        var mProduct = movement.Parameters.Add("$p", SqliteType.Integer);
        var mDelta = movement.Parameters.Add("$d", SqliteType.Integer);
        var mCost = movement.Parameters.Add("$c", SqliteType.Integer);
        var mNow = movement.Parameters.Add("$now", SqliteType.Text);

        using var lastId = conn.CreateCommand();
        lastId.Transaction = tx;
        lastId.CommandText = "SELECT last_insert_rowid()";

        var categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var pendingIds = new List<(Product Product, long Id)>();
        var processed = 0;
        foreach (var product in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (processed % 50 == 0) reportProgress?.Invoke(processed);
            cancellationToken.ThrowIfCancellationRequested();
            processed++;
            var barcode = product.Barcode.Trim();
            var name = product.Name.Trim();
            var category = product.Category.Trim();
            var unit = string.IsNullOrWhiteSpace(product.Unit) ? "pcs" : product.Unit.Trim();
            var track = product.TrackExpiry ? 1 : 0;

            if (product.Id == 0)
            {
                iBarcode.Value = barcode;
                iScalePlu.Value = (product.ScalePlu ?? "").Trim();
                iName.Value = name;
                iCategory.Value = category;
                iUnit.Value = unit;
                iCost.Value = product.CostPrice;
                iSell.Value = product.SellPrice;
                iStock.Value = product.Stock;
                iMin.Value = product.MinStock;
                iTrack.Value = track;
                iCreated.Value = now;
                iUpdated.Value = now;
                iUuid.Value = SyncIds.NewUuid();
                insert.ExecuteNonQuery();

                var insertedId = Convert.ToInt64(lastId.ExecuteScalar() ?? 0L);
                pendingIds.Add((product, insertedId));
                if (product.Stock != 0)
                {
                    mProduct.Value = insertedId;
                    mDelta.Value = product.Stock;
                    mCost.Value = product.CostPrice;
                    mNow.Value = now;
                    movement.ExecuteNonQuery();
                    StockBatchLedger.Add(conn, tx, insertedId, product.Stock, product.CostPrice);
                }
            }
            else
            {
                uBarcode.Value = barcode;
                uScalePlu.Value = (product.ScalePlu ?? "").Trim();
                uName.Value = name;
                uCategory.Value = category;
                uUnit.Value = unit;
                uCost.Value = product.CostPrice;
                uSell.Value = product.SellPrice;
                uMin.Value = product.MinStock;
                uTrack.Value = track;
                uUpdated.Value = now;
                uId.Value = product.Id;
                update.ExecuteNonQuery();
            }

            if (category.Length > 0) categories.Add(category);
        }

        using var insertCategory = conn.CreateCommand();
        insertCategory.Transaction = tx;
        insertCategory.CommandText = "INSERT OR IGNORE INTO categories(name) VALUES($name)";
        var cName = insertCategory.Parameters.Add("$name", SqliteType.Text);
        foreach (var category in categories)
        {
            cName.Value = category;
            if (insertCategory.ExecuteNonQuery() == 1)
                AuditLog.Write(conn, tx, "category.add", category + " (impor)");
        }

        reportProgress?.Invoke(processed);
        cancellationToken.ThrowIfCancellationRequested();
        AuditLog.Write(conn, tx, "product.import", auditDetail ?? $"{processed:N0} produk disimpan dalam batch");
        tx.Commit();
        foreach (var entry in pendingIds) entry.Product.Id = entry.Id;
    }
}
