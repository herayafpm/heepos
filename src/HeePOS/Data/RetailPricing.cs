using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

public sealed record PriceRule(long Id,long ProductId,long? UnitId,string Title,long MinQty,long Price,bool MemberOnly,DateTime Starts,DateTime Ends,bool Active)
{
    public string Label => $"{Title} · ≥{MinQty} · {Money.Format(Price)} · {Starts:dd/MM/yyyy}–{Ends:dd/MM/yyyy}{(MemberOnly?" · member":"")}{(Active?"":" · nonaktif")}";
}
public static class RetailPricing
{
    public static long Price(long product,long? unit,long qty,bool member,long regular)
    { using var c=Db.Open(); return Price(c,null,product,unit,qty,member,regular,DateTime.Today); }
    internal static long Price(SqliteConnection c,SqliteTransaction? tx,long product,long? unit,long qty,bool member,long regular,DateTime date)
    {
        using var q=c.CreateCommand(); q.Transaction=tx;
        q.CommandText="SELECT MIN(price) FROM price_rules WHERE product_id=$p AND unit_id IS $u AND active=1 AND min_qty<=$q AND (member_only=0 OR $m=1) AND starts<=$d AND ends>=$d";
        q.AddParam("$p",product);q.AddParam("$u",unit);q.AddParam("$q",qty);q.AddParam("$m",member?1:0);q.AddParam("$d",date.ToString("yyyy-MM-dd"));
        var result=q.ExecuteScalar(); return result is null or DBNull?regular:Math.Min(regular,Convert.ToInt64(result));
    }
    public static List<PriceRule> Rules(long product)
    {
        using var c=Db.Open();using var q=c.CreateCommand();q.CommandText="SELECT id,product_id,unit_id,title,min_qty,price,member_only,starts,ends,active FROM price_rules WHERE product_id=$p ORDER BY id DESC";q.AddParam("$p",product);
        using var r=q.ExecuteReader();var rows=new List<PriceRule>();while(r.Read()) rows.Add(new(r.GetInt64(0),r.GetInt64(1),r.IsDBNull(2)?null:r.GetInt64(2),r.GetString(3),r.GetInt64(4),r.GetInt64(5),r.GetInt64(6)!=0,DateTime.Parse(r.GetString(7)),DateTime.Parse(r.GetString(8)),r.GetInt64(9)!=0));return rows;
    }
    public static void Save(PriceRule rule)
    {
        OperatorSession.RequireManager(); if(string.IsNullOrWhiteSpace(rule.Title)||rule.MinQty<1||rule.Price<1||rule.Ends.Date<rule.Starts.Date) throw new InvalidOperationException("Isi judul, jumlah/harga positif dan periode yang valid.");
        using var c=Db.Open();using var tx=c.BeginTransaction();
        if(rule.UnitId.HasValue && ProductUnitRepository.Get(c,tx,rule.UnitId.Value)?.ProductId!=rule.ProductId) throw new InvalidOperationException("Satuan tidak sesuai produk.");
        using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText=rule.Id==0?"INSERT INTO price_rules(product_id,unit_id,title,min_qty,price,member_only,starts,ends,active) VALUES($p,$u,$t,$q,$price,$m,$s,$e,$a)":"UPDATE price_rules SET title=$t,min_qty=$q,price=$price,member_only=$m,starts=$s,ends=$e,active=$a WHERE id=$id AND product_id=$p AND unit_id IS $u";
        q.AddParam("$p",rule.ProductId);q.AddParam("$u",rule.UnitId);q.AddParam("$t",rule.Title.Trim());q.AddParam("$q",rule.MinQty);q.AddParam("$price",rule.Price);q.AddParam("$m",rule.MemberOnly?1:0);q.AddParam("$s",rule.Starts.ToString("yyyy-MM-dd"));q.AddParam("$e",rule.Ends.ToString("yyyy-MM-dd"));q.AddParam("$a",rule.Active?1:0);q.AddParam("$id",rule.Id);q.ExecuteNonQuery();AuditLog.Write(c,tx,"price.rule",rule.Label);tx.Commit();
    }
}
