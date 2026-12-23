using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed class PurchaseOrderRepository
{
    public List<PurchaseOrder> GetAll(DateTime from, DateTime to, string? status = null)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT po.*, s.name AS supplier_name
            FROM purchase_orders po JOIN suppliers s ON s.id = po.supplier_id
            WHERE po.order_date >= $from AND po.order_date <= $to
              AND ($status = '' OR po.status = $status)
            ORDER BY po.id DESC
            """;
        cmd.AddParam("$from", Db.Iso(from.Date));
        cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1).AddSeconds(-1)));
        cmd.AddParam("$status", status ?? "");
        using var reader = cmd.ExecuteReader();
        var list = new List<PurchaseOrder>();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public PurchaseOrder? GetById(long id)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction(deferred: true);
        PurchaseOrder? po;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT po.*, s.name AS supplier_name
                FROM purchase_orders po JOIN suppliers s ON s.id = po.supplier_id
                WHERE po.id = $id
                """;
            cmd.AddParam("$id", id);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            po = Map(reader);
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT * FROM purchase_order_items WHERE purchase_order_id = $id ORDER BY id";
            cmd.AddParam("$id", id);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) po.Items.Add(MapItem(reader));
        }
        tx.Commit();
        return po;
    }

    public void Save(PurchaseOrder po) => Save(po, null);

    internal void Save(PurchaseOrder po, Action<SqliteConnection, SqliteTransaction>? validate)
    {
        if (po.SupplierId <= 0)
            throw new InvalidOperationException("Pilih pemasok terlebih dahulu.");
        if (po.Items.Count == 0)
            throw new InvalidOperationException("Tambahkan minimal satu barang.");
        if (po.Items.Any(i => i.Qty <= 0))
            throw new InvalidOperationException("Jumlah barang harus lebih dari nol.");
        if (po.Items.Any(i => i.UnitCost < 0))
            throw new InvalidOperationException("Harga beli tidak boleh negatif.");

        var isNew = po.Id == 0;
        if (isNew && !string.IsNullOrWhiteSpace(po.Status) && po.Status != "Draft")
            throw new InvalidOperationException("PO baru harus berstatus draf.");
        if (po.Items.Select(i => (i.ProductId,i.UnitId)).Distinct().Count() != po.Items.Count)
            throw new InvalidOperationException("Gabungkan baris produk yang sama sebelum menyimpan PO.");
        var orderId = po.Id;
        var number = po.Number;
        var total = po.Items.Sum(i => checked(i.Qty * i.UnitCost));
        var now = Db.Iso(DateTime.Now);

        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);

        validate?.Invoke(conn, tx);

        using (var supplier = conn.CreateCommand())
        {
            supplier.Transaction = tx;
            supplier.CommandText = "SELECT COUNT(*) FROM suppliers WHERE id = $id AND is_active = 1";
            supplier.AddParam("$id", po.SupplierId);
            if (Convert.ToInt64(supplier.ExecuteScalar() ?? 0L) == 0)
                throw new InvalidOperationException("Pemasok tidak ditemukan atau nonaktif.");
        }

        foreach (var line in po.Items)
        {
            var product = ProductRepository.GetForUpdate(conn, tx, line.ProductId);
            if (product is null || !product.IsActive)
                throw new InvalidOperationException($"Produk {line.Name} tidak ditemukan atau nonaktif.");
            ProductRepository.RequireStocked(product);
            ProductUnitRepository.Validate(conn, tx, product, line.UnitId, line.UnitFactor, line.UnitName);
            _ = checked(line.Qty * line.UnitFactor);
            if (string.IsNullOrEmpty(line.UnitName)) line.UnitName = product.Unit;
        }

        if (isNew)
        {
            number = NextNumber(conn, tx);
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO purchase_orders(number, supplier_id, status, order_date, expected_date,
                    received_at, note, total, created_at, updated_at, sync_uuid, outlet_id)
                VALUES($number, $supplier, $status, $order, $expected, NULL, $note, $total, $now, $now, $uuid, $outlet)
                """;
            cmd.AddParam("$uuid", SyncIds.NewUuid());
            cmd.AddParam("$outlet", OutletRepository.GetCurrentId(conn, tx));
            cmd.AddParam("$number", number);
            cmd.AddParam("$supplier", po.SupplierId);
            cmd.AddParam("$status", string.IsNullOrWhiteSpace(po.Status) ? "Draft" : po.Status);
            cmd.AddParam("$order", Db.Iso(po.OrderDate == default ? DateTime.Now : po.OrderDate));
            cmd.AddParam("$expected", po.ExpectedDate.HasValue
                ? Db.Iso(po.ExpectedDate.Value.Date) : null);
            cmd.AddParam("$note", po.Note.Trim());
            cmd.AddParam("$total", total);
            cmd.AddParam("$now", now);
            cmd.ExecuteNonQuery();
            orderId = Convert.ToInt64(LastId(conn, tx));
        }
        else
        {
            using var check = conn.CreateCommand();
            check.Transaction = tx;
            check.CommandText = "SELECT status FROM purchase_orders WHERE id = $id";
            check.AddParam("$id", orderId);
            var status = check.ExecuteScalar()?.ToString();
            if (status is null) throw new InvalidOperationException("PO tidak ditemukan.");
            if (status != "Draft")
                throw new InvalidOperationException("Hanya PO berstatus draf yang dapat diubah.");

            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE purchase_orders SET supplier_id = $supplier, order_date = $order,
                    expected_date = $expected, note = $note, total = $total, updated_at = $now
                WHERE id = $id
                """;
            cmd.AddParam("$supplier", po.SupplierId);
            cmd.AddParam("$order", Db.Iso(po.OrderDate == default ? DateTime.Now : po.OrderDate));
            cmd.AddParam("$expected", po.ExpectedDate.HasValue
                ? Db.Iso(po.ExpectedDate.Value.Date) : null);
            cmd.AddParam("$note", po.Note.Trim());
            cmd.AddParam("$total", total);
            cmd.AddParam("$now", now);
            cmd.AddParam("$id", orderId);
            cmd.ExecuteNonQuery();
            using var delete = conn.CreateCommand();
            delete.Transaction = tx;
            delete.CommandText = "DELETE FROM purchase_order_items WHERE purchase_order_id = $id";
            delete.AddParam("$id", orderId);
            delete.ExecuteNonQuery();
        }

        using var item = conn.CreateCommand();
        item.Transaction = tx;
        item.CommandText = """
            INSERT INTO purchase_order_items(purchase_order_id, product_id, barcode, name,
                qty, unit_cost, received_qty, line_total, unit_id, unit_name, unit_factor)
            VALUES($po, $product, $barcode, $name, $qty, $cost, 0, $total, $unitId, $unitName, $factor)
            """;
        var pPo = item.Parameters.Add("$po", SqliteType.Integer);
        var pProduct = item.Parameters.Add("$product", SqliteType.Integer);
        var pBarcode = item.Parameters.Add("$barcode", SqliteType.Text);
        var pName = item.Parameters.Add("$name", SqliteType.Text);
        var pQty = item.Parameters.Add("$qty", SqliteType.Integer);
        var pCost = item.Parameters.Add("$cost", SqliteType.Integer);
        var pTotal = item.Parameters.Add("$total", SqliteType.Integer);
        var pUnit = item.Parameters.Add("$unitId", SqliteType.Integer);
        var pUnitName = item.Parameters.Add("$unitName", SqliteType.Text);
        var pFactor = item.Parameters.Add("$factor", SqliteType.Integer);
        foreach (var line in po.Items)
        {
            pPo.Value = orderId;
            pProduct.Value = line.ProductId;
            pBarcode.Value = line.Barcode;
            pName.Value = line.Name;
            pQty.Value = line.Qty;
            pCost.Value = line.UnitCost;
            pTotal.Value = line.Qty * line.UnitCost;
            pUnit.Value = (object?)line.UnitId ?? DBNull.Value; pUnitName.Value = line.UnitName; pFactor.Value = line.UnitFactor;
            item.ExecuteNonQuery();
        }

        AuditLog.Write(conn, tx, isNew ? "po.add" : "po.update", $"{number} · {total:N0}");
        using (var sync = conn.CreateCommand())
        {
            sync.Transaction = tx;
            sync.CommandText = "SELECT sync_uuid FROM purchase_orders WHERE id=$id";
            sync.AddParam("$id", orderId);
            var uuid = sync.ExecuteScalar() as string ?? "";
            if (uuid.Length > 0)
            {
                SyncRepository.LogChange(conn, tx, "purchase_order", uuid, "upsert", new { number, total });
                SyncRepository.EnqueueOutbox(conn, tx, "purchase_order", uuid, orderId.ToString());
            }
        }
        tx.Commit();
        po.Id = orderId; po.Number = number; po.Total = total; po.Status = "Draft";

    }

    public void SetStatus(long id, string status)
    {
        if (status is not ("Ordered" or "Cancelled" or "Draft"))
            throw new InvalidOperationException("Status PO tidak valid.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE purchase_orders SET status = $status, updated_at = $now
            WHERE id = $id AND status = 'Draft'
            """;
        cmd.AddParam("$status", status);
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.AddParam("$id", id);
        if (cmd.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("Hanya PO draf yang dapat diubah statusnya.");
        using (var sync = conn.CreateCommand())
        {
            sync.Transaction = tx;
            sync.CommandText = "SELECT sync_uuid FROM purchase_orders WHERE id=$id";
            sync.AddParam("$id", id);
            SyncRepository.EnqueueOutbox(conn, tx, "purchase_order", sync.ExecuteScalar() as string ?? "", id.ToString());
        }
        AuditLog.Write(conn, tx, "po.status", $"PO #{id} → {status}");
        tx.Commit();
    }

    /// <summary>Terima seluruh sisa barang pada PO, tambah stok, dan perbarui harga rata-rata.</summary>
    public void Receive(long id) => Receive(id, null);

    public void Receive(long id, IReadOnlyList<PurchaseReceiptLine>? receipt, string invoiceReference = "", DateTime? dueDate = null)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);

        var po = GetForUpdate(conn, tx, id)
                 ?? throw new InvalidOperationException("PO tidak ditemukan.");
        if (po.Status is not ("Draft" or "Ordered" or "PartiallyReceived"))
            throw new InvalidOperationException("PO ini sudah diterima atau dibatalkan.");

        var items = LoadItems(conn, tx, id);
        var remainingItems = items.Where(i => i.RemainingQty > 0).ToList();
        if (remainingItems.Count == 0)
            throw new InvalidOperationException("Tidak ada barang yang belum diterima.");

        var deliveries = receipt?.ToList() ?? remainingItems
            .Select(i => new PurchaseReceiptLine(i.Id, i.RemainingQty)).ToList();
        if (deliveries.Count == 0 || deliveries.Any(i => i.Qty <= 0) ||
            deliveries.Select(i => i.ItemId).Distinct().Count() != deliveries.Count)
            throw new InvalidOperationException("Isi penerimaan positif tanpa baris ganda.");
        var invoiceTotal = deliveries.Sum(delivery => checked(delivery.Qty *
            (items.SingleOrDefault(i => i.Id == delivery.ItemId) ?? throw new InvalidOperationException("Baris penerimaan bukan milik PO ini.")).UnitCost));
        var invoiceId = SupplierFinanceRepository.AddInvoice(conn, tx, po.SupplierId, po.Id, invoiceReference,
            DateTime.Today, dueDate ?? DateTime.Today, invoiceTotal, "Penerimaan " + po.Number);
        foreach (var delivery in deliveries)
        {
            var line = items.SingleOrDefault(i => i.Id == delivery.ItemId)
                ?? throw new InvalidOperationException("Baris penerimaan bukan milik PO ini.");
            if (delivery.Qty > line.RemainingQty)
                throw new InvalidOperationException($"Qty {line.Name} melebihi sisa pesanan.");
            var product = ProductRepository.GetForUpdate(conn, tx, line.ProductId)
                          ?? throw new InvalidOperationException($"Produk \"{line.Name}\" tidak ditemukan.");
            ProductRepository.RequireStocked(product);
            var qty = checked(delivery.Qty * line.UnitFactor);
            var baseCost = HeePOS.Services.Money.Round((decimal)line.UnitCost / line.UnitFactor);
            var newStock = checked(product.Stock + qty);
            var newCost = HeePOS.Services.Money.Round(
                ((decimal)product.Stock * product.CostPrice + (decimal)delivery.Qty * line.UnitCost) / newStock);

            using (var update = conn.CreateCommand())
            {
                update.Transaction = tx;
                update.CommandText = """
                    UPDATE products SET stock = $stock, cost_price = $cost, updated_at = $now
                    WHERE id = $id
                    """;
                update.AddParam("$stock", newStock);
                update.AddParam("$cost", newCost);
                update.AddParam("$now", Db.Iso(DateTime.Now));
                update.AddParam("$id", product.Id);
                update.ExecuteNonQuery();
            }

            SupplierProductRepository.RecordPurchasePrice(conn, tx, product.Id, po.SupplierId, baseCost, line.Barcode);
            var batchId = StockBatchLedger.Add(conn, tx, product.Id, qty, baseCost, delivery.ExpiryDate);
            using (var received = conn.CreateCommand())
            {
                received.Transaction = tx;
                received.CommandText = "INSERT INTO purchase_receipt_items(invoice_id,po_item_id,batch_id,qty,unit_cost) VALUES($invoice,$item,$batch,$qty,$cost)";
                received.AddParam("$invoice", invoiceId); received.AddParam("$item", line.Id); received.AddParam("$batch", batchId);
                received.AddParam("$qty", delivery.Qty); received.AddParam("$cost", line.UnitCost); received.ExecuteNonQuery();
            }
            ProductRepository.InsertMovement(conn, product.Id, qty, "po", po.Number,
                baseCost, "Penerimaan PO", tx);
            using var itemCmd = conn.CreateCommand();
            itemCmd.Transaction = tx;
            itemCmd.CommandText = "UPDATE purchase_order_items SET received_qty = received_qty + $qty WHERE id = $id";
            itemCmd.AddParam("$qty", delivery.Qty);
            itemCmd.AddParam("$id", line.Id);
            itemCmd.ExecuteNonQuery();
            line.ReceivedQty = checked(line.ReceivedQty + delivery.Qty);
        }

        var complete = items.All(i => i.RemainingQty == 0);
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE purchase_orders SET status = $status, received_at = $received, updated_at = $now
                WHERE id = $id
                """;
            cmd.AddParam("$status", complete ? "Received" : "PartiallyReceived");
            cmd.AddParam("$received", complete ? Db.Iso(DateTime.Now) : null);
            cmd.AddParam("$now", Db.Iso(DateTime.Now));
            cmd.AddParam("$id", id);
            cmd.ExecuteNonQuery();
        }

        AuditLog.Write(conn, tx, "po.receive", $"{po.Number} · {deliveries.Sum(i => i.Qty):N0} barang · {(complete ? "lengkap" : "parsial")}");
        using (var sync = conn.CreateCommand())
        {
            sync.Transaction = tx;
            sync.CommandText = "SELECT sync_uuid FROM purchase_orders WHERE id=$id";
            sync.AddParam("$id", id);
            SyncRepository.EnqueueOutbox(conn, tx, "purchase_order", sync.ExecuteScalar() as string ?? "", id.ToString());
        }
        tx.Commit();
        AppLog.Info("purchase", $"receive po={po.Number} lines={deliveries.Count} qty={deliveries.Sum(i => i.Qty)} complete={complete}");

    }

    private static string NextNumber(SqliteConnection conn, SqliteTransaction tx)
        => DocumentNumbers.Next(conn, tx, "PO", DateTime.Now);

    private static PurchaseOrder? GetForUpdate(SqliteConnection conn, SqliteTransaction tx, long id)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT po.*, s.name AS supplier_name
            FROM purchase_orders po JOIN suppliers s ON s.id = po.supplier_id
            WHERE po.id = $id
            """;
        cmd.AddParam("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    private static List<PurchaseOrderItem> LoadItems(SqliteConnection conn, SqliteTransaction tx, long id)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT * FROM purchase_order_items WHERE purchase_order_id = $id ORDER BY id";
        cmd.AddParam("$id", id);
        using var reader = cmd.ExecuteReader();
        var list = new List<PurchaseOrderItem>();
        while (reader.Read()) list.Add(MapItem(reader));
        return list;
    }

    private static long LastId(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT last_insert_rowid()";
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    private static PurchaseOrder Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        Number = r.GetString(r.GetOrdinal("number")),
        SupplierId = r.GetInt64(r.GetOrdinal("supplier_id")),
        SupplierName = r.GetString(r.GetOrdinal("supplier_name")),
        Status = r.GetString(r.GetOrdinal("status")),
        OrderDate = Db.ParseDate(r.GetString(r.GetOrdinal("order_date"))),
        ExpectedDate = r.IsDBNull(r.GetOrdinal("expected_date"))
            ? null : Db.ParseDate(r.GetString(r.GetOrdinal("expected_date"))),
        ReceivedAt = r.IsDBNull(r.GetOrdinal("received_at"))
            ? null : Db.ParseDate(r.GetString(r.GetOrdinal("received_at"))),
        Note = r.GetString(r.GetOrdinal("note")),
        Total = r.GetInt64(r.GetOrdinal("total"))
    };

    private static PurchaseOrderItem MapItem(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        PurchaseOrderId = r.GetInt64(r.GetOrdinal("purchase_order_id")),
        ProductId = r.GetInt64(r.GetOrdinal("product_id")),
        UnitId = r.IsDBNull(r.GetOrdinal("unit_id")) ? null : r.GetInt64(r.GetOrdinal("unit_id")),
        UnitName = r.GetString(r.GetOrdinal("unit_name")), UnitFactor = r.GetInt64(r.GetOrdinal("unit_factor")),
        Barcode = r.GetString(r.GetOrdinal("barcode")),
        Name = r.GetString(r.GetOrdinal("name")),
        Qty = r.GetInt64(r.GetOrdinal("qty")),
        UnitCost = r.GetInt64(r.GetOrdinal("unit_cost")),
        ReceivedQty = r.GetInt64(r.GetOrdinal("received_qty")),
        LineTotal = r.GetInt64(r.GetOrdinal("line_total"))
    };

}
