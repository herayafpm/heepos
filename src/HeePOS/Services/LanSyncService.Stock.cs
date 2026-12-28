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
    /// <summary>LWW master produk dari terminal: metadata diperbarui, stok host tetap otoritatif.</summary>
    public static bool ApplyRemoteProduct(SqliteConnection conn, SqliteTransaction tx, LanProductDto dto, string deviceId = "", bool force = false)
    {
        if (string.IsNullOrWhiteSpace(dto.Barcode) || string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidOperationException("Produk sinkronisasi tanpa barcode/nama.");
        var now = Db.Iso(DateTime.Now);
        long? existing = null;
        string hostUpdated = "";
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id,updated_at FROM products WHERE barcode=$b";
            find.AddParam("$b", dto.Barcode.Trim());
            using var r = find.ExecuteReader();
            if (r.Read()) { existing = r.GetInt64(0); hostUpdated = r.GetString(1); }
        }
        var incoming = Db.ParseDate(string.IsNullOrWhiteSpace(dto.UpdatedAt) ? now : dto.UpdatedAt);
        if (!force && existing is not null && incoming < Db.ParseDate(hostUpdated))
        {
            SyncRepository.RecordConflict(conn, tx, "product", dto.Barcode, deviceId,
                "host_wins_newer", $"Versi host {hostUpdated} lebih baru dari kiriman {dto.UpdatedAt}",
                JsonSerializer.Serialize(dto));
            return false;
        }
        var incomingUpdated = Db.Iso(incoming == DateTime.MinValue ? DateTime.Now : incoming);
        if (existing is null)
        {
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO products(barcode,scale_plu,name,category,unit,cost_price,sell_price,stock,min_stock,
                    track_expiry,is_active,created_at,updated_at,is_favorite,is_stockless,sync_uuid)
                VALUES($b,$plu,$n,$c,$u,$cost,$sell,$stock,$min,$track,$active,$now,$updated,$fav,$sl,$uuid)
                """;
            insert.AddParam("$b", dto.Barcode.Trim()); insert.AddParam("$plu", dto.ScalePlu.Trim());
            insert.AddParam("$n", dto.Name.Trim()); insert.AddParam("$c", dto.Category.Trim());
            insert.AddParam("$u", string.IsNullOrWhiteSpace(dto.Unit) ? "pcs" : dto.Unit.Trim());
            insert.AddParam("$cost", dto.CostPrice); insert.AddParam("$sell", dto.SellPrice);
            insert.AddParam("$stock", dto.IsStockless ? 0 : dto.Stock); insert.AddParam("$min", dto.MinStock);
            insert.AddParam("$track", dto.TrackExpiry ? 1 : 0); insert.AddParam("$active", dto.IsActive ? 1 : 0);
            insert.AddParam("$now", now); insert.AddParam("$updated", incomingUpdated);
            insert.AddParam("$fav", dto.IsFavorite ? 1 : 0); insert.AddParam("$sl", dto.IsStockless ? 1 : 0);
            insert.AddParam("$uuid", SyncIds.NewUuid());
            insert.ExecuteNonQuery();
            using var id = conn.CreateCommand();
            id.Transaction = tx; id.CommandText = "SELECT last_insert_rowid()";
            var newId = Convert.ToInt64(id.ExecuteScalar());
            if (!dto.IsStockless && dto.Stock > 0) StockBatchLedger.Add(conn, tx, newId, dto.Stock, dto.CostPrice);
        }
        else
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE products SET name=$n,category=$c,unit=$u,scale_plu=$plu,cost_price=$cost,sell_price=$sell,
                    min_stock=$min,track_expiry=$track,is_active=$active,is_favorite=$fav,updated_at=$updated,
                    is_stockless=CASE WHEN $sl=1 AND stock=0 THEN 1 ELSE is_stockless END
                WHERE id=$id
                """;
            update.AddParam("$id", existing.Value); update.AddParam("$n", dto.Name.Trim());
            update.AddParam("$c", dto.Category.Trim());
            update.AddParam("$u", string.IsNullOrWhiteSpace(dto.Unit) ? "pcs" : dto.Unit.Trim());
            update.AddParam("$plu", dto.ScalePlu.Trim()); update.AddParam("$cost", dto.CostPrice);
            update.AddParam("$sell", dto.SellPrice); update.AddParam("$min", dto.MinStock);
            update.AddParam("$track", dto.TrackExpiry ? 1 : 0); update.AddParam("$active", dto.IsActive ? 1 : 0);
            update.AddParam("$fav", dto.IsFavorite ? 1 : 0); update.AddParam("$updated", incomingUpdated);
            update.AddParam("$sl", dto.IsStockless ? 1 : 0);
            update.ExecuteNonQuery();
            foreach (var u in dto.Units)
            {
                if (string.IsNullOrWhiteSpace(u.Name)) continue;
                using var unit = conn.CreateCommand();
                unit.Transaction = tx;
                unit.CommandText = """
                    INSERT INTO product_units(product_id,name,barcode,factor,sell_price,is_active)
                    VALUES($p,$n,$b,$f,$s,$a)
                    ON CONFLICT(product_id,name) DO UPDATE SET barcode=excluded.barcode, factor=excluded.factor,
                        sell_price=excluded.sell_price, is_active=excluded.is_active
                    """;
                unit.AddParam("$p", existing.Value); unit.AddParam("$n", u.Name.Trim());
                unit.AddParam("$b", u.Barcode.Trim()); unit.AddParam("$f", u.Factor);
                unit.AddParam("$s", u.SellPrice); unit.AddParam("$a", u.IsActive ? 1 : 0);
                unit.ExecuteNonQuery();
            }
        }
        using (var inbox = conn.CreateCommand())
        {
            inbox.Transaction = tx;
            inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
            inbox.AddParam("$u", "product:" + dto.Barcode.Trim().ToUpperInvariant() + ":" + incomingUpdated);
            inbox.AddParam("$now", now);
            inbox.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "product", dto.Barcode.Trim(), "upsert", new { dto.Barcode, dto.Name });
        return true;
    }

    public static bool ApplyRemoteTransfer(SqliteConnection conn, SqliteTransaction tx, LanTransferDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Transfer sinkronisasi tanpa UUID.");
        using (var exists = conn.CreateCommand())
        {
            exists.Transaction = tx;
            exists.CommandText = "SELECT COUNT(*) FROM stock_transfers WHERE sync_uuid=$u";
            exists.AddParam("$u", dto.SyncUuid);
            if (Convert.ToInt64(exists.ExecuteScalar()) > 0) return false;
        }
        if (dto.Qty <= 0) throw new InvalidOperationException("Jumlah transfer sinkronisasi tidak valid.");
        Product? product = null;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT * FROM products WHERE barcode=$b";
            find.AddParam("$b", dto.ProductBarcode.Trim());
            using var r = find.ExecuteReader();
            if (r.Read()) product = ProductRepository.Map(r);
        }
        if (product is null) throw new InvalidOperationException($"Produk {dto.ProductBarcode} untuk transfer tidak ditemukan di host.");
        if (product.IsStockless) throw new InvalidOperationException("Produk jasa tidak dapat ditransfer.");
        long Location(string code)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id FROM stock_locations WHERE code=$c COLLATE NOCASE AND active=1";
            cmd.AddParam("$c", code);
            return cmd.ExecuteScalar() is long id ? id : throw new InvalidOperationException($"Lokasi {code} tidak ditemukan di host.");
        }
        var fromId = Location(dto.FromLocationCode);
        var toId = Location(dto.ToLocationCode);
        if (fromId == toId) throw new InvalidOperationException("Lokasi asal dan tujuan transfer sama.");
        long defaultId;
        using (var def = conn.CreateCommand())
        {
            def.Transaction = tx;
            def.CommandText = "SELECT id FROM stock_locations WHERE is_default=1 LIMIT 1";
            defaultId = Convert.ToInt64(def.ExecuteScalar());
        }
        long sourceStock;
        using (var read = conn.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = fromId == defaultId
                ? "SELECT stock FROM products WHERE id=$p"
                : "SELECT COALESCE((SELECT stock FROM product_stock WHERE product_id=$p AND location_id=$l),0)";
            read.AddParam("$p", product.Id);
            if (fromId != defaultId) read.AddParam("$l", fromId);
            sourceStock = Convert.ToInt64(read.ExecuteScalar());
        }
        if (sourceStock < dto.Qty)
            throw new InvalidOperationException($"Stok {product.Name} di lokasi asal host hanya {sourceStock:N0}.");
        var now = Db.Iso(DateTime.Now);
        void Exec(string sql, params (string Name, object Value)[] args)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx; cmd.CommandText = sql;
            foreach (var arg in args) cmd.AddParam(arg.Name, arg.Value);
            cmd.ExecuteNonQuery();
        }
        if (fromId == defaultId)
        {
            Exec("UPDATE products SET stock=stock-$q, updated_at=$now WHERE id=$p", ("$q", dto.Qty), ("$now", now), ("$p", product.Id));
            long batchTotal;
            using (var b = conn.CreateCommand())
            {
                b.Transaction = tx; b.CommandText = "SELECT COALESCE(SUM(qty_remaining),0) FROM product_batches WHERE product_id=$p";
                b.AddParam("$p", product.Id); batchTotal = Convert.ToInt64(b.ExecuteScalar());
            }
            if (batchTotal >= dto.Qty) StockBatchLedger.Take(conn, tx, product.Id, dto.Qty);
        }
        else
        {
            Exec("UPDATE product_stock SET stock=stock-$q, updated_at=$now WHERE product_id=$p AND location_id=$l",
                ("$q", dto.Qty), ("$now", now), ("$p", product.Id), ("$l", fromId));
        }
        if (toId == defaultId)
        {
            Exec("UPDATE products SET stock=stock+$q, updated_at=$now WHERE id=$p", ("$q", dto.Qty), ("$now", now), ("$p", product.Id));
            StockBatchLedger.Add(conn, tx, product.Id, dto.Qty, product.CostPrice);
        }
        else
        {
            Exec("""
                INSERT INTO product_stock(product_id,location_id,stock,min_stock,updated_at)
                VALUES($p,$l,$q,0,$now)
                ON CONFLICT(product_id,location_id) DO UPDATE SET stock=stock+excluded.stock, updated_at=excluded.updated_at
                """, ("$p", product.Id), ("$l", toId), ("$q", dto.Qty), ("$now", now));
        }
        var number = string.IsNullOrWhiteSpace(dto.Number) ? "TRF-SYNC-" + dto.SyncUuid[..8].ToUpperInvariant() : dto.Number;
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx; check.CommandText = "SELECT COUNT(*) FROM stock_transfers WHERE number=$n";
            check.AddParam("$n", number);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) number += "-" + dto.SyncUuid[..4].ToUpperInvariant();
        }
        using (var insert = conn.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO stock_transfers(number,product_id,from_location_id,to_location_id,qty,unit_cost,note,operator_name,sync_uuid,created_at)
                VALUES($n,$p,$f,$t,$q,$c,$note,$op,$uuid,$created)
                """;
            insert.AddParam("$n", number); insert.AddParam("$p", product.Id);
            insert.AddParam("$f", fromId); insert.AddParam("$t", toId); insert.AddParam("$q", dto.Qty);
            insert.AddParam("$c", dto.UnitCost); insert.AddParam("$note", dto.Note ?? "");
            insert.AddParam("$op", dto.OperatorName ?? ""); insert.AddParam("$uuid", dto.SyncUuid);
            insert.AddParam("$created", Db.Iso(dto.CreatedAt == default ? DateTime.Now : dto.CreatedAt));
            insert.ExecuteNonQuery();
        }
        ProductRepository.InsertMovement(conn, product.Id, -dto.Qty, "transfer-sync", number, product.CostPrice, "Transfer dari terminal", tx);
        ProductRepository.InsertMovement(conn, product.Id, dto.Qty, "transfer-sync", number, product.CostPrice, "Transfer dari terminal", tx);
        using (var inbox = conn.CreateCommand())
        {
            inbox.Transaction = tx;
            inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
            inbox.AddParam("$u", "transfer:" + dto.SyncUuid); inbox.AddParam("$now", now);
            inbox.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "stock_transfer", dto.SyncUuid, "upsert", new { dto.ProductBarcode, dto.Qty, dto.FromLocationCode, dto.ToLocationCode });
        return true;
    }
}
