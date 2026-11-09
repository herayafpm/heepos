using Microsoft.Data.Sqlite;
using HeePOS.Models;

namespace HeePOS.Data;

public sealed class CashDrawerRepository
{
    public CashShift? GetOpenShift()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM cash_shifts WHERE status = 'Open' ORDER BY id DESC LIMIT 1";
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? MapShift(reader) : null;
    }

    public CashShift? GetShift(long id)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM cash_shifts WHERE id = $id";
        cmd.AddParam("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? MapShift(reader) : null;
    }

    public List<CashShift> GetShifts(DateTime from, DateTime to, int limit = 100)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM cash_shifts
            WHERE opened_at >= $from AND opened_at <= $to
            ORDER BY id DESC LIMIT $limit
            """;
        cmd.AddParam("$from", Db.Iso(from.Date));
        cmd.AddParam("$to", Db.Iso(to.Date.AddDays(1).AddSeconds(-1)));
        cmd.AddParam("$limit", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<CashShift>();
        while (reader.Read()) list.Add(MapShift(reader));
        return list;
    }

    public CashShift Open(long openingCash, string openedBy, string note)
    {
        if (openingCash < 0) throw new InvalidOperationException("Kas awal tidak boleh negatif.");
        if (GetOpenShift() is not null)
            throw new InvalidOperationException("Masih ada shift kas yang terbuka. Tutup terlebih dahulu.");

        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        var now = Db.Iso(DateTime.Now);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO cash_shifts(opened_at, opened_by, opening_cash, status, note)
            VALUES($now, $by, $cash, 'Open', $note)
            """;
        cmd.AddParam("$now", now);
        cmd.AddParam("$by", string.IsNullOrWhiteSpace(openedBy) ? "Pemilik" : openedBy.Trim());
        cmd.AddParam("$cash", openingCash);
        cmd.AddParam("$note", note.Trim());
        cmd.ExecuteNonQuery();
        var id = LastId(conn, tx);
        tx.Commit();
        Audit("cash.open", $"Kas awal {openingCash:N0}");
        return GetShift(id)!;
    }

    public CashShift Close(long shiftId, long closingCash, string note)
    {
        var shift = GetShift(shiftId) ?? throw new InvalidOperationException("Shift tidak ditemukan.");
        if (!shift.IsOpen) throw new InvalidOperationException("Shift sudah ditutup.");
        var expected = GetExpectedCash(shiftId);

        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE cash_shifts SET status = 'Closed', closed_at = $now, closing_cash = $closing,
                expected_cash = $expected, difference = $difference, note = $note
            WHERE id = $id AND status = 'Open'
            """;
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.AddParam("$closing", closingCash);
        cmd.AddParam("$expected", expected);
        cmd.AddParam("$difference", closingCash - expected);
        cmd.AddParam("$note", note.Trim());
        cmd.AddParam("$id", shiftId);
        if (cmd.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("Shift sudah ditutup.");
        tx.Commit();
        Audit("cash.close", $"Kas akhir {closingCash:N0}, selisih {closingCash - expected:N0}");
        return GetShift(shiftId)!;
    }

    public void AddMovement(long shiftId, string type, long signedAmount, string note)
    {
        if (signedAmount == 0) return;
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO cash_movements(shift_id, type, amount, note, created_at)
            VALUES($shift, $type, $amount, $note, $now)
            """;
        cmd.AddParam("$shift", shiftId);
        cmd.AddParam("$type", type);
        cmd.AddParam("$amount", signedAmount);
        cmd.AddParam("$note", note.Trim());
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
    }

    internal static long? GetOpenShiftId(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id FROM cash_shifts WHERE status = 'Open' ORDER BY id DESC LIMIT 1";
        var value = cmd.ExecuteScalar();
        return value is null ? null : Convert.ToInt64(value);
    }

    internal static void AddMovement(SqliteConnection conn, SqliteTransaction tx, long shiftId,
        string type, long signedAmount, string note, string now)
    {
        if (signedAmount == 0) return;
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO cash_movements(shift_id, type, amount, note, created_at)
            VALUES($shift, $type, $amount, $note, $now)
            """;
        cmd.AddParam("$shift", shiftId);
        cmd.AddParam("$type", type);
        cmd.AddParam("$amount", signedAmount);
        cmd.AddParam("$note", note.Trim());
        cmd.AddParam("$now", now);
        cmd.ExecuteNonQuery();
    }

    public long GetExpectedCash(long shiftId)
    {
        using var conn = Db.Open();
        var opening = Scalar(conn, "SELECT opening_cash FROM cash_shifts WHERE id = $id", shiftId);
        var movements = Scalar(conn,
            "SELECT COALESCE(SUM(amount),0) FROM cash_movements WHERE shift_id = $id", shiftId);
        return opening + movements;
    }

    public List<CashMovement> GetMovements(long shiftId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM cash_movements WHERE shift_id = $id ORDER BY id";
        cmd.AddParam("$id", shiftId);
        using var reader = cmd.ExecuteReader();
        var list = new List<CashMovement>();
        while (reader.Read()) list.Add(MapMovement(reader));
        return list;
    }

    private static long Scalar(SqliteConnection conn, string sql, long id)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.AddParam("$id", id);
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    private static long LastId(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT last_insert_rowid()";
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    private static CashShift MapShift(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        OpenedAt = Db.ParseDate(r.GetString(r.GetOrdinal("opened_at"))),
        OpenedBy = r.GetString(r.GetOrdinal("opened_by")),
        OpeningCash = r.GetInt64(r.GetOrdinal("opening_cash")),
        ClosedAt = r.IsDBNull(r.GetOrdinal("closed_at"))
            ? null : Db.ParseDate(r.GetString(r.GetOrdinal("closed_at"))),
        ClosingCash = r.IsDBNull(r.GetOrdinal("closing_cash"))
            ? null : r.GetInt64(r.GetOrdinal("closing_cash")),
        ExpectedCash = r.IsDBNull(r.GetOrdinal("expected_cash"))
            ? null : r.GetInt64(r.GetOrdinal("expected_cash")),
        Difference = r.IsDBNull(r.GetOrdinal("difference"))
            ? null : r.GetInt64(r.GetOrdinal("difference")),
        Note = r.GetString(r.GetOrdinal("note")),
        Status = r.GetString(r.GetOrdinal("status"))
    };

    private static CashMovement MapMovement(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        ShiftId = r.GetInt64(r.GetOrdinal("shift_id")),
        Type = r.GetString(r.GetOrdinal("type")),
        Amount = r.GetInt64(r.GetOrdinal("amount")),
        Note = r.GetString(r.GetOrdinal("note")),
        CreatedAt = Db.ParseDate(r.GetString(r.GetOrdinal("created_at")))
    };

    private static void Audit(string action, string detail)
    {
        try { new SettingsRepository().AddAudit(action, detail); } catch { }
    }
}
