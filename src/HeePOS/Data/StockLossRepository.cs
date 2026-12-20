using System.Text;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

public sealed class StockLossRepository
{
    public void Record(Product expectedProduct, ProductBatch expectedBatch, long qty, string kind, string reason)
    {
        OperatorSession.RequireManager();
        reason = reason.Trim();
        if (qty <= 0 || kind is not ("Rusak" or "Hilang" or "Kedaluwarsa") || reason.Length is < 1 or > 1000)
            throw new InvalidOperationException("Isi jumlah bulat positif, jenis kerugian dan alasan (maksimal 1.000 karakter).");
        using var c = Db.Open(); using var tx = c.BeginTransaction();
        OperatorSession.ValidateManager(c, tx);
        var p = ProductRepository.GetForUpdate(c, tx, expectedProduct.Id)
            ?? throw new InvalidOperationException("Produk tidak ditemukan.");
        if (p.Stock != expectedProduct.Stock || p.CostPrice != expectedProduct.CostPrice || p.Unit != expectedProduct.Unit)
            throw new InvalidOperationException("Stok, harga beli atau satuan telah berubah. Tutup dan buka kembali pencatatan.");
        if (p.Stock < qty || p.CostPrice < 0) throw new InvalidOperationException("Jumlah melebihi stok atau harga beli tidak valid.");
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "SELECT qty_remaining,expiry_date FROM product_batches WHERE id=$batch AND product_id=$product";
        q.AddParam("$batch", expectedBatch.Id); q.AddParam("$product", p.Id);
        string? expiry;
        using (var r = q.ExecuteReader())
        {
            if (!r.Read() || r.GetInt64(0) != expectedBatch.QtyRemaining || r.GetInt64(0) < qty)
                throw new InvalidOperationException("Sisa batch berubah atau tidak cukup. Tutup dan buka kembali pencatatan.");
            expiry = r.IsDBNull(1) ? null : r.GetString(1);
        }
        if ((expiry is null ? (DateTime?)null : Db.ParseDate(expiry).Date) != expectedBatch.ExpiryDate?.Date)
            throw new InvalidOperationException("Tanggal batch berubah. Tutup dan buka kembali pencatatan.");
        if (kind == "Kedaluwarsa" && expiry is not null && Db.ParseDate(expiry).Date > DateTime.Today)
            throw new InvalidOperationException("Batch belum mencapai tanggal kedaluwarsa. Pilih batch atau jenis kerugian yang sesuai.");
        var total = checked(qty * p.CostPrice);
        var now = Db.Iso(DateTime.Now);
        q.CommandText = "UPDATE product_batches SET qty_remaining=qty_remaining-$qty WHERE id=$batch AND product_id=$product AND qty_remaining>=$qty";
        q.AddParam("$qty", qty);
        if (q.ExecuteNonQuery() != 1) throw new InvalidOperationException("Sisa batch tidak cukup.");
        q.CommandText = "UPDATE products SET stock=stock-$qty,updated_at=$now WHERE id=$product AND stock>=$qty";
        q.AddParam("$now", now);
        if (q.ExecuteNonQuery() != 1) throw new InvalidOperationException("Stok tidak cukup.");
        q.CommandText = """
            INSERT INTO stock_losses(product_id,batch_id,product_name,barcode,unit,expiry_date,qty,unit_cost,
                total_cost,kind,reason,created_at,operator_name)
            VALUES($product,$batch,$name,$barcode,$unit,$expiry,$qty,$cost,$total,$kind,$reason,$now,$operator)
            """;
        q.AddParam("$name", p.Name); q.AddParam("$barcode", p.Barcode); q.AddParam("$unit", p.Unit);
        q.AddParam("$expiry", expiry); q.AddParam("$cost", p.CostPrice); q.AddParam("$total", total);
        q.AddParam("$kind", kind); q.AddParam("$reason", reason);
        q.AddParam("$operator", OperatorSession.Current?.Name ?? "Pemilik lokal"); q.ExecuteNonQuery();
        q.CommandText = "SELECT last_insert_rowid()";
        var id = Convert.ToInt64(q.ExecuteScalar());
        ProductRepository.InsertMovement(c, p.Id, -qty, "loss-" + kind, $"LOSS-{id}", p.CostPrice,
            $"{kind} · batch #{expectedBatch.Id} · {reason}", tx);
        AuditLog.Write(c, tx, "stock.loss", $"LOSS-{id} · {p.Name} · batch #{expectedBatch.Id} · {qty:N0} {p.Unit} · {kind} · {total:N0} · {reason}");
        tx.Commit();
        AppLog.Info("stock.loss", $"id=LOSS-{id} product={p.Id} qty={qty} kind={kind} total={total} operator={OperatorSession.Current?.Name ?? "Pemilik lokal"}");
    }

    public List<StockLoss> GetAll(DateTime from, DateTime to, int offset = 0)
    {
        OperatorSession.RequireManager();
        ValidatePeriod(from, to);
        if (offset < 0) throw new InvalidOperationException("Halaman tidak valid.");
        using var c = Db.Open(); using var q = c.CreateCommand();
        q.CommandText = "SELECT * FROM stock_losses WHERE created_at >= $f AND created_at < $t ORDER BY id DESC LIMIT 101 OFFSET $offset";
        q.AddParam("$f", Db.Iso(from.Date)); q.AddParam("$t", Db.Iso(to.Date.AddDays(1))); q.AddParam("$offset", offset);
        var rows = new List<StockLoss>(); using var r = q.ExecuteReader();
        while (r.Read()) rows.Add(Map(r));
        return rows;
    }

    public string LoadReport(DateTime from, DateTime to, CancellationToken cancellation = default)
    {
        OperatorSession.RequireManager(); ValidatePeriod(from, to);
        using var c = Db.Open(); using var tx = c.BeginTransaction(deferred: true);
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.AddParam("$f", Db.Iso(from.Date)); q.AddParam("$t", Db.Iso(to.Date.AddDays(1)));
        var text = new StringBuilder($"Periode {from:dd/MM/yyyy} – {to:dd/MM/yyyy}\n");
        text.AppendLine("Kerugian dinilai dari harga beli rata-rata per satuan dasar saat dicatat. Tidak mengubah kas atau harga rata-rata sisa stok.\n");
        q.CommandText = "SELECT kind,SUM(total_cost),COUNT(*) FROM stock_losses WHERE created_at >= $f AND created_at < $t GROUP BY kind ORDER BY kind";
        long total = 0;
        using (var r = q.ExecuteReader()) while (r.Read())
        {
            cancellation.ThrowIfCancellationRequested();
            total = checked(total + r.GetInt64(1));
            text.AppendLine($"{r.GetString(0)} · {r.GetInt64(2):N0} catatan · {Money.Format(r.GetInt64(1))}");
        }
        text.AppendLine($"TOTAL KERUGIAN {Money.Format(total)}\n");
        q.CommandText = "SELECT * FROM stock_losses WHERE created_at >= $f AND created_at < $t ORDER BY id";
        using (var r = q.ExecuteReader()) while (r.Read())
        {
            cancellation.ThrowIfCancellationRequested();
            var row = Map(r);
            text.AppendLine($"LOSS-{row.Id} · {row.CreatedAt:dd/MM/yyyy HH:mm:ss} · {row.ProductName} ({row.Barcode}) · batch #{row.BatchId} · kedaluwarsa {row.ExpiryLabel}\n{row.Kind} · {row.Qty:N0} {row.Unit} × {Money.Format(row.UnitCost)} = {row.TotalLabel} · {row.OperatorName}\nAlasan: {row.Reason}\n");
        }
        cancellation.ThrowIfCancellationRequested();
        tx.Commit(); return text.ToString();
    }

    private static void ValidatePeriod(DateTime from, DateTime to)
    {
        if (to.Date < from.Date) throw new InvalidOperationException("Periode tidak valid.");
    }

    private static StockLoss Map(SqliteDataReader r) => new(
        r.GetInt64(r.GetOrdinal("id")), Db.ParseDate(r.GetString(r.GetOrdinal("created_at"))),
        r.GetInt64(r.GetOrdinal("product_id")), r.GetInt64(r.GetOrdinal("batch_id")),
        r.GetString(r.GetOrdinal("product_name")), r.GetString(r.GetOrdinal("barcode")), r.GetString(r.GetOrdinal("unit")),
        r.IsDBNull(r.GetOrdinal("expiry_date")) ? "Belum diketahui" : Db.ParseDate(r.GetString(r.GetOrdinal("expiry_date"))).ToString("dd/MM/yyyy"),
        r.GetInt64(r.GetOrdinal("qty")), r.GetInt64(r.GetOrdinal("unit_cost")), r.GetInt64(r.GetOrdinal("total_cost")),
        r.GetString(r.GetOrdinal("kind")), r.GetString(r.GetOrdinal("reason")), r.GetString(r.GetOrdinal("operator_name")));
}
