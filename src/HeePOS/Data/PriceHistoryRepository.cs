using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed class PriceHistoryRepository
{
    public List<ProductPriceHistory> GetPage(long productId, int offset = 0, int limit = 100)
    {
        OperatorSession.RequireManager();
        if (offset < 0 || limit is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(limit));
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM product_price_history WHERE product_id=$id ORDER BY id DESC LIMIT $limit OFFSET $offset";
        cmd.AddParam("$id", productId); cmd.AddParam("$limit", limit); cmd.AddParam("$offset", offset);
        using var r = cmd.ExecuteReader();
        var rows = new List<ProductPriceHistory>();
        while (r.Read()) rows.Add(new(r.GetInt64(0), Db.ParseDate(r.GetString(7)),
            r.IsDBNull(2) ? null : r.GetInt64(2), r.GetInt64(3),
            r.IsDBNull(4) ? null : r.GetInt64(4), r.GetInt64(5), r.GetString(6)));
        return rows;
    }
}
