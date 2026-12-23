using System.Text.Json;
using Microsoft.Data.Sqlite;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Services;

/// <summary>
/// Hitung uang fisik per pecahan, tutup kas buta (expected tidak ditampilkan sebelum
/// nominal dihitung), dan serah terima shift antar operator.
/// </summary>
public sealed class CashCountService
{
    public List<CashDenomination> GetDenominations()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,value,kind,label,sort_order,active FROM cash_denominations WHERE active=1 ORDER BY sort_order, value DESC";
        using var reader = cmd.ExecuteReader();
        var list = new List<CashDenomination>();
        while (reader.Read())
        {
            list.Add(new CashDenomination
            {
                Id = reader.GetInt64(0), Value = reader.GetInt64(1), Kind = reader.GetString(2),
                Label = reader.GetString(3), SortOrder = reader.GetInt32(4), Active = reader.GetInt64(5) != 0
            });
        }
        return list;
    }

    public static long Calculate(IReadOnlyDictionary<long, long> counts)
    {
        decimal total = 0;
        foreach (var (value, qty) in counts)
        {
            if (value <= 0 || qty < 0) throw new InvalidOperationException("Jumlah pecahan tidak valid.");
            total += (decimal)value * qty;
            if (total > long.MaxValue) throw new OverflowException("Total pecahan kas terlalu besar.");
        }
        return (long)total;
    }

    public CashCount SaveCount(long shiftId, string kind, IReadOnlyDictionary<long, long> counts,
        bool blind = false, long? expectedOverride = null)
    {
        var total = Calculate(counts);
        var normalized = counts.Where(p => p.Value > 0).ToDictionary(p => p.Key, p => p.Value);
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        var expected = expectedOverride ?? ExpectedCash(conn, tx, shiftId);
        var id = InsertCount(conn, tx, shiftId, kind, normalized, total, expected, blind);
        tx.Commit();
        return new CashCount
        {
            Id = id, ShiftId = shiftId, Kind = kind, Denominations = normalized, Total = total,
            Expected = expected, Difference = total - expected, Blind = blind,
            CountedBy = OperatorSession.Current?.Name ?? "Pemilik lokal", CreatedAt = DateTime.Now
        };
    }

    /// <summary>Menutup shift dengan hitungan fisik buta; expected dan selisih baru dihitung setelah nominal dikirim.</summary>
    public CashShift CloseBlind(long shiftId, IReadOnlyDictionary<long, long> counts, string note)
    {
        var total = Calculate(counts);
        if (total < 0) throw new InvalidOperationException("Kas fisik tidak boleh negatif.");
        var normalized = counts.Where(p => p.Value > 0).ToDictionary(p => p.Key, p => p.Value);
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        CashDrawerRepository.EnsureOpenShift(conn, tx, shiftId);
        var expected = ExpectedCash(conn, tx, shiftId);
        var operatorName = OperatorSession.Current?.Name ?? "Pemilik lokal";
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE cash_shifts SET status='Closed', closed_at=$now, closing_cash=$closing,
                    expected_cash=$expected, difference=$difference, note=$note, closed_by=$by, sync_uuid=CASE WHEN sync_uuid='' THEN $uuid ELSE sync_uuid END
                WHERE id=$id AND status='Open'
                """;
            cmd.AddParam("$now", Db.Iso(DateTime.Now));
            cmd.AddParam("$closing", total);
            cmd.AddParam("$expected", expected);
            cmd.AddParam("$difference", total - expected);
            cmd.AddParam("$note", (note ?? "").Trim());
            cmd.AddParam("$by", operatorName);
            cmd.AddParam("$uuid", SyncIds.NewUuid());
            cmd.AddParam("$id", shiftId);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Shift sudah ditutup.");
        }
        InsertCount(conn, tx, shiftId, "close", normalized, total, expected, blind: true);
        AuditLog.Write(conn, tx, "cash.close.blind", $"Kas fisik {total:N0}, selisih {total - expected:N0}");
        tx.Commit();
        return new CashDrawerRepository().GetShift(shiftId)!;
    }

    /// <summary>Serah terima drawer: tutup shift lama dengan kas fisik terhitung lalu buka shift baru untuk operator penerima.</summary>
    public CashShift Handover(long shiftId, string toOperator, IReadOnlyDictionary<long, long> counts, string note)
    {
        if (string.IsNullOrWhiteSpace(toOperator)) throw new InvalidOperationException("Nama operator penerima wajib diisi.");
        var total = Calculate(counts);
        var normalized = counts.Where(p => p.Value > 0).ToDictionary(p => p.Key, p => p.Value);
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        CashDrawerRepository.EnsureOpenShift(conn, tx, shiftId);
        var expected = ExpectedCash(conn, tx, shiftId);
        string shiftOpenedBy;
        using (var read = conn.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = "SELECT opened_by FROM cash_shifts WHERE id=$id";
            read.AddParam("$id", shiftId);
            shiftOpenedBy = read.ExecuteScalar() as string ?? "Pemilik lokal";
        }
        var fromOperator = OperatorSession.Current?.Name ?? shiftOpenedBy;
        var now = Db.Iso(DateTime.Now);
        using (var close = conn.CreateCommand())
        {
            close.Transaction = tx;
            close.CommandText = """
                UPDATE cash_shifts SET status='Closed', closed_at=$now, closing_cash=$closing,
                    expected_cash=$expected, difference=$difference, note=$note, closed_by=$by,
                    handover_from=$from, handover_to=$to, handover_at=$now, handover_note=$note
                WHERE id=$id AND status='Open'
                """;
            close.AddParam("$now", now); close.AddParam("$closing", total); close.AddParam("$expected", expected);
            close.AddParam("$difference", total - expected);
            close.AddParam("$note", "Serah terima: " + (note ?? "").Trim());
            close.AddParam("$by", fromOperator); close.AddParam("$from", fromOperator); close.AddParam("$to", toOperator.Trim());
            close.AddParam("$id", shiftId);
            if (close.ExecuteNonQuery() != 1) throw new InvalidOperationException("Shift sudah ditutup.");
        }
        InsertCount(conn, tx, shiftId, "handover", normalized, total, expected, blind: true);
        var newUuid = SyncIds.NewUuid();
        using (var open = conn.CreateCommand())
        {
            open.Transaction = tx;
            open.CommandText = """
                INSERT INTO cash_shifts(opened_at, opened_by, opening_cash, status, note, sync_uuid, outlet_id)
                VALUES($now, $by, $cash, 'Open', $note, $uuid, $outlet)
                """;
            open.AddParam("$now", now); open.AddParam("$by", toOperator.Trim()); open.AddParam("$cash", total);
            open.AddParam("$note", $"Serah terima dari {fromOperator}" + (string.IsNullOrWhiteSpace(note) ? "" : ": " + note.Trim()));
            open.AddParam("$uuid", newUuid);
            long shiftOutlet;
            using (var readOutlet = conn.CreateCommand())
            {
                readOutlet.Transaction = tx;
                readOutlet.CommandText = "SELECT COALESCE(outlet_id,(SELECT id FROM outlets WHERE is_default=1)) FROM cash_shifts WHERE id=$id";
                readOutlet.AddParam("$id", shiftId);
                shiftOutlet = Convert.ToInt64(readOutlet.ExecuteScalar() ?? 1L);
            }
            open.AddParam("$outlet", shiftOutlet);
            open.ExecuteNonQuery();
        }
        long newId;
        using (var id = conn.CreateCommand())
        {
            id.Transaction = tx; id.CommandText = "SELECT last_insert_rowid()";
            newId = Convert.ToInt64(id.ExecuteScalar());
        }
        AuditLog.Write(conn, tx, "cash.handover", $"Shift #{shiftId} → {toOperator}, kas {total:N0}, selisih {total - expected:N0}");
        tx.Commit();
        return new CashDrawerRepository().GetShift(newId)!;
    }

    public List<CashCount> GetCounts(long shiftId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id,shift_id,kind,denominations_json,total,expected,difference,blind,counted_by,created_at
            FROM cash_counts WHERE shift_id=$s ORDER BY id DESC
            """;
        cmd.AddParam("$s", shiftId);
        using var reader = cmd.ExecuteReader();
        var list = new List<CashCount>();
        while (reader.Read())
        {
            Dictionary<long, long> denominations;
            try
            {
                denominations = JsonSerializer.Deserialize<Dictionary<long, long>>(reader.GetString(3)) ?? new();
            }
            catch { denominations = new(); }
            list.Add(new CashCount
            {
                Id = reader.GetInt64(0), ShiftId = reader.GetInt64(1), Kind = reader.GetString(2),
                Denominations = denominations, Total = reader.GetInt64(4),
                Expected = reader.IsDBNull(5) ? null : reader.GetInt64(5),
                Difference = reader.IsDBNull(6) ? null : reader.GetInt64(6),
                Blind = reader.GetInt64(7) != 0, CountedBy = reader.GetString(8),
                CreatedAt = Db.ParseDate(reader.GetString(9))
            });
        }
        return list;
    }

    public List<OperatorCashSummary> GetOperatorDiscrepancies(DateTime from, DateTime to)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT COALESCE(NULLIF(closed_by,''), opened_by) AS op,
                   COUNT(*), COALESCE(SUM(difference),0),
                   SUM(CASE WHEN difference<0 THEN 1 ELSE 0 END),
                   SUM(CASE WHEN difference>0 THEN 1 ELSE 0 END)
            FROM cash_shifts
            WHERE status='Closed' AND closed_at >= $from AND closed_at < $to
            GROUP BY 1 ORDER BY op COLLATE NOCASE
            """;
        cmd.AddParam("$from", Db.Iso(from.Date));
        cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1)));
        var result = new List<OperatorCashSummary>();
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                result.Add(new OperatorCashSummary
                {
                    OperatorName = reader.IsDBNull(0) ? "Belum tercatat" : reader.GetString(0),
                    Shifts = reader.GetInt32(1), TotalDifference = reader.GetInt64(2),
                    ShortShifts = reader.GetInt32(3), OverShifts = reader.GetInt32(4)
                });
            }
        }
        foreach (var summary in result)
        {
            using var sales = conn.CreateCommand();
            sales.CommandText = """
                SELECT COALESCE(SUM(total),0), COALESCE(SUM(CASE WHEN payment_method='Tunai' THEN total ELSE 0 END),0)
                FROM sales WHERE status='Completed' AND operator_name=$op AND created_at>=$from AND created_at<$to
                """;
            sales.AddParam("$op", summary.OperatorName);
            sales.AddParam("$from", Db.Iso(from.Date));
            sales.AddParam("$to", Db.Iso(to.Date.AddDays(1)));
            using var reader = sales.ExecuteReader();
            if (reader.Read())
            {
                summary.TotalSales = reader.GetInt64(0);
                summary.CashSales = reader.GetInt64(1);
            }
        }
        return result;
    }

    private static long ExpectedCash(SqliteConnection conn, SqliteTransaction tx, long shiftId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT COALESCE((SELECT opening_cash FROM cash_shifts WHERE id=$id),0) +
                   COALESCE((SELECT SUM(amount) FROM cash_movements WHERE shift_id=$id),0)
            """;
        cmd.AddParam("$id", shiftId);
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    private static long InsertCount(SqliteConnection conn, SqliteTransaction tx, long shiftId, string kind,
        Dictionary<long, long> counts, long total, long expected, bool blind)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO cash_counts(shift_id,kind,denominations_json,total,expected,difference,blind,counted_by,created_at)
            VALUES($s,$k,$json,$total,$expected,$diff,$blind,$by,$now)
            """;
        cmd.AddParam("$s", shiftId);
        cmd.AddParam("$k", kind);
        cmd.AddParam("$json", JsonSerializer.Serialize(counts));
        cmd.AddParam("$total", total);
        cmd.AddParam("$expected", expected);
        cmd.AddParam("$diff", total - expected);
        cmd.AddParam("$blind", blind ? 1 : 0);
        cmd.AddParam("$by", OperatorSession.Current?.Name ?? "Pemilik lokal");
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
        using var id = conn.CreateCommand();
        id.Transaction = tx; id.CommandText = "SELECT last_insert_rowid()";
        return Convert.ToInt64(id.ExecuteScalar());
    }
}
