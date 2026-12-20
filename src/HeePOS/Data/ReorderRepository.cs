using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

public sealed class ReorderRepository
{
    // Draf turut dihitung agar membuat usulan menjadi draf tidak menggandakan jumlah pada usulan berikutnya.
    private const string IncomingSql = """
        SELECT i.qty,i.received_qty,i.unit_factor
        FROM purchase_order_items i JOIN purchase_orders po ON po.id=i.purchase_order_id
        WHERE i.product_id=$id AND po.status IN ('Draft','Ordered','PartiallyReceived') AND i.qty>i.received_qty
        """;

    public List<ReorderSuggestion> GetAll(string query, int multiplier = 2, int offset = 0)
    {
        OperatorSession.RequireManager();
        if (multiplier is < 1 or > 10 || offset < 0) throw new InvalidOperationException("Pengali target harus 1–10 dan halaman harus valid.");
        using var c = Db.Open(); using var tx = c.BeginTransaction(deferred: true);
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = """
            SELECT id FROM products WHERE is_active=1 AND is_stockless=0 AND stock<=min_stock
                AND ($query='' OR instr(lower(name),lower($query))>0 OR instr(lower(barcode),lower($query))>0)
            ORDER BY name,id LIMIT 101 OFFSET $offset
            """;
        q.AddParam("$query", query.Trim()); q.AddParam("$offset", offset);
        var ids = new List<long>();
        using (var r = q.ExecuteReader()) while (r.Read()) ids.Add(r.GetInt64(0));
        var rows = ids.Select(id => TryRead(c, tx, id, multiplier))
            .Where(row => row is not null).Select(row => row!).ToList();
        tx.Commit(); return rows;
    }

    private static ReorderSuggestion? TryRead(SqliteConnection c, SqliteTransaction tx, long id, int multiplier)
    {
        var p = ProductRepository.GetForUpdate(c, tx, id);
        if (p is null || !p.IsActive || p.Stock > p.MinStock) return null;
        return Build(c, tx, p, multiplier);
    }

    private static ReorderSuggestion Read(SqliteConnection c, SqliteTransaction tx, long id, int multiplier)
    {
        var p = ProductRepository.GetForUpdate(c, tx, id)
            ?? throw new InvalidOperationException("Produk tidak ditemukan. Muat ulang saran belanja.");
        if (!p.IsActive || p.Stock > p.MinStock)
            throw new InvalidOperationException($"{p.Name} sudah tidak memenuhi kriteria stok minimum. Muat ulang saran belanja.");
        return Build(c, tx, p, multiplier);
    }

    private static ReorderSuggestion Build(SqliteConnection c, SqliteTransaction tx, Product p, int multiplier)
    {
        if (p.Stock < 0 || p.MinStock < 0 || p.CostPrice < 0)
            throw new InvalidOperationException($"Stok/harga {p.Name} tidak valid.");
        using var q = c.CreateCommand(); q.Transaction = tx; q.CommandText = IncomingSql; q.AddParam("$id", p.Id);
        long incoming = 0;
        using (var r = q.ExecuteReader()) while (r.Read())
        {
            var ordered = r.GetInt64(0); var received = r.GetInt64(1); var factor = r.GetInt64(2);
            if (received < 0 || factor <= 0) throw new InvalidOperationException($"Sisa PO {p.Name} tidak valid.");
            incoming = checked(incoming + checked((ordered - received) * factor));
        }
        var target = Math.Max(1, checked(p.MinStock * multiplier));
        var qty = (long)Math.Max(0, (decimal)target - p.Stock - incoming);
        return new(p.Id, p.Barcode, p.Name, p.Unit, p.Stock, p.MinStock, incoming, p.CostPrice, target, qty);
    }

    public PurchaseOrder CreateDraft(long supplierId, IReadOnlyList<ReorderRequest> requests, int multiplier, string note)
    {
        OperatorSession.RequireManager();
        if (requests.Count is < 1 or > 100 || requests.Any(r => r.Qty <= 0) ||
            requests.Select(r => r.Snapshot.ProductId).Distinct().Count() != requests.Count || multiplier is < 1 or > 10 || note.Length > 1000)
            throw new InvalidOperationException("Pilih 1–100 produk berbeda dengan jumlah positif dan target yang valid.");
        var po = new PurchaseOrder { SupplierId = supplierId, Status = "Draft", OrderDate = DateTime.Now,
            Note = "Saran belanja ulang. " + note.Trim() };
        foreach (var request in requests)
        {
            var s = request.Snapshot;
            po.Items.Add(new PurchaseOrderItem { ProductId = s.ProductId, Barcode = s.Barcode, Name = s.Name,
                Qty = request.Qty, UnitCost = s.UnitCost, UnitName = s.Unit, UnitFactor = 1 });
        }
        new PurchaseOrderRepository().Save(po, (c, tx) =>
        {
            OperatorSession.ValidateManager(c, tx);
            foreach (var request in requests)
                if (Read(c, tx, request.Snapshot.ProductId, multiplier) != request.Snapshot)
                    throw new InvalidOperationException($"Stok, harga, produk atau PO {request.Snapshot.Name} berubah. Muat ulang saran belanja sebelum menyimpan.");
            AuditLog.Write(c, tx, "po.reorder", $"{requests.Count} produk · pemasok #{supplierId} · target {multiplier} × stok minimum");
        });
        AppLog.Info("reorder", $"draft po={po.Number} items={requests.Count} supplier={supplierId} multiplier={multiplier}");
        return po;
    }
}
