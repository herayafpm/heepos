using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed partial class StockOpnameRepository
{
    // Snapshot stocks are retained until the operator explicitly recounts them.
    public void SaveDraft(StockOpname draft)
    {
        if (draft.Status != "Draft" || draft.Items.Count == 0)
            throw new InvalidOperationException("Draf harus berisi minimal satu produk yang dihitung.");
        if (draft.Items.Any(i => i.PhysicalStock < 0 || i.SystemStock < 0) ||
            draft.Items.Select(i => i.ProductId).Distinct().Count() != draft.Items.Count)
            throw new InvalidOperationException("Stok tidak boleh negatif dan produk tidak boleh ganda.");

        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        var id = draft.Id;
        var number = draft.Number;
        if (id == 0)
        {
            number = NextNumber(conn, tx);
            using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO stock_opnames(number,status,note,created_at) VALUES($number,'Draft',$note,$now)";
            cmd.AddParam("$number", number); cmd.AddParam("$note", draft.Note.Trim());
            cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.ExecuteNonQuery();
            id = LastId(conn, tx);
        }
        else
        {
            using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "UPDATE stock_opnames SET note=$note,revision=revision+1 WHERE id=$id AND status='Draft' AND revision=$revision";
            cmd.AddParam("$note", draft.Note.Trim()); cmd.AddParam("$id", id); cmd.AddParam("$revision", draft.Revision);
            if (cmd.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("Draf sudah berubah atau selesai. Tutup lalu buka kembali draf terbaru.");
            using var delete = conn.CreateCommand(); delete.Transaction = tx;
            delete.CommandText = "DELETE FROM stock_opname_items WHERE stock_opname_id=$id";
            delete.AddParam("$id", id); delete.ExecuteNonQuery();
        }
        foreach (var row in draft.Items)
        {
            var product = ProductRepository.GetForUpdate(conn, tx, row.ProductId)
                ?? throw new InvalidOperationException($"Produk #{row.ProductId} tidak ditemukan.");
            using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO stock_opname_items(stock_opname_id,product_id,barcode,name,system_stock,physical_stock,difference)
                VALUES($id,$product,$barcode,$name,$system,$physical,$difference)
                """;
            cmd.AddParam("$id", id); cmd.AddParam("$product", product.Id);
            cmd.AddParam("$barcode", product.Barcode); cmd.AddParam("$name", product.Name);
            cmd.AddParam("$system", row.SystemStock); cmd.AddParam("$physical", row.PhysicalStock);
            cmd.AddParam("$difference", checked(row.PhysicalStock - row.SystemStock)); cmd.ExecuteNonQuery();
        }
        AuditLog.Write(conn, tx, "opname.draft", $"{number} · {draft.Items.Count} dihitung");
        tx.Commit();
        draft.Revision = draft.Id == 0 ? 0 : checked(draft.Revision + 1);
        draft.Id = id; draft.Number = number;
    }

    public void CompleteDraft(long id, long revision)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        string number;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT number FROM stock_opnames WHERE id=$id AND status='Draft' AND revision=$revision";
            cmd.AddParam("$id", id); cmd.AddParam("$revision", revision);
            number = cmd.ExecuteScalar()?.ToString()
                ?? throw new InvalidOperationException("Draf sudah berubah atau selesai. Buka kembali draf terbaru.");
        }
        var items = new List<StockOpnameItem>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx; cmd.CommandText = "SELECT * FROM stock_opname_items WHERE stock_opname_id=$id";
            cmd.AddParam("$id", id); using var reader = cmd.ExecuteReader();
            while (reader.Read()) items.Add(MapItem(reader));
        }
        if (items.Count == 0) throw new InvalidOperationException("Draf kosong tidak dapat diselesaikan.");
        foreach (var item in items)
        {
            var product = ProductRepository.GetForUpdate(conn, tx, item.ProductId)
                ?? throw new InvalidOperationException($"Produk {item.Name} tidak ditemukan.");
            if (product.Stock != item.SystemStock)
                throw new InvalidOperationException($"Stok {item.Name} berubah dari {item.SystemStock:N0} menjadi {product.Stock:N0}. Gunakan Hitung Ulang lalu hitung fisik kembali sebelum menyelesaikan.");
            if (item.PhysicalStock < 0) throw new InvalidOperationException("Stok fisik tidak boleh negatif.");
            var difference = checked(item.PhysicalStock - product.Stock);
            if (difference == 0) continue;
            using var update = conn.CreateCommand(); update.Transaction = tx;
            update.CommandText = "UPDATE products SET stock=$stock,updated_at=$now WHERE id=$id";
            update.AddParam("$stock", item.PhysicalStock); update.AddParam("$now", Db.Iso(DateTime.Now));
            update.AddParam("$id", product.Id); update.ExecuteNonQuery();
            StockBatchLedger.Adjust(conn, tx, product, difference);
            ProductRepository.InsertMovement(conn, product.Id, difference, "opname", number, 0, "Stok opname", tx);
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE stock_opnames SET status='Completed',completed_at=$now,revision=revision+1 WHERE id=$id";
            cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.AddParam("$id", id); cmd.ExecuteNonQuery();
        }
        AuditLog.Write(conn, tx, "opname.commit", $"{number} · {items.Count} dihitung");
        tx.Commit();
    }
}
