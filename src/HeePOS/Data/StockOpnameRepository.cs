using Microsoft.Data.Sqlite;
using HeePOS.Models;

namespace HeePOS.Data;

public sealed class StockOpnameRepository
{
    public List<StockOpname> GetAll(int limit = 200)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT so.*, (SELECT COUNT(*) FROM stock_opname_items i WHERE i.stock_opname_id = so.id) AS item_count,
                   (SELECT COALESCE(SUM(i.difference),0) FROM stock_opname_items i WHERE i.stock_opname_id = so.id) AS total_difference
            FROM stock_opnames so ORDER BY so.id DESC LIMIT $limit
            """;
        cmd.AddParam("$limit", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<StockOpname>();
        while (reader.Read())
        {
            var item = Map(reader);
            item.ItemCount = reader.GetInt32(reader.GetOrdinal("item_count"));
            item.TotalDifference = reader.GetInt64(reader.GetOrdinal("total_difference"));
            list.Add(item);
        }
        return list;
    }

    public StockOpname? GetById(long id)
    {
        using var conn = Db.Open();
        StockOpname? opname;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT * FROM stock_opnames WHERE id = $id";
            cmd.AddParam("$id", id);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            opname = Map(reader);
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT * FROM stock_opname_items WHERE stock_opname_id = $id ORDER BY id";
            cmd.AddParam("$id", id);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) opname.Items.Add(MapItem(reader));
        }
        opname.ItemCount = opname.Items.Count;
        opname.TotalDifference = opname.Items.Sum(i => i.Difference);
        return opname;
    }

    /// <summary>Menyimpan hasil hitung fisik. Hanya produk yang dihitung yang dikirim.</summary>
    public long Commit(IReadOnlyDictionary<long, long> physicalByProduct, string note)
    {
        if (physicalByProduct.Count == 0)
            throw new InvalidOperationException("Tidak ada produk yang dihitung.");

        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        var now = Db.Iso(DateTime.Now);

        var number = NextNumber(conn, tx);
        using (var header = conn.CreateCommand())
        {
            header.Transaction = tx;
            header.CommandText = """
                INSERT INTO stock_opnames(number, status, note, created_at, completed_at)
                VALUES($number, 'Completed', $note, $now, $now)
                """;
            header.AddParam("$number", number);
            header.AddParam("$note", note.Trim());
            header.AddParam("$now", now);
            header.ExecuteNonQuery();
        }

        var opnameId = LastId(conn, tx);
        using var insertItem = conn.CreateCommand();
        insertItem.Transaction = tx;
        insertItem.CommandText = """
            INSERT INTO stock_opname_items(stock_opname_id, product_id, barcode, name,
                system_stock, physical_stock, difference)
            VALUES($so, $product, $barcode, $name, $system, $physical, $difference)
            """;
        var pSo = insertItem.Parameters.Add("$so", SqliteType.Integer);
        var pProduct = insertItem.Parameters.Add("$product", SqliteType.Integer);
        var pBarcode = insertItem.Parameters.Add("$barcode", SqliteType.Text);
        var pName = insertItem.Parameters.Add("$name", SqliteType.Text);
        var pSystem = insertItem.Parameters.Add("$system", SqliteType.Integer);
        var pPhysical = insertItem.Parameters.Add("$physical", SqliteType.Integer);
        var pDifference = insertItem.Parameters.Add("$difference", SqliteType.Integer);

        var changed = 0;
        foreach (var (productId, physical) in physicalByProduct)
        {
            if (physical < 0) throw new InvalidOperationException("Stok fisik tidak boleh negatif.");
            var product = ProductRepository.GetForUpdate(conn, tx, productId)
                          ?? throw new InvalidOperationException($"Produk #{productId} tidak ditemukan.");
            var difference = physical - product.Stock;

            pSo.Value = opnameId;
            pProduct.Value = product.Id;
            pBarcode.Value = product.Barcode;
            pName.Value = product.Name;
            pSystem.Value = product.Stock;
            pPhysical.Value = physical;
            pDifference.Value = difference;
            insertItem.ExecuteNonQuery();

            if (difference == 0) continue;
            using (var update = conn.CreateCommand())
            {
                update.Transaction = tx;
                update.CommandText = """
                    UPDATE products SET stock = $stock, updated_at = $now WHERE id = $id
                    """;
                update.AddParam("$stock", physical);
                update.AddParam("$now", now);
                update.AddParam("$id", product.Id);
                update.ExecuteNonQuery();
            }

            StockBatchLedger.Adjust(conn, tx, product, difference);
            ProductRepository.InsertMovement(conn, product.Id, difference, "opname", number,
                0, "Stok opname", tx);
            changed++;
        }

        tx.Commit();
        Audit("opname.commit", $"{number} · {physicalByProduct.Count} dihitung, {changed} disesuaikan");
        return opnameId;
    }

    private static string NextNumber(SqliteConnection conn, SqliteTransaction tx)
    {
        var prefix = $"SO-{DateTime.Now:yyyyMMdd}-";
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT number FROM stock_opnames WHERE number LIKE $p ORDER BY number DESC LIMIT 1";
        cmd.AddParam("$p", prefix + "%");
        var last = cmd.ExecuteScalar() as string;
        var next = 1;
        if (last is not null && int.TryParse(last[prefix.Length..], out var n)) next = n + 1;
        return prefix + next.ToString("0000");
    }

    private static long LastId(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT last_insert_rowid()";
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    private static StockOpname Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        Number = r.GetString(r.GetOrdinal("number")),
        Status = r.GetString(r.GetOrdinal("status")),
        Note = r.GetString(r.GetOrdinal("note")),
        CreatedAt = Db.ParseDate(r.GetString(r.GetOrdinal("created_at"))),
        CompletedAt = r.IsDBNull(r.GetOrdinal("completed_at"))
            ? null : Db.ParseDate(r.GetString(r.GetOrdinal("completed_at")))
    };

    private static StockOpnameItem MapItem(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        StockOpnameId = r.GetInt64(r.GetOrdinal("stock_opname_id")),
        ProductId = r.GetInt64(r.GetOrdinal("product_id")),
        Barcode = r.GetString(r.GetOrdinal("barcode")),
        Name = r.GetString(r.GetOrdinal("name")),
        SystemStock = r.GetInt64(r.GetOrdinal("system_stock")),
        PhysicalStock = r.GetInt64(r.GetOrdinal("physical_stock")),
        Difference = r.GetInt64(r.GetOrdinal("difference"))
    };

    private static void Audit(string action, string detail)
    {
        try { new SettingsRepository().AddAudit(action, detail); } catch { }
    }
}
