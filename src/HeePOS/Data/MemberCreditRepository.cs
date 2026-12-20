using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

/// <summary>
/// Kasbon (piutang) pelanggan. Saldo = jumlah seluruh entri: positif berarti member berutang,
/// negatif berarti kelebihan bayar. Belanja kasbon dibuat atomik oleh <see cref="SaleRepository"/>.
/// </summary>
public sealed class MemberCreditRepository
{
    public static readonly string[] PaymentMethods = ["Tunai", "Transfer"];

    public long GetBalance(long memberId)
    {
        using var conn = Db.Open();
        return GetBalance(conn, null, memberId);
    }

    internal static long GetBalance(SqliteConnection conn, SqliteTransaction? tx, long memberId)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT COALESCE(SUM(amount),0) FROM member_credit_entries WHERE member_id=$id";
        cmd.AddParam("$id", memberId);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public List<MemberCreditEntry> GetEntries(long memberId, int offset = 0, int limit = 101)
    {
        if (offset < 0 || limit is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(limit));
        using var conn = Db.Open(); using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT e.id,e.created_at,e.kind,e.amount,COALESCE(s.number,''),e.method,e.reference,e.note,e.operator_name
            FROM member_credit_entries e LEFT JOIN sales s ON s.id=e.sale_id
            WHERE e.member_id=$id ORDER BY e.id DESC LIMIT $limit OFFSET $offset
            """;
        cmd.AddParam("$id", memberId); cmd.AddParam("$limit", limit); cmd.AddParam("$offset", offset);
        using var r = cmd.ExecuteReader(); var rows = new List<MemberCreditEntry>();
        while (r.Read()) rows.Add(new(r.GetInt64(0), Db.ParseDate(r.GetString(1)), r.GetString(2), r.GetInt64(3),
            r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), r.GetString(8)));
        return rows;
    }

    /// <summary>Member yang saldo kasbonnya tidak nol, terbesar dulu.</summary>
    public List<MemberDebtor> GetDebtors()
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        return ReadDebtors(conn, null);
    }

    internal static List<MemberDebtor> ReadDebtors(SqliteConnection conn, SqliteTransaction? tx)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT m.id,m.code,m.name,m.phone,SUM(e.amount) balance,m.credit_limit,MAX(e.created_at)
            FROM members m JOIN member_credit_entries e ON e.member_id=m.id
            GROUP BY m.id HAVING SUM(e.amount)<>0 ORDER BY balance DESC,m.name COLLATE NOCASE
            """;
        using var r = cmd.ExecuteReader(); var rows = new List<MemberDebtor>();
        while (r.Read()) rows.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4), r.GetInt64(5),
            r.IsDBNull(6) ? null : Db.ParseDate(r.GetString(6))));
        return rows;
    }

    public void SetCreditLimit(long memberId, long limit)
    {
        if (limit < 0 || limit > 1_000_000_000_000) throw new InvalidOperationException("Batas kasbon harus 0 atau lebih (0 = kasbon tidak diizinkan).");
        using var conn = Db.Open(); using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "UPDATE members SET credit_limit=$limit,updated_at=$now WHERE id=$id";
        cmd.AddParam("$limit", limit); cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.AddParam("$id", memberId);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Member tidak ditemukan.");
        AuditLog.Write(conn, tx, "member.credit_limit", $"member #{memberId} · batas {limit:N0}");
        tx.Commit();
    }

    /// <summary>Menerima pembayaran utang kasbon. Dapat dilakukan kasir; tunai masuk ke shift terbuka.</summary>
    public void ReceivePayment(long memberId, long amount, string method, string reference, string note)
    {
        reference = (reference ?? "").Trim(); note = (note ?? "").Trim();
        if (amount <= 0 || !PaymentMethods.Contains(method) || reference.Length > 200 || note.Length > 1000)
            throw new InvalidOperationException("Isi nominal positif dan metode Tunai/Transfer.");
        if (method == "Transfer" && reference.Length == 0)
            throw new InvalidOperationException("Isi referensi/bukti transfer.");
        using var conn = Db.Open(); using var tx = conn.BeginTransaction();
        OperatorSession.Validate(conn, tx);
        var balance = RequireMember(conn, tx, memberId, requireActive: false);
        if (balance <= 0) throw new InvalidOperationException("Member ini tidak memiliki utang kasbon.");
        if (amount > balance) throw new InvalidOperationException($"Pembayaran melebihi utang {Money.Format(balance)}. Muat ulang data member.");
        long? shift = null; var now = Db.Iso(DateTime.Now);
        if (method == "Tunai")
        {
            shift = CashDrawerRepository.GetOpenShiftId(conn, tx)
                ?? throw new InvalidOperationException("Buka shift kas terlebih dahulu untuk menerima pembayaran tunai.");
            CashDrawerRepository.AddMovement(conn, tx, shift.Value, "credit-payment", amount, $"Pembayaran kasbon member #{memberId}", now);
        }
        Insert(conn, tx, memberId, "Pembayaran", -amount, null, method, reference, note, shift);
        AuditLog.Write(conn, tx, "member.credit_payment", $"member #{memberId} · {amount:N0} · {method}");
        tx.Commit();
        AppLog.Info("credit", $"payment member={memberId} amount={amount} method={method}");
    }

    /// <summary>Koreksi/penghapusan saldo oleh pemilik. Nominal bertanda: negatif mengurangi utang.</summary>
    public void Adjust(long memberId, long signedAmount, string reason)
    {
        reason = (reason ?? "").Trim();
        if (signedAmount == 0 || reason.Length is < 1 or > 1000)
            throw new InvalidOperationException("Isi nominal koreksi (bukan nol) dan alasan.");
        using var conn = Db.Open(); using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        RequireMember(conn, tx, memberId, requireActive: false);
        Insert(conn, tx, memberId, "Koreksi", signedAmount, null, "", "", reason, null);
        AuditLog.Write(conn, tx, "member.credit_adjust", $"member #{memberId} · {signedAmount:N0} · {reason}");
        tx.Commit();
    }

    // --- dipanggil dari SaleRepository di dalam transaksi penjualan ---

    internal static void Charge(SqliteConnection conn, SqliteTransaction tx, long memberId, long saleId, long amount)
    {
        if (amount <= 0) throw new InvalidOperationException("Nominal kasbon tidak valid.");
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT is_active,credit_limit FROM members WHERE id=$id";
        cmd.AddParam("$id", memberId);
        long limit;
        using (var r = cmd.ExecuteReader())
        {
            if (!r.Read()) throw new InvalidOperationException("Member kasbon tidak ditemukan.");
            if (r.GetInt64(0) == 0) throw new InvalidOperationException("Member nonaktif tidak dapat berbelanja kasbon.");
            limit = r.GetInt64(1);
        }
        if (limit <= 0) throw new InvalidOperationException("Member ini belum memiliki batas kasbon. Atur batas di menu Member.");
        var balance = GetBalance(conn, tx, memberId);
        var after = checked(Math.Max(0, balance) + amount);
        if (after > limit)
            throw new InvalidOperationException($"Melebihi batas kasbon. Utang {Money.Format(Math.Max(0, balance))} + belanja {Money.Format(amount)} > batas {Money.Format(limit)}.");
        Insert(conn, tx, memberId, "Kasbon", amount, saleId, "", "", "", null);
    }

    internal static void Reverse(SqliteConnection conn, SqliteTransaction tx, long memberId, long saleId, long amount, string kind, string note)
    {
        if (amount <= 0) return;
        Insert(conn, tx, memberId, kind, -amount, saleId, "", "", note, null);
    }

    private static long RequireMember(SqliteConnection conn, SqliteTransaction tx, long memberId, bool requireActive)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT is_active FROM members WHERE id=$id"; cmd.AddParam("$id", memberId);
        var active = cmd.ExecuteScalar() ?? throw new InvalidOperationException("Member tidak ditemukan.");
        if (requireActive && Convert.ToInt64(active) == 0) throw new InvalidOperationException("Member nonaktif.");
        return GetBalance(conn, tx, memberId);
    }

    private static void Insert(SqliteConnection conn, SqliteTransaction tx, long memberId, string kind, long amount,
        long? saleId, string method, string reference, string note, long? shift)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO member_credit_entries(member_id,kind,amount,sale_id,method,reference,note,created_at,shift_id,operator_name)
            VALUES($member,$kind,$amount,$sale,$method,$ref,$note,$now,$shift,$operator)
            """;
        cmd.AddParam("$member", memberId); cmd.AddParam("$kind", kind); cmd.AddParam("$amount", amount);
        cmd.AddParam("$sale", saleId); cmd.AddParam("$method", method); cmd.AddParam("$ref", reference);
        cmd.AddParam("$note", note); cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.AddParam("$shift", shift);
        cmd.AddParam("$operator", OperatorSession.Current?.Name ?? "Pemilik lokal");
        cmd.ExecuteNonQuery();
    }
}
