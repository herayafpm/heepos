using System.Globalization;
using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

/// <summary>Promo otomatis bundle / buy X get Y berbasis isi keranjang pada satuan dasar.</summary>
public sealed class BundlePromoRepository
{
    public List<BundlePromo> GetAll(bool includeInactive = true)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT b.id,b.name,b.buy_product_id,pb.name,b.buy_qty,b.free_product_id,pf.name,b.free_qty,
                   b.discount_percent,b.starts_at,b.ends_at,b.active
            FROM bundle_promos b
            JOIN products pb ON pb.id=b.buy_product_id
            JOIN products pf ON pf.id=b.free_product_id
            """ + (includeInactive ? "" : " WHERE b.active=1") + " ORDER BY b.active DESC, b.id DESC";
        using var reader = cmd.ExecuteReader();
        var list = new List<BundlePromo>();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public void Save(BundlePromo promo)
    {
        OperatorSession.RequireManager();
        if (string.IsNullOrWhiteSpace(promo.Name)) throw new InvalidOperationException("Nama promo wajib diisi.");
        if (promo.BuyQty < 1 || promo.FreeQty < 1) throw new InvalidOperationException("Jumlah beli dan gratis harus lebih dari nol.");
        if (promo.DiscountPercent is < 1 or > 100) throw new InvalidOperationException("Diskon promo harus 1-100%.");
        if (promo.EndsAt.Date < promo.StartsAt.Date) throw new InvalidOperationException("Tanggal berakhir harus setelah tanggal mulai.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT (SELECT COUNT(*) FROM products WHERE id=$a) + (SELECT COUNT(*) FROM products WHERE id=$b)";
            check.AddParam("$a", promo.BuyProductId); check.AddParam("$b", promo.FreeProductId);
            if (Convert.ToInt64(check.ExecuteScalar()) != 2) throw new InvalidOperationException("Produk promo tidak ditemukan.");
        }
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        if (promo.Id == 0)
            cmd.CommandText = """
                INSERT INTO bundle_promos(name,buy_product_id,buy_qty,free_product_id,free_qty,discount_percent,starts_at,ends_at,active,created_at,updated_at)
                VALUES($n,$bp,$bq,$fp,$fq,$d,$s,$e,$a,$now,$now)
                """;
        else
            cmd.CommandText = """
                UPDATE bundle_promos SET name=$n,buy_product_id=$bp,buy_qty=$bq,free_product_id=$fp,free_qty=$fq,
                    discount_percent=$d,starts_at=$s,ends_at=$e,active=$a,updated_at=$now WHERE id=$id
                """;
        cmd.AddParam("$n", promo.Name.Trim()); cmd.AddParam("$bp", promo.BuyProductId); cmd.AddParam("$bq", promo.BuyQty);
        cmd.AddParam("$fp", promo.FreeProductId); cmd.AddParam("$fq", promo.FreeQty);
        cmd.AddParam("$d", promo.DiscountPercent);
        cmd.AddParam("$s", promo.StartsAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.AddParam("$e", promo.EndsAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.AddParam("$a", promo.Active ? 1 : 0); cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.AddParam("$id", promo.Id);
        try
        {
            if (cmd.ExecuteNonQuery() == 0 && promo.Id != 0) throw new InvalidOperationException("Promo tidak ditemukan.");
        }
        catch (SqliteException ex) { throw new InvalidOperationException("Promo gagal disimpan: " + ex.Message); }
        AuditLog.Write(conn, tx, "bundle.save", $"{promo.Name.Trim()} beli {promo.BuyQty} gratis {promo.FreeQty}");
        tx.Commit();
    }

    public void Delete(long id)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM bundle_promos WHERE id=$id";
        cmd.AddParam("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Promo tidak ditemukan.");
        AuditLog.Write(conn, tx, "bundle.delete", "#" + id);
        tx.Commit();
    }

    public PromoCalculation CalculateForCart(IReadOnlyList<PromoLine> lines, DateTime? date = null)
    {
        using var conn = Db.Open();
        return Calculate(conn, null, lines, date ?? DateTime.Today);
    }

    internal static PromoCalculation Calculate(SqliteConnection conn, SqliteTransaction? tx,
        IReadOnlyList<PromoLine> lines, DateTime date)
    {
        if (lines.Count == 0) return new PromoCalculation(0, "");
        var qtyByProduct = new Dictionary<long, long>();
        var priceByProduct = new Dictionary<long, long>();
        foreach (var line in lines)
        {
            if (line.Qty <= 0) continue;
            qtyByProduct[line.ProductId] = qtyByProduct.GetValueOrDefault(line.ProductId) + line.Qty;
            if (!priceByProduct.TryGetValue(line.ProductId, out var existing) || line.UnitPrice < existing)
                priceByProduct[line.ProductId] = line.UnitPrice;
        }
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT id,name,buy_product_id,buy_qty,free_product_id,free_qty,discount_percent
            FROM bundle_promos WHERE active=1 AND starts_at<=$d AND ends_at>=$d ORDER BY id
            """;
        cmd.AddParam("$d", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var labels = new List<string>();
        long totalDiscount = 0;
        var balances = new Dictionary<long, long>(qtyByProduct);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var name = reader.GetString(1);
            var buyProduct = reader.GetInt64(2); var buyQty = reader.GetInt64(3);
            var freeProduct = reader.GetInt64(4); var freeQty = reader.GetInt64(5);
            var percent = reader.GetInt32(6);
            long times;
            if (buyProduct == freeProduct)
            {
                var have = balances.GetValueOrDefault(buyProduct);
                times = have / (buyQty + freeQty);
                if (times <= 0) continue;
                balances[buyProduct] = have - times * (buyQty + freeQty);
            }
            else
            {
                var haveBuy = balances.GetValueOrDefault(buyProduct);
                var haveFree = balances.GetValueOrDefault(freeProduct);
                times = Math.Min(haveBuy / buyQty, haveFree / freeQty);
                if (times <= 0) continue;
                balances[buyProduct] = haveBuy - times * buyQty;
                balances[freeProduct] = haveFree - times * freeQty;
            }
            if (!priceByProduct.TryGetValue(freeProduct, out var unitPrice)) continue;
            var pieces = times * freeQty;
            var discount = Money.Round((decimal)unitPrice * pieces * percent / 100m);
            if (discount <= 0) continue;
            totalDiscount = checked(totalDiscount + discount);
            labels.Add($"{name} x{times}");
        }
        return new PromoCalculation(totalDiscount, string.Join("; ", labels));
    }

    private static BundlePromo Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), Name = r.GetString(1), BuyProductId = r.GetInt64(2), BuyProductName = r.GetString(3),
        BuyQty = r.GetInt64(4), FreeProductId = r.GetInt64(5), FreeProductName = r.GetString(6),
        FreeQty = r.GetInt64(7), DiscountPercent = r.GetInt32(8),
        StartsAt = Db.ParseDate(r.GetString(9)), EndsAt = Db.ParseDate(r.GetString(10)),
        Active = r.GetInt64(11) != 0
    };
}
