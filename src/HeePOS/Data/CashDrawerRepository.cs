using Microsoft.Data.Sqlite;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed class CashDrawerRepository
{
    public CashShift? GetOpenShift()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM cash_shifts WHERE status = 'Open' AND origin_device_id = '' ORDER BY id DESC LIMIT 1";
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

        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        if (GetOpenShiftId(conn, tx).HasValue)
            throw new InvalidOperationException("Masih ada shift kas yang terbuka. Tutup terlebih dahulu.");
        var now = Db.Iso(DateTime.Now);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO cash_shifts(opened_at, opened_by, opening_cash, status, note, sync_uuid, outlet_id)
            VALUES($now, $by, $cash, 'Open', $note, $uuid, $outlet)
            """;
        cmd.AddParam("$now", now);
        cmd.AddParam("$by", HeePOS.Services.OperatorSession.Current?.Name ?? (string.IsNullOrWhiteSpace(openedBy) ? "Pemilik" : openedBy.Trim()));
        cmd.AddParam("$cash", openingCash);
        cmd.AddParam("$note", note.Trim());
        cmd.AddParam("$uuid", SyncIds.NewUuid());
        cmd.AddParam("$outlet", OutletRepository.GetCurrentId(conn, tx));
        cmd.ExecuteNonQuery();
        var id = LastId(conn, tx);
        AuditLog.Write(conn, tx, "cash.open", $"Kas awal {openingCash:N0}");
        tx.Commit();

        return GetShift(id)!;
    }

    public CashShift Close(long shiftId, long closingCash, string note)
    {
        if (closingCash < 0) throw new InvalidOperationException("Kas akhir tidak boleh negatif.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        EnsureOpenShift(conn, tx, shiftId);
        var expected = checked(Scalar(conn, "SELECT opening_cash FROM cash_shifts WHERE id=$id", shiftId, tx) +
            Scalar(conn, "SELECT COALESCE(SUM(amount),0) FROM cash_movements WHERE shift_id=$id", shiftId, tx));
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE cash_shifts SET status = 'Closed', closed_at = $now, closing_cash = $closing,
                expected_cash = $expected, difference = $difference, note = $note, closed_by = $by
            WHERE id = $id AND status = 'Open'
            """;
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.AddParam("$closing", closingCash);
        cmd.AddParam("$expected", expected);
        cmd.AddParam("$difference", closingCash - expected);
        cmd.AddParam("$note", note.Trim());
        cmd.AddParam("$by", HeePOS.Services.OperatorSession.Current?.Name ?? "Pemilik lokal");
        cmd.AddParam("$id", shiftId);
        if (cmd.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("Shift sudah ditutup.");
        AuditLog.Write(conn, tx, "cash.close", $"Kas akhir {closingCash:N0}, selisih {closingCash - expected:N0}");
        tx.Commit();

        return GetShift(shiftId)!;
    }

    public void AddMovement(long shiftId, string type, long signedAmount, string note)
    {
        if (type is not ("in" or "out") || (type == "in" ? signedAmount <= 0 : signedAmount >= 0))
            throw new InvalidOperationException("Jenis atau arah nominal kas tidak valid.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        AddMovement(conn, tx, shiftId, type, signedAmount, note.Trim(), Db.Iso(DateTime.Now));
        AuditLog.Write(conn, tx, "cash." + type, $"Shift #{shiftId}, {signedAmount:N0}, {note.Trim()}");
        tx.Commit();
    }

    internal static void EnsureOpenShift(SqliteConnection conn, SqliteTransaction tx, long shiftId)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT COUNT(*) FROM cash_shifts WHERE id=$id AND status='Open'";
        cmd.AddParam("$id", shiftId);
        if (Convert.ToInt64(cmd.ExecuteScalar()) != 1)
            throw new InvalidOperationException("Shift kas sudah ditutup atau tidak ditemukan. Muat ulang kas.");
    }

    internal static long? GetOpenShiftId(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id FROM cash_shifts WHERE status = 'Open' AND origin_device_id = '' ORDER BY id DESC LIMIT 1";
        var value = cmd.ExecuteScalar();
        return value is null ? null : Convert.ToInt64(value);
    }

    internal static void AddMovement(SqliteConnection conn, SqliteTransaction tx, long shiftId,
        string type, long signedAmount, string note, string now)
    {
        EnsureOpenShift(conn, tx, shiftId);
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
        _ = checked(Scalar(conn, "SELECT opening_cash FROM cash_shifts WHERE id=$id", shiftId, tx) +
            Scalar(conn, "SELECT COALESCE(SUM(amount),0) FROM cash_movements WHERE shift_id=$id", shiftId, tx));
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

    public CashShiftReport GetReport(long shiftId, bool final)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction(deferred: true);
        CashShift shift;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT * FROM cash_shifts WHERE id=$id";
            cmd.AddParam("$id", shiftId);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) throw new InvalidOperationException("Shift tidak ditemukan.");
            shift = MapShift(reader);
        }
        if (final == shift.IsOpen)
            throw new InvalidOperationException(final
                ? "Laporan Z hanya tersedia setelah kas ditutup."
                : "Shift sudah ditutup. Gunakan laporan Z dari riwayat.");
        var movements = new List<CashMovement>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT * FROM cash_movements WHERE shift_id=$id ORDER BY id";
            cmd.AddParam("$id", shiftId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) movements.Add(MapMovement(reader));
        }
        var report = new CashShiftReport(shift, DateTime.Now, movements.AsReadOnly());
        _ = report.ExpectedCash;
        tx.Commit();
        return report;
    }

    private static long Scalar(SqliteConnection conn, string sql, long id, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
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
        Status = r.GetString(r.GetOrdinal("status")),
        ClosedBy = r.GetString(r.GetOrdinal("closed_by")),
        HandoverFrom = r.GetString(r.GetOrdinal("handover_from")),
        HandoverTo = r.GetString(r.GetOrdinal("handover_to")),
        HandoverAt = r.IsDBNull(r.GetOrdinal("handover_at")) ? null : Db.ParseDate(r.GetString(r.GetOrdinal("handover_at"))),
        HandoverNote = r.GetString(r.GetOrdinal("handover_note"))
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

}
