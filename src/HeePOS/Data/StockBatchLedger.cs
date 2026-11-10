using Microsoft.Data.Sqlite;
using HeePOS.Models;

namespace HeePOS.Data;

internal sealed record BatchTake(long BatchId, long Qty);

internal static class StockBatchLedger
{
    internal static long Add(SqliteConnection conn, SqliteTransaction tx, long productId,
        long qty, long cost, DateTime? expiry = null)
    {
        if (qty <= 0) return 0;
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO product_batches(product_id,expiry_date,qty_remaining,unit_cost,created_at) VALUES($p,$e,$q,$c,$now)";
        cmd.AddParam("$p", productId); cmd.AddParam("$e", expiry?.ToString("yyyy-MM-dd"));
        cmd.AddParam("$q", qty); cmd.AddParam("$c", cost); cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
        cmd.CommandText = "SELECT last_insert_rowid()"; return Convert.ToInt64(cmd.ExecuteScalar());
    }

    internal static List<BatchTake> Take(SqliteConnection conn, SqliteTransaction tx, long productId, long qty)
    {
        var batches = new List<BatchTake>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT id, qty_remaining FROM product_batches WHERE product_id=$p AND qty_remaining>0
                ORDER BY expiry_date IS NULL,expiry_date,id
                """;
            cmd.AddParam("$p", productId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) batches.Add(new BatchTake(r.GetInt64(0), r.GetInt64(1)));
        }
        var taken = new List<BatchTake>();
        foreach (var batch in batches)
        {
            if (qty == 0) break;
            var count = Math.Min(qty, batch.Qty);
            using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "UPDATE product_batches SET qty_remaining=qty_remaining-$q WHERE id=$id";
            cmd.AddParam("$q", count); cmd.AddParam("$id", batch.BatchId); cmd.ExecuteNonQuery();
            taken.Add(new BatchTake(batch.BatchId, count)); qty -= count;
        }
        if (qty != 0) throw new InvalidOperationException("Saldo batch tidak sesuai stok. Periksa data stok.");
        return taken;
    }

    internal static void Adjust(SqliteConnection conn, SqliteTransaction tx, Product product, long delta)
    {
        if (delta > 0) Add(conn, tx, product.Id, delta, product.CostPrice);
        else if (delta < 0) Take(conn, tx, product.Id, checked(-delta));
    }

    internal static void SaveAllocation(SqliteConnection conn, SqliteTransaction tx, long itemId, List<BatchTake> taken)
    {
        foreach (var batch in taken)
        {
            using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO sale_item_batches(sale_item_id,batch_id,qty) VALUES($i,$b,$q)";
            cmd.AddParam("$i", itemId); cmd.AddParam("$b", batch.BatchId); cmd.AddParam("$q", batch.Qty);
            cmd.ExecuteNonQuery();
        }
    }

    internal static void Restore(SqliteConnection conn, SqliteTransaction tx, SaleItem item, long qty)
    {
        // ReturnedQty includes damaged returns, so they cannot later restore the same units.
        long offset = checked(item.ReturnedQty * item.UnitFactor), remaining = checked(qty * item.UnitFactor);
        var allocated = new List<BatchTake>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT batch_id,qty FROM sale_item_batches WHERE sale_item_id=$i ORDER BY id";
            cmd.AddParam("$i", item.Id);
            using var r = cmd.ExecuteReader();
            while (r.Read()) allocated.Add(new BatchTake(r.GetInt64(0), r.GetInt64(1)));
        }
        foreach (var batch in allocated)
        {
            if (remaining == 0) break;
            var skip = Math.Min(offset, batch.Qty); offset -= skip;
            var count = Math.Min(remaining, batch.Qty - skip);
            if (count == 0) continue;
            using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "UPDATE product_batches SET qty_remaining=qty_remaining+$q WHERE id=$id";
            cmd.AddParam("$q", count); cmd.AddParam("$id", batch.BatchId); cmd.ExecuteNonQuery();
            remaining -= count;
        }
        // Legacy sales have no batch allocation; never invent an expiry date.
        Add(conn, tx, item.ProductId, remaining, item.UnitCost / item.UnitFactor);
    }
}
