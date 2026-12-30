using System.Globalization;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Services;

public sealed partial class LanSyncService
{
    public static void ApplyRemotePurchaseOrder(SqliteConnection conn, SqliteTransaction tx, LanPurchaseOrderDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("PO sinkronisasi tanpa UUID.");
        if (dto.Items.Count == 0) throw new InvalidOperationException("PO sinkronisasi tidak memiliki item.");
        var now = Db.Iso(DateTime.Now);
        if (string.IsNullOrWhiteSpace(dto.SupplierName)) throw new InvalidOperationException("PO sinkronisasi tanpa pemasok.");
        long supplierId;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id FROM suppliers WHERE name=$n COLLATE NOCASE LIMIT 1";
            find.AddParam("$n", dto.SupplierName.Trim());
            if (find.ExecuteScalar() is long sid) supplierId = sid;
            else
            {
                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO suppliers(name,phone,address,note,is_active,created_at,updated_at,sync_uuid)
                    VALUES($n,$p,$a,'Dari sinkronisasi terminal',1,$now,$now,$uuid)
                    """;
                insert.AddParam("$n", dto.SupplierName.Trim()); insert.AddParam("$p", dto.SupplierPhone ?? "");
                insert.AddParam("$a", dto.SupplierAddress ?? ""); insert.AddParam("$now", now);
                insert.AddParam("$uuid", SyncIds.NewUuid());
                insert.ExecuteNonQuery();
                using var newId = conn.CreateCommand();
                newId.Transaction = tx; newId.CommandText = "SELECT last_insert_rowid()";
                supplierId = Convert.ToInt64(newId.ExecuteScalar());
            }
        }
        long outletId = OutletRepository.GetCurrentId(conn, tx);
        if (!string.IsNullOrWhiteSpace(dto.OutletCode))
        {
            using var findOutlet = conn.CreateCommand();
            findOutlet.Transaction = tx;
            findOutlet.CommandText = "SELECT id FROM outlets WHERE code=$c COLLATE NOCASE LIMIT 1";
            findOutlet.AddParam("$c", dto.OutletCode.Trim());
            if (findOutlet.ExecuteScalar() is long oid) outletId = oid;
        }
        long? existingPo = null;
        string existingNumber = "";
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id,number FROM purchase_orders WHERE sync_uuid=$u LIMIT 1";
            find.AddParam("$u", dto.SyncUuid);
            using var r = find.ExecuteReader();
            if (r.Read()) { existingPo = r.GetInt64(0); existingNumber = r.GetString(1); }
        }
        var number = string.IsNullOrWhiteSpace(dto.Number) ? "PO-SYNC-" + dto.SyncUuid[..8].ToUpperInvariant() : dto.Number.Trim();
        if (existingPo is not null) number = existingNumber;
        else
        {
            using var check = conn.CreateCommand();
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM purchase_orders WHERE number=$n";
            check.AddParam("$n", number);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) number += "-" + dto.SyncUuid[..4].ToUpperInvariant();
        }
        long poId;
        if (existingPo is null)
        {
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO purchase_orders(number,supplier_id,status,order_date,expected_date,received_at,note,total,
                    created_at,updated_at,sync_uuid,outlet_id)
                VALUES($number,$supplier,$status,$order,$expected,$received,$note,$total,$now,$now,$uuid,$outlet)
                RETURNING id
                """;
            insert.AddParam("$number", number); insert.AddParam("$supplier", supplierId);
            insert.AddParam("$status", dto.Status is "Draft" or "Ordered" or "Cancelled" or "PartiallyReceived" or "Received" ? dto.Status : "Draft");
            insert.AddParam("$order", Db.Iso(dto.OrderDate == default ? DateTime.Now : dto.OrderDate));
            insert.AddParam("$expected", dto.ExpectedDate.HasValue ? Db.Iso(dto.ExpectedDate.Value) : null);
            insert.AddParam("$received", dto.ReceivedAt.HasValue ? Db.Iso(dto.ReceivedAt.Value) : null);
            insert.AddParam("$note", dto.Note ?? ""); insert.AddParam("$total", dto.Total);
            insert.AddParam("$now", now); insert.AddParam("$uuid", dto.SyncUuid); insert.AddParam("$outlet", outletId);
            poId = Convert.ToInt64(insert.ExecuteScalar());
        }
        else
        {
            poId = existingPo.Value;
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE purchase_orders SET supplier_id=$supplier, status=$status, order_date=$order,
                    expected_date=$expected, received_at=$received, note=$note, total=$total, updated_at=$now,
                    outlet_id=$outlet WHERE id=$id
                """;
            update.AddParam("$supplier", supplierId);
            update.AddParam("$status", dto.Status is "Draft" or "Ordered" or "Cancelled" or "PartiallyReceived" or "Received" ? dto.Status : "Draft");
            update.AddParam("$order", Db.Iso(dto.OrderDate == default ? DateTime.Now : dto.OrderDate));
            update.AddParam("$expected", dto.ExpectedDate.HasValue ? Db.Iso(dto.ExpectedDate.Value) : null);
            update.AddParam("$received", dto.ReceivedAt.HasValue ? Db.Iso(dto.ReceivedAt.Value) : null);
            update.AddParam("$note", dto.Note ?? ""); update.AddParam("$total", dto.Total);
            update.AddParam("$now", now); update.AddParam("$outlet", outletId); update.AddParam("$id", poId);
            update.ExecuteNonQuery();
        }
        var existingReceived = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        using (var read = conn.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = """
                SELECT barcode || '|' || COALESCE(unit_name,''), received_qty
                FROM purchase_order_items WHERE purchase_order_id=$id
                """;
            read.AddParam("$id", poId);
            using var r = read.ExecuteReader();
            while (r.Read()) existingReceived[r.GetString(0)] = r.GetInt64(1);
        }
        using (var clear = conn.CreateCommand())
        {
            clear.Transaction = tx;
            clear.CommandText = "DELETE FROM purchase_order_items WHERE purchase_order_id=$id";
            clear.AddParam("$id", poId);
            clear.ExecuteNonQuery();
        }
        long computedTotal = 0;
        foreach (var item in dto.Items)
        {
            Product? product = null;
            using (var find = conn.CreateCommand())
            {
                find.Transaction = tx;
                find.CommandText = "SELECT * FROM products WHERE barcode=$b";
                find.AddParam("$b", item.Barcode.Trim());
                using var r = find.ExecuteReader();
                if (r.Read()) product = ProductRepository.Map(r);
            }
            if (product is null) throw new InvalidOperationException($"Produk \"{item.Name}\" ({item.Barcode}) untuk PO tidak ditemukan di host.");
            long? unitId = null;
            var factor = item.UnitFactor < 1 ? 1 : item.UnitFactor;
            if (!string.IsNullOrWhiteSpace(item.UnitName) && !item.UnitName.Equals(product.Unit, StringComparison.OrdinalIgnoreCase))
            {
                using var unit = conn.CreateCommand();
                unit.Transaction = tx;
                unit.CommandText = "SELECT id FROM product_units WHERE product_id=$p AND name=$n COLLATE NOCASE LIMIT 1";
                unit.AddParam("$p", product.Id); unit.AddParam("$n", item.UnitName.Trim());
                if (unit.ExecuteScalar() is long uid) unitId = uid;
            }
            if (item.Qty < 0 || item.ReceivedQty < 0 || item.UnitCost < 0)
                throw new InvalidOperationException($"Jumlah atau harga PO {dto.Number} tidak valid.");
            var key = item.Barcode.Trim() + "|" + (string.IsNullOrWhiteSpace(item.UnitName) ? product.Unit : item.UnitName.Trim());
            var previous = existingReceived.TryGetValue(key, out var old) ? old : 0L;
            var received = Math.Max(previous, Math.Clamp(item.ReceivedQty, 0, item.Qty));
            var delta = received - previous;
            if (delta > 0 && !product.IsStockless)
            {
                var qtyBase = checked(delta * factor);
                var oldStock = product.Stock;
                var newStock = checked(oldStock + qtyBase);
                var baseCost = Money.Round((decimal)item.UnitCost / factor);
                var newCost = oldStock <= 0 ? baseCost : Money.Round(((decimal)oldStock * product.CostPrice + (decimal)qtyBase * baseCost) / newStock);
                using (var updateStock = conn.CreateCommand())
                {
                    updateStock.Transaction = tx;
                    updateStock.CommandText = "UPDATE products SET stock=$stock, cost_price=$cost, updated_at=$now WHERE id=$id";
                    updateStock.AddParam("$stock", newStock); updateStock.AddParam("$cost", newCost);
                    updateStock.AddParam("$now", now); updateStock.AddParam("$id", product.Id);
                    updateStock.ExecuteNonQuery();
                }
                StockBatchLedger.Add(conn, tx, product.Id, qtyBase, baseCost);
                ProductRepository.InsertMovement(conn, product.Id, qtyBase, "po-sync", number, baseCost, "Penerimaan PO dari terminal", tx);
                SupplierProductRepository.RecordPurchasePrice(conn, tx, product.Id, supplierId, baseCost, item.Barcode);
            }
            var lineTotal = checked(item.Qty * item.UnitCost);
            computedTotal = checked(computedTotal + lineTotal);
            using var insertItem = conn.CreateCommand();
            insertItem.Transaction = tx;
            insertItem.CommandText = """
                INSERT INTO purchase_order_items(purchase_order_id,product_id,barcode,name,qty,unit_cost,received_qty,line_total,unit_id,unit_name,unit_factor)
                VALUES($po,$product,$barcode,$name,$qty,$cost,$received,$total,$unitId,$unitName,$factor)
                """;
            insertItem.AddParam("$po", poId); insertItem.AddParam("$product", product.Id);
            insertItem.AddParam("$barcode", item.Barcode.Trim()); insertItem.AddParam("$name", item.Name ?? product.Name);
            insertItem.AddParam("$qty", item.Qty); insertItem.AddParam("$cost", item.UnitCost);
            insertItem.AddParam("$received", received); insertItem.AddParam("$total", lineTotal);
            insertItem.AddParam("$unitId", unitId);
            insertItem.AddParam("$unitName", string.IsNullOrWhiteSpace(item.UnitName) ? product.Unit : item.UnitName.Trim());
            insertItem.AddParam("$factor", factor);
            insertItem.ExecuteNonQuery();
        }
        using (var fixTotal = conn.CreateCommand())
        {
            fixTotal.Transaction = tx;
            fixTotal.CommandText = "UPDATE purchase_orders SET total=$total WHERE id=$id";
            fixTotal.AddParam("$total", computedTotal); fixTotal.AddParam("$id", poId);
            fixTotal.ExecuteNonQuery();
        }
        using (var inbox = conn.CreateCommand())
        {
            inbox.Transaction = tx;
            inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
            inbox.AddParam("$u", "po:" + dto.SyncUuid); inbox.AddParam("$now", now);
            inbox.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "purchase_order", dto.SyncUuid, "upsert", new { number, total = computedTotal });
    }
}
