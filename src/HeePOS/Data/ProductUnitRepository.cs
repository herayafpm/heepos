using HeePOS.Models;
using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

public sealed class ProductUnitRepository
{
    public List<ProductUnit> GetAll(long productId, bool includeInactive = false)
    {
        using var conn = Db.Open(); using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM product_units WHERE product_id=$p AND ($all=1 OR is_active=1) ORDER BY factor,name";
        cmd.AddParam("$p", productId); cmd.AddParam("$all", includeInactive ? 1 : 0);
        using var r = cmd.ExecuteReader(); var rows = new List<ProductUnit>();
        while (r.Read()) rows.Add(Map(r)); return rows;
    }
    public ProductUnit? Get(long id)
    {
        using var conn = Db.Open(); return Get(conn, null, id);
    }
    internal static ProductUnit? Get(SqliteConnection conn, SqliteTransaction? tx, long id)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT * FROM product_units WHERE id=$id"; cmd.AddParam("$id", id);
        using var r = cmd.ExecuteReader(); return r.Read() ? Map(r) : null;
    }
    public void Save(ProductUnit unit)
    {
        if (unit.Factor < 1 || unit.Factor > 1_000_000_000 || unit.SellPrice < 0 ||
            string.IsNullOrWhiteSpace(unit.Name) || unit.Name.Trim().Length > 40 || unit.Barcode.Trim().Length > 100)
            throw new InvalidOperationException("Isi nama satuan (maksimal 40 karakter), konversi 1–1.000.000.000 dan harga tidak negatif.");
        using var conn = Db.Open(); using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        var product = ProductRepository.GetForUpdate(conn, tx, unit.ProductId)
            ?? throw new InvalidOperationException("Produk tidak ditemukan.");
        if (string.Equals(product.Unit, unit.Name.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Nama satuan tambahan harus berbeda dari satuan dasar.");
        _ = checked(product.CostPrice * unit.Factor);
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = unit.Id == 0
            ? "INSERT INTO product_units(product_id,name,barcode,factor,sell_price,is_active) VALUES($p,$name,$barcode,$factor,$price,$active) RETURNING id"
            : "UPDATE product_units SET name=$name,barcode=$barcode,factor=$factor,sell_price=$price,is_active=$active WHERE id=$id AND product_id=$p RETURNING id";
        cmd.AddParam("$p", unit.ProductId); cmd.AddParam("$name", unit.Name.Trim()); cmd.AddParam("$barcode", unit.Barcode.Trim());
        cmd.AddParam("$factor", unit.Factor); cmd.AddParam("$price", unit.SellPrice); cmd.AddParam("$active", unit.IsActive ? 1 : 0); cmd.AddParam("$id", unit.Id);
        var id = cmd.ExecuteScalar() ?? throw new InvalidOperationException("Satuan tidak ditemukan.");
        AuditLog.Write(conn, tx, "product.unit", $"{product.Name} · {unit.Name} isi {unit.Factor} · {unit.SellPrice:N0} · aktif {unit.IsActive}");
        tx.Commit(); unit.Id = Convert.ToInt64(id);
    }
    internal static ProductUnit Map(SqliteDataReader r) => new() {
        Id=r.GetInt64(r.GetOrdinal("id")), ProductId=r.GetInt64(r.GetOrdinal("product_id")),
        Name=r.GetString(r.GetOrdinal("name")), Barcode=r.GetString(r.GetOrdinal("barcode")),
        Factor=r.GetInt64(r.GetOrdinal("factor")), SellPrice=r.GetInt64(r.GetOrdinal("sell_price")), IsActive=r.GetInt64(r.GetOrdinal("is_active"))!=0
    };
    internal static void Validate(SqliteConnection conn, SqliteTransaction tx, Product product, long? unitId, long factor, string name, long? sellPrice = null)
    {
        var unit = unitId.HasValue ? Get(conn, tx, unitId.Value) : null;
        if (unitId.HasValue && (unit is null || !unit.IsActive || unit.ProductId != product.Id || unit.Factor != factor || unit.Name != name ||
                (sellPrice.HasValue && unit.SellPrice != sellPrice)))
            throw new InvalidOperationException($"Satuan/harga {product.Name} berubah atau nonaktif. Pilih ulang barang.");
        if (!unitId.HasValue && (factor != 1 || (sellPrice.HasValue && product.SellPrice != sellPrice)))
            throw new InvalidOperationException($"Satuan/harga dasar {product.Name} tidak sesuai.");
    }
}
