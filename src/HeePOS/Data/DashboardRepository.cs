using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

/// <summary>Membaca angka ringkas untuk Beranda dalam satu transaksi baca (hanya pemilik).</summary>
public sealed class DashboardRepository
{
    public const int ExpiryWarningDays = 30;
    private const int AlertLimit = 5;

    public DashboardSnapshot GetSnapshot(DateTime? now = null)
    {
        OperatorSession.RequireManager();
        var today = (now ?? DateTime.Now).Date;
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction(deferred: true);

        var todaySummary = ReportRepository.ReadSummary(conn, tx, today, today);
        var yesterday = ReportRepository.ReadSummary(conn, tx, today.AddDays(-1), today.AddDays(-1));
        var days = ReportRepository.ReadDaily(conn, tx, today.AddDays(-6), today);

        int low, outOfStock, soon, expired;
        long? openShiftCash = null;
        var alerts = new List<DashboardAlert>();
        using (var q = conn.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = "SELECT COUNT(*), COALESCE(SUM(CASE WHEN stock<=0 THEN 1 ELSE 0 END),0) FROM products WHERE is_active=1 AND is_stockless=0 AND stock<=min_stock";
            using var r = q.ExecuteReader(); r.Read();
            low = r.GetInt32(0); outOfStock = r.GetInt32(1);
        }
        using (var q = conn.CreateCommand())
        {
            q.Transaction = tx;
            q.AddParam("$today", Db.Iso(today));
            q.AddParam("$soon", Db.Iso(today.AddDays(ExpiryWarningDays)));
            q.CommandText = """
                SELECT COALESCE(SUM(CASE WHEN b.expiry_date < $today THEN 1 ELSE 0 END),0),
                       COALESCE(SUM(CASE WHEN b.expiry_date >= $today AND b.expiry_date <= $soon THEN 1 ELSE 0 END),0)
                FROM product_batches b JOIN products p ON p.id=b.product_id
                WHERE b.qty_remaining>0 AND b.expiry_date IS NOT NULL AND p.is_active=1
                """;
            using var r = q.ExecuteReader(); r.Read();
            expired = r.GetInt32(0); soon = r.GetInt32(1);
        }
        using (var q = conn.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = "SELECT name, stock, unit FROM products WHERE is_active=1 AND is_stockless=0 AND stock<=min_stock ORDER BY stock, name LIMIT $n";
            q.AddParam("$n", AlertLimit);
            using var r = q.ExecuteReader();
            while (r.Read())
                alerts.Add(new DashboardAlert("Stok menipis: " + r.GetString(0), $"Sisa {r.GetInt64(1):N0} {r.GetString(2)}"));
        }
        using (var q = conn.CreateCommand())
        {
            q.Transaction = tx;
            q.AddParam("$soon", Db.Iso(today.AddDays(ExpiryWarningDays)));
            q.AddParam("$n", AlertLimit);
            q.CommandText = """
                SELECT p.name, b.qty_remaining, p.unit, b.expiry_date FROM product_batches b JOIN products p ON p.id=b.product_id
                WHERE b.qty_remaining>0 AND b.expiry_date IS NOT NULL AND b.expiry_date <= $soon AND p.is_active=1
                ORDER BY b.expiry_date, p.name LIMIT $n
                """;
            using var r = q.ExecuteReader();
            while (r.Read())
            {
                var date = Db.ParseDate(r.GetString(3)).Date;
                var label = date < today ? "Kedaluwarsa" : "Segera kedaluwarsa";
                alerts.Add(new DashboardAlert($"{label}: {r.GetString(0)}", $"{r.GetInt64(1):N0} {r.GetString(2)} · {date:dd/MM/yyyy}"));
            }
        }
        using (var q = conn.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = "SELECT id FROM cash_shifts WHERE status='Open' AND origin_device_id='' ORDER BY id DESC LIMIT 1";
            if (q.ExecuteScalar() is { } id)
            {
                var shift = Convert.ToInt64(id);
                q.CommandText = """
                    SELECT (SELECT opening_cash FROM cash_shifts WHERE id=$id) +
                           COALESCE((SELECT SUM(amount) FROM cash_movements WHERE shift_id=$id),0)
                    """;
                q.AddParam("$id", shift);
                openShiftCash = Convert.ToInt64(q.ExecuteScalar());
            }
        }

        long debt = 0, overdue = 0; var overdueCount = 0;
        foreach (var invoice in SupplierFinanceRepository.ReadOpenInvoices(conn, tx))
        {
            debt = checked(debt + invoice.Balance);
            if (invoice.Balance > 0 && invoice.DueDate.Date < today)
            {
                overdue = checked(overdue + invoice.Balance); overdueCount++;
            }
        }
        var debtors = MemberCreditRepository.ReadDebtors(conn, tx).Where(d => d.Balance > 0).ToList();
        var asOf = now ?? DateTime.Now;
        foreach (var d in debtors.Where(d => d.LastActivity is { } last && last < asOf.AddDays(-30)).OrderByDescending(d => d.Balance).Take(5))
            alerts.Add(new DashboardAlert("Kasbon lama: " + d.Name, $"Utang {Money.Format(d.Balance)} · tanpa aktivitas sejak {d.LastActivity:dd/MM/yyyy}"));
        tx.Commit();

        return new DashboardSnapshot
        {
            GeneratedAt = now ?? DateTime.Now, Today = todaySummary, Yesterday = yesterday, Last7Days = days,
            LowStockCount = low, OutOfStockCount = outOfStock, ExpiringSoonCount = soon, ExpiredCount = expired,
            OpenShiftExpectedCash = openShiftCash, SupplierDebt = debt, SupplierOverdue = overdue,
            OverdueInvoiceCount = overdueCount, CustomerCredit = debtors.Sum(d => d.Balance), DebtorCount = debtors.Count, Alerts = alerts
        };
    }
}
