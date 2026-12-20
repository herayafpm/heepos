using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

/// <summary>Satu baris penerimaan: <paramref name="Packs"/> kemasan berisi <paramref name="Factor"/> satuan dasar.</summary>
public sealed record GoodsReceiptLine(long ProductId, long? UnitId, long Factor, long Packs, long PackCost, DateTime? Expiry);

public sealed class DuplicateBarcodeException : Exception
{
    public DuplicateBarcodeException(string barcode)
        : base($"Barcode \"{barcode}\" sudah dipakai produk lain.") { }
}

public sealed class ProductRepository
{
    public List<Product> GetAll(bool includeInactive = false, string query = "", int? limit = null, int offset = 0)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM products
            WHERE ($inactive = 1 OR is_active = 1)
              AND ($q = '' OR instr(lower(name), lower($q)) > 0
                   OR instr(lower(barcode), lower($q)) > 0 OR instr(lower(category), lower($q)) > 0
                   OR EXISTS(SELECT 1 FROM product_units u WHERE u.product_id=products.id AND instr(lower(u.barcode),lower($q))>0))
            ORDER BY name COLLATE NOCASE, id LIMIT $limit OFFSET $offset
            """;
        cmd.AddParam("$inactive", includeInactive ? 1 : 0);
        cmd.AddParam("$q", query.Trim());
        cmd.AddParam("$limit", limit.HasValue ? Math.Clamp(limit.Value, 1, 1001) : -1);
        cmd.AddParam("$offset", Math.Max(0, offset));
        using var reader = cmd.ExecuteReader();
        var list = new List<Product>();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public List<Product> Search(string query, int limit = 40)
    {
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
        while (reader.Read()) list.Add(Map(reader));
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

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        if (productId == 0)
        {
            cmd.CommandText = """
                INSERT INTO products(barcode, scale_plu, name, category, unit, cost_price, sell_price, stock, min_stock,
                    track_expiry, is_active, created_at, updated_at, is_favorite, is_stockless)
                VALUES($barcode, $scalePlu, $name, $category, $unit, $cost, $sell, $stock, $min, $track, $active, $created, $updated, $favorite, $stockless)
                """;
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
                track_expiry, is_active, created_at, updated_at)
            VALUES($barcode, $scalePlu, $name, $category, $unit, $cost, $sell, $stock, $min, $track, 1, $created, $updated)
            """;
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

    public List<string> GetCategories()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM categories ORDER BY name COLLATE NOCASE";
        using var reader = cmd.ExecuteReader();
        var list = new List<string>();
        while (reader.Read()) list.Add(reader.GetString(0));
        return list;
    }

    public List<CategoryInfo> GetCategoryUsage()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.name, COUNT(p.id)
            FROM categories c
            LEFT JOIN products p ON TRIM(p.category) = c.name
            GROUP BY c.name
            ORDER BY c.name COLLATE NOCASE
            """;
        using var reader = cmd.ExecuteReader();
        var list = new List<CategoryInfo>();
        while (reader.Read())
        {
            list.Add(new CategoryInfo
            {
                Name = reader.GetString(0),
                ProductCount = reader.GetInt32(1)
            });
        }
        return list;
    }

    public void EnsureCategory(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name)) CreateCategory(name.Trim(), rejectDuplicate: false);
    }

    public void AddCategory(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Nama kategori wajib diisi.");
        CreateCategory(name.Trim(), rejectDuplicate: true);
    }

    private static void CreateCategory(string name, bool rejectDuplicate)
    {
        using var conn = Db.Open(); using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx; check.CommandText = "SELECT id FROM categories WHERE name=$name COLLATE NOCASE";
            check.AddParam("$name", name);
            if (check.ExecuteScalar() is not null)
            {
                if (rejectDuplicate) throw new InvalidOperationException("Kategori sudah ada.");
                return;
            }
        }
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO categories(name) VALUES($name)"; cmd.AddParam("$name", name); cmd.ExecuteNonQuery();
        AuditLog.Write(conn, tx, "category.add", name); tx.Commit();
    }

    private static (long Id, string Name) FindCategory(SqliteConnection conn, SqliteTransaction tx, string name)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT id,name FROM categories WHERE name=$name COLLATE NOCASE ORDER BY CASE WHEN name=$name THEN 0 ELSE 1 END,id LIMIT 1";
        cmd.AddParam("$name", name); using var reader = cmd.ExecuteReader();
        if (!reader.Read()) throw new InvalidOperationException("Kategori tidak ditemukan. Muat ulang daftar kategori.");
        return (reader.GetInt64(0), reader.GetString(1));
    }

    public void RenameCategory(string oldName, string newName)
    {
        oldName = (oldName ?? "").Trim(); newName = (newName ?? "").Trim();
        if (oldName.Length == 0 || newName.Length == 0) throw new InvalidOperationException("Nama kategori lama dan baru wajib diisi.");
        using var conn = Db.Open(); using var tx = conn.BeginTransaction();
        var category = FindCategory(conn, tx, oldName);
        if (category.Name == newName) return;
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT id FROM categories WHERE name=$name COLLATE NOCASE AND id<>$id";
            check.AddParam("$name", newName); check.AddParam("$id", category.Id);
            if (check.ExecuteScalar() is not null) throw new InvalidOperationException("Nama kategori sudah dipakai.");
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx; cmd.CommandText = "UPDATE categories SET name=$new WHERE id=$id";
            cmd.AddParam("$new", newName); cmd.AddParam("$id", category.Id); cmd.ExecuteNonQuery();
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx; cmd.CommandText = "UPDATE products SET category=$new WHERE category=$old";
            cmd.AddParam("$new", newName); cmd.AddParam("$old", category.Name); cmd.ExecuteNonQuery();
        }
        AuditLog.Write(conn, tx, "category.rename", $"#{category.Id}: {category.Name} -> {newName}"); tx.Commit();
    }

    public void DeleteCategory(string name)
    {
        using var conn = Db.Open(); using var tx = conn.BeginTransaction();
        var category = FindCategory(conn, tx, (name ?? "").Trim());
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx; check.CommandText = "SELECT COUNT(*) FROM products WHERE category=$name COLLATE NOCASE";
            check.AddParam("$name", category.Name);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0)
                throw new InvalidOperationException("Kategori masih dipakai produk. Pindahkan produknya terlebih dahulu.");
        }
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM categories WHERE id=$id"; cmd.AddParam("$id", category.Id); cmd.ExecuteNonQuery();
        AuditLog.Write(conn, tx, "category.delete", $"#{category.Id}: {category.Name}"); tx.Commit();
    }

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
