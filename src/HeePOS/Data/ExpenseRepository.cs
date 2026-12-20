using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed class ExpenseRepository
{
    public List<OperatingExpense> GetAll(DateTime from, DateTime to, bool includeCancelled, int offset = 0)
    {
        OperatorSession.RequireManager();
        if (to.Date < from.Date || offset < 0) throw new InvalidOperationException("Periode atau halaman tidak valid.");
        using var c = Db.Open();
        using var q = c.CreateCommand();
        q.CommandText = """
            SELECT e.id,e.created_at,e.category,e.amount,e.method,e.reference,e.note,
                x.created_at,x.reason,x.reference,x.operator_name
            FROM operating_expenses e LEFT JOIN expense_cancellations x ON x.expense_id=e.id
            WHERE e.created_at >= $f AND e.created_at < $t AND ($all=1 OR x.id IS NULL)
            ORDER BY e.id DESC LIMIT 101 OFFSET $offset
            """;
        q.AddParam("$f", Db.Iso(from.Date)); q.AddParam("$t", Db.Iso(to.Date.AddDays(1)));
        q.AddParam("$all", includeCancelled ? 1 : 0); q.AddParam("$offset", offset);
        using var r = q.ExecuteReader();
        var rows = new List<OperatingExpense>();
        while (r.Read()) rows.Add(new(r.GetInt64(0), Db.ParseDate(r.GetString(1)), r.GetString(2),
            r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetString(6),
            r.IsDBNull(7) ? null : Db.ParseDate(r.GetString(7)), r.IsDBNull(8) ? "" : r.GetString(8),
            r.IsDBNull(9) ? "" : r.GetString(9), r.IsDBNull(10) ? "" : r.GetString(10)));
        return rows;
    }

    public void Cancel(long expenseId, string reason, string reference)
    {
        OperatorSession.RequireManager();
        reason = reason.Trim(); reference = reference.Trim();
        if (reason.Length is < 1 or > 1000 || reference.Length > 200)
            throw new InvalidOperationException("Isi alasan pembatalan (maksimal 1.000 karakter).");
        using var c = Db.Open(); using var tx = c.BeginTransaction();
        OperatorSession.ValidateManager(c, tx);
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = """
            SELECT e.amount,e.method FROM operating_expenses e
            WHERE e.id=$id AND NOT EXISTS(SELECT 1 FROM expense_cancellations WHERE expense_id=e.id)
            """;
        q.AddParam("$id", expenseId);
        long amount; string method;
        using (var r = q.ExecuteReader())
        {
            if (!r.Read()) throw new InvalidOperationException("Biaya tidak ditemukan atau sudah dibatalkan. Muat ulang daftar.");
            amount = r.GetInt64(0); method = r.GetString(1);
        }
        if (method is not ("Tunai" or "Transfer") || amount <= 0)
            throw new InvalidOperationException("Data biaya tidak valid.");
        if (method == "Transfer" && reference.Length == 0)
            throw new InvalidOperationException("Isi referensi pengembalian transfer atau koreksi pencatatan.");
        var now = Db.Iso(DateTime.Now);
        long? shift = null;
        if (method == "Tunai")
        {
            shift = CashDrawerRepository.GetOpenShiftId(c, tx)
                ?? throw new InvalidOperationException("Buka shift untuk mengembalikan nominal biaya ke kas.");
            CashDrawerRepository.AddMovement(c, tx, shift.Value, "expense-cancel", amount,
                $"Pembatalan biaya #{expenseId} · {reason}", now);
        }
        q.CommandText = """
            INSERT INTO expense_cancellations(expense_id,reason,reference,created_at,shift_id,operator_name)
            VALUES($id,$reason,$reference,$now,$shift,$operator)
            """;
        q.AddParam("$reason", reason); q.AddParam("$reference", reference); q.AddParam("$now", now);
        q.AddParam("$shift", shift); q.AddParam("$operator", OperatorSession.Current?.Name ?? "Pemilik lokal");
        q.ExecuteNonQuery();
        AuditLog.Write(c, tx, "expense.cancel", $"Biaya #{expenseId} · {amount:N0} · {method} · {reference} · {reason}");
        tx.Commit();
        AppLog.Info("expense", $"cancel id={expenseId} amount={amount} method={method} operator={OperatorSession.Current?.Name ?? "Pemilik lokal"}");
    }
}
