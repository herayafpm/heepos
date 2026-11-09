using HeePOS.Models;

namespace HeePOS.Data;

public sealed class ReportRepository
{
    public ReportSummary GetSummary(DateTime from, DateTime to)
    {
        using var conn = Db.Open();
        var summary = new ReportSummary();

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT COUNT(*), COALESCE(SUM(subtotal),0), COALESCE(SUM(item_discount_total + transaction_discount + member_discount),0),
                       COALESCE(SUM(tax_amount),0), COALESCE(SUM(total),0), COALESCE(SUM(cost_total),0)
                FROM sales
                WHERE status = 'Completed' AND created_at >= $from AND created_at <= $to
                """;
            cmd.AddParam("$from", Db.Iso(from.Date));
            cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1).AddSeconds(-1)));
            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                summary.Transactions = reader.GetInt32(0);
                summary.GrossSales = reader.GetInt64(1);
                summary.Discounts = reader.GetInt64(2);
                summary.Tax = reader.GetInt64(3);
                summary.NetSales = reader.GetInt64(4);
                summary.Cost = reader.GetInt64(5);
            }
        }

        summary.Profit = summary.NetSales - summary.Tax - summary.Cost;

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT COUNT(*), COALESCE(SUM(refund_amount),0) FROM sale_returns
                WHERE created_at >= $from AND created_at <= $to
                """;
            cmd.AddParam("$from", Db.Iso(from.Date));
            cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1).AddSeconds(-1)));
            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                summary.Returns = reader.GetInt32(0);
                summary.Refunds = reader.GetInt64(1);
            }
        }

        return summary;
    }

    public List<DailyPoint> GetDaily(DateTime from, DateTime to)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT substr(created_at,1,10) AS day, COUNT(*), COALESCE(SUM(total),0),
                   COALESCE(SUM(total - tax_amount - cost_total),0)
            FROM sales
            WHERE status = 'Completed' AND created_at >= $from AND created_at <= $to
            GROUP BY day ORDER BY day
            """;
        cmd.AddParam("$from", Db.Iso(from.Date));
        cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1).AddSeconds(-1)));
        using var reader = cmd.ExecuteReader();
        var list = new List<DailyPoint>();
        while (reader.Read())
        {
            list.Add(new DailyPoint
            {
                Date = DateTime.Parse(reader.GetString(0)),
                Transactions = reader.GetInt32(1),
                Total = reader.GetInt64(2),
                Profit = reader.GetInt64(3)
            });
        }
        return list;
    }

    public List<TopProduct> GetTopProducts(DateTime from, DateTime to, int limit = 10)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT si.name, SUM(si.qty), SUM(si.line_total)
            FROM sale_items si JOIN sales s ON s.id = si.sale_id
            WHERE s.status = 'Completed' AND s.created_at >= $from AND s.created_at <= $to
            GROUP BY si.name ORDER BY SUM(si.qty) DESC LIMIT $limit
            """;
        cmd.AddParam("$from", Db.Iso(from.Date));
        cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1).AddSeconds(-1)));
        cmd.AddParam("$limit", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<TopProduct>();
        while (reader.Read())
        {
            list.Add(new TopProduct
            {
                Name = reader.GetString(0),
                Qty = reader.GetInt64(1),
                Revenue = reader.GetInt64(2)
            });
        }
        return list;
    }

    public List<PaymentBreakdown> GetPayments(DateTime from, DateTime to)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT sp.method, COUNT(DISTINCT s.id), COALESCE(SUM(sp.amount),0)
            FROM sale_payments sp
            JOIN sales s ON s.id = sp.sale_id
            WHERE s.status = 'Completed' AND s.created_at >= $from AND s.created_at <= $to
            GROUP BY sp.method ORDER BY SUM(sp.amount) DESC
            """;
        cmd.AddParam("$from", Db.Iso(from.Date));
        cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1).AddSeconds(-1)));
        using var reader = cmd.ExecuteReader();
        var list = new List<PaymentBreakdown>();
        while (reader.Read())
        {
            list.Add(new PaymentBreakdown
            {
                Method = reader.GetString(0),
                Transactions = reader.GetInt32(1),
                Total = reader.GetInt64(2)
            });
        }
        return list;
    }
}
