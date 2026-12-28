using System.IO;
using Microsoft.Data.Sqlite;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Services;

/// <summary>
/// Laporan konsolidasi lintas outlet aktif. Outlet dengan database terpisah dibaca
/// read-only dari folder data host; kegagalan satu outlet dilaporkan per baris tanpa
/// membatalkan hasil outlet lain.
/// </summary>
public sealed class OutletReportService
{
    public OutletReportResult GetReport(DateTime from, DateTime to)
    {
        if (to.Date < from.Date) throw new InvalidOperationException("Periode tidak valid.");
        var outlets = new OutletRepository().GetAll(includeInactive: false);
        var rows = new List<OutletReportRow>();
        foreach (var outlet in outlets)
        {
            if (!outlet.HasSeparateDatabase)
            {
                rows.Add(QueryMainOutlet(outlet, from, to));
                continue;
            }
            rows.Add(QuerySeparateOutlet(outlet, from, to));
        }
        return new OutletReportResult { Rows = rows };
    }

    private static OutletReportRow QueryMainOutlet(Outlet outlet, DateTime from, DateTime to)
    {
        try
        {
            using var conn = Db.Open();
            return Aggregate(conn, outlet, from, to, outlet.Id);
        }
        catch (Exception ex)
        {
            AppLog.Warning("outlet", $"Laporan outlet pusat {outlet.Code} gagal: {ex.Message}");
            return ErrorRow(outlet, ex.Message);
        }
    }

    private static OutletReportRow QuerySeparateOutlet(Outlet outlet, DateTime from, DateTime to)
    {
        var path = OutletDatabaseService.ResolveFullPath(outlet.DbPath);
        if (!File.Exists(path))
            return ErrorRow(outlet, "File database outlet tidak ditemukan: " + path);
        try
        {
            using var conn = Db.OpenFile(path, readWrite: false);
            return Aggregate(conn, outlet, from, to, 0);
        }
        catch (Exception ex)
        {
            AppLog.Warning("outlet", $"Laporan outlet {outlet.Code} gagal dibaca: {ex.Message}");
            return ErrorRow(outlet, ex.Message);
        }
    }

    private static OutletReportRow Aggregate(SqliteConnection conn, Outlet outlet,
        DateTime from, DateTime to, long outletId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                (SELECT COUNT(*) FROM sales s
                 WHERE s.status='Completed' AND s.created_at>=$f AND s.created_at<$t
                   AND ($oid=0 OR s.outlet_id=$oid)),
                (SELECT COALESCE(SUM(s.total),0) FROM sales s
                 WHERE s.status='Completed' AND s.created_at>=$f AND s.created_at<$t
                   AND ($oid=0 OR s.outlet_id=$oid)),
                (SELECT COALESCE(SUM(s.total-s.tax_amount-s.cost_total),0) FROM sales s
                 WHERE s.status='Completed' AND s.created_at>=$f AND s.created_at<$t
                   AND ($oid=0 OR s.outlet_id=$oid)),
                (SELECT COALESCE(SUM(CASE WHEN s.payment_method='Tunai' THEN s.total ELSE 0 END),0) FROM sales s
                 WHERE s.status='Completed' AND s.created_at>=$f AND s.created_at<$t
                   AND ($oid=0 OR s.outlet_id=$oid)),
                (SELECT COALESCE(SUM(e.amount),0) FROM operating_expenses e
                 LEFT JOIN expense_cancellations x ON x.expense_id=e.id
                 WHERE x.id IS NULL AND e.created_at>=$f AND e.created_at<$t
                   AND ($oid=0 OR e.outlet_id=$oid)),
                (SELECT COALESCE(SUM(s.opening_cash + COALESCE(
                    (SELECT SUM(m.amount) FROM cash_movements m WHERE m.shift_id=s.id),0)),0)
                 FROM cash_shifts s
                 WHERE s.status='Open' AND ($oid=0 OR s.outlet_id=$oid))
            """;
        cmd.AddParam("$f", Db.Iso(from.Date));
        cmd.AddParam("$t", Db.Iso(to.Date.AddDays(1)));
        cmd.AddParam("$oid", outletId);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return ErrorRow(outlet, "Query laporan tidak menghasilkan data.");
        return new OutletReportRow
        {
            OutletId = outlet.Id, Code = outlet.Code, Name = outlet.Name,
            Transactions = reader.GetInt32(0), NetSales = reader.GetInt64(1), Profit = reader.GetInt64(2),
            CashSales = reader.GetInt64(3), Expenses = reader.GetInt64(4), OpenShiftCash = reader.GetInt64(5)
        };
    }

    private static OutletReportRow ErrorRow(Outlet outlet, string message)
        => new()
        {
            OutletId = outlet.Id, Code = outlet.Code, Name = outlet.Name,
            Error = string.IsNullOrWhiteSpace(message) ? "Tidak dapat dibaca." : message
        };
}
