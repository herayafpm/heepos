using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed class ReportRepository
{
    public ReportSnapshot LoadSnapshot(DateTime from, DateTime to, CancellationToken cancellationToken = default,
        IProgress<OperationProgress>? progress = null)
    {
        OperatorSession.RequireManager();
        return LoadSnapshotCore(from, to, cancellationToken, progress);
    }

    internal ReportSnapshot LoadSnapshotCore(DateTime from, DateTime to, CancellationToken cancellationToken = default,
        IProgress<OperationProgress>? progress = null)
    {
        from = from.Date; to = to.Date;
        if (to < from) throw new InvalidOperationException("Tanggal akhir laporan tidak boleh sebelum tanggal awal.");
        cancellationToken.ThrowIfCancellationRequested();
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction(deferred: true);
        void Step(string message, int percent)
        {
            progress?.Report(new OperationProgress(message, percent));
            cancellationToken.ThrowIfCancellationRequested();
        }
        Step("Menghitung ringkasan...", 0);
        var summary = ReadSummary(conn, tx, from, to);
        Step("Menghitung rincian harian...", 25);
        var daily = ReadDaily(conn, tx, from, to);
        Step("Menghitung produk terlaris...", 50);
        var top = ReadTopProducts(conn, tx, from, to, 10);
        Step("Menghitung metode pembayaran...", 75);
        var payments = ReadPayments(conn, tx, from, to);
        Step("Laporan selesai.", 100);
        tx.Commit();
        return new ReportSnapshot(from, to, summary, daily, top, payments);
    }

    // Sales are recognized on their date; refunds on their own date. Tax reversal
    // uses cumulative refunds so partial returns preserve rounding exactly.
    private const string Events = """
        WITH returns_running AS (
            SELECT r.*, SUM(refund_amount) OVER (PARTITION BY sale_id ORDER BY id) AS cumulative
            FROM sale_returns r
        ), events AS (
            SELECT created_at, 1 AS transactions, subtotal + item_discount_total AS gross,
                item_discount_total + transaction_discount + member_discount + tier_discount + promo_discount + voucher_discount + rounding AS discounts,
                tax_amount AS tax, total, cost_total AS cost, 0 AS returns, 0 AS refund
            FROM sales WHERE status = 'Completed'
            UNION ALL
            SELECT r.created_at, 0, 0, 0,
                -CASE WHEN s.total > 0 THEN
                    (s.tax_amount * MIN(s.total,r.cumulative) / s.total) -
                    (s.tax_amount * MIN(s.total,r.cumulative-r.refund_amount) / s.total)
                    ELSE 0 END,
                -r.refund_amount,
                -CASE WHEN r.restocked = 1 THEN COALESCE((SELECT SUM(si.unit_cost * ri.qty)
                    FROM sale_return_items ri JOIN sale_items si ON si.id = ri.sale_item_id
                    WHERE ri.return_id = r.id),0) ELSE 0 END,
                1, r.refund_amount
            FROM returns_running r JOIN sales s ON s.id = r.sale_id
            WHERE s.status = 'Completed'
        )
        """;

    public ReportSummary GetSummary(DateTime from, DateTime to)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        return ReadSummary(conn, null, from, to);
    }

    internal static ReportSummary ReadSummary(SqliteConnection conn, SqliteTransaction? tx, DateTime from, DateTime to)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = Events + """
            SELECT COALESCE(SUM(transactions),0), COALESCE(SUM(gross),0), COALESCE(SUM(discounts),0),
                COALESCE(SUM(tax),0), COALESCE(SUM(total),0), COALESCE(SUM(cost),0),
                COALESCE(SUM(returns),0), COALESCE(SUM(refund),0)
            FROM events WHERE created_at >= $from AND created_at < $to
            """;
        cmd.AddParam("$from", Db.Iso(from.Date));
        cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1)));
        using var r = cmd.ExecuteReader();
        r.Read();
        var summary = new ReportSummary { Transactions = r.GetInt32(0), GrossSales = r.GetInt64(1),
            Discounts = r.GetInt64(2), Tax = r.GetInt64(3), NetSales = r.GetInt64(4),
            Cost = r.GetInt64(5), Returns = r.GetInt64(6), Refunds = r.GetInt64(7) };
        summary.Profit = summary.NetSales - summary.Tax - summary.Cost;
        return summary;
    }

    public List<DailyPoint> GetDaily(DateTime from, DateTime to)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        return ReadDaily(conn, null, from, to);
    }

    internal static List<DailyPoint> ReadDaily(SqliteConnection conn, SqliteTransaction? tx, DateTime from, DateTime to)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = Events + """
            SELECT substr(created_at,1,10) AS day, SUM(transactions), SUM(total), SUM(total-tax-cost)
            FROM events WHERE created_at >= $from AND created_at < $to GROUP BY day ORDER BY day
            """;
        cmd.AddParam("$from", Db.Iso(from.Date));
        cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1)));
        using var r = cmd.ExecuteReader();
        var list = new List<DailyPoint>();
        while (r.Read()) list.Add(new DailyPoint { Date = Db.ParseDate(r.GetString(0)),
            Transactions = r.GetInt32(1), Total = r.GetInt64(2), Profit = r.GetInt64(3) });
        return list;
    }

    public List<TopProduct> GetTopProducts(DateTime from, DateTime to, int limit = 10)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        return ReadTopProducts(conn, null, from, to, limit);
    }

    private static List<TopProduct> ReadTopProducts(SqliteConnection conn, SqliteTransaction? tx, DateTime from, DateTime to, int limit)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            WITH lines AS (
                SELECT si.*, s.total, s.created_at,
                    SUM(si.line_total) OVER (PARTITION BY si.sale_id ORDER BY si.id) AS cumulative,
                    SUM(si.line_total) OVER (PARTITION BY si.sale_id) AS weight
                FROM sale_items si JOIN sales s ON s.id=si.sale_id WHERE s.status='Completed'
            ), changes AS (
                SELECT product_id, name, qty * unit_factor AS qty,
                    CASE WHEN weight > 0 THEN total*cumulative/weight - total*(cumulative-line_total)/weight ELSE 0 END AS revenue,
                    created_at FROM lines
                UNION ALL
                SELECT si.product_id, ri.name, -ri.qty * si.unit_factor, -ri.amount, r.created_at
                FROM sale_return_items ri JOIN sale_returns r ON r.id=ri.return_id
                JOIN sale_items si ON si.id=ri.sale_item_id JOIN sales s ON s.id=r.sale_id
                WHERE s.status='Completed'
            )
            SELECT MAX(name), SUM(qty), SUM(revenue) FROM changes
            WHERE created_at >= $from AND created_at < $to
            GROUP BY product_id ORDER BY SUM(qty) DESC, product_id LIMIT $limit
            """;
        cmd.AddParam("$from", Db.Iso(from.Date));
        cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1)));
        cmd.AddParam("$limit", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<TopProduct>();
        while (r.Read()) list.Add(new TopProduct { Name = r.GetString(0), Qty = r.GetInt64(1), Revenue = r.GetInt64(2) });
        return list;
    }

    public List<PaymentBreakdown> GetPayments(DateTime from, DateTime to)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        return ReadPayments(conn, null, from, to);
    }

    private static List<PaymentBreakdown> ReadPayments(SqliteConnection conn, SqliteTransaction? tx, DateTime from, DateTime to)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            WITH net AS (
                SELECT sp.sale_id, sp.method,
                    MAX(0,SUM(sp.amount) - CASE WHEN sp.method='Tunai' THEN s.change_amount ELSE 0 END) AS amount,
                    s.created_at
                FROM sale_payments sp JOIN sales s ON s.id=sp.sale_id WHERE s.status='Completed'
                GROUP BY sp.sale_id, sp.method
            ), allocations AS (
                SELECT *, SUM(amount) OVER (PARTITION BY sale_id ORDER BY
                    CASE method WHEN 'Tunai' THEN 0 WHEN 'QRIS' THEN 1 ELSE 2 END, method) - amount AS preceding
                FROM net
            ), refunds AS (
                SELECT *, SUM(refund_amount) OVER (PARTITION BY sale_id ORDER BY id) AS cumulative
                FROM sale_returns
            ), changes AS (
                SELECT sale_id, method, amount, created_at FROM net
                UNION ALL
                SELECT a.sale_id, a.method,
                    -(MIN(a.amount,MAX(0,r.cumulative-a.preceding)) -
                      MIN(a.amount,MAX(0,r.cumulative-r.refund_amount-a.preceding))), r.created_at
                FROM allocations a JOIN refunds r ON r.sale_id=a.sale_id
            )
            SELECT method, COUNT(DISTINCT sale_id), SUM(amount) FROM changes
            WHERE created_at >= $from AND created_at < $to AND amount <> 0
            GROUP BY method ORDER BY SUM(amount) DESC
            """;
        cmd.AddParam("$from", Db.Iso(from.Date));
        cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1)));
        using var r = cmd.ExecuteReader();
        var list = new List<PaymentBreakdown>();
        while (r.Read()) list.Add(new PaymentBreakdown { Method = r.GetString(0), Transactions = r.GetInt32(1), Total = r.GetInt64(2) });
        return list;
    }
}
