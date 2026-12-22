using Microsoft.Data.Sqlite;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed class MemberRepository
{
    private const string Columns = "m.*, COALESCE((SELECT SUM(c.amount) FROM member_credit_entries c WHERE c.member_id=m.id),0) AS credit_balance";

    public List<Member> Search(string query, int limit = 50)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {Columns} FROM members m
            WHERE is_active = 1 AND (code LIKE $q OR name LIKE $q OR phone LIKE $q)
            ORDER BY name COLLATE NOCASE LIMIT $limit
            """;
        cmd.AddParam("$q", $"%{(query ?? "").Trim()}%");
        cmd.AddParam("$limit", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<Member>();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public List<Member> GetAll(bool includeInactive = false)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM members m" +
                          (includeInactive ? "" : " WHERE is_active = 1") +
                          " ORDER BY name COLLATE NOCASE";
        using var reader = cmd.ExecuteReader();
        var list = new List<Member>();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public Member? GetById(long id)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM members m WHERE id = $id";
        cmd.AddParam("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public Member? GetByCodeOrPhone(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return null;
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {Columns} FROM members m
            WHERE is_active = 1 AND (code = $q COLLATE NOCASE OR phone = $q)
            LIMIT 1
            """;
        cmd.AddParam("$q", text);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Save(Member member)
    {
        if (string.IsNullOrWhiteSpace(member.Name))
            throw new InvalidOperationException("Nama member wajib diisi.");
        if (!string.IsNullOrWhiteSpace(member.Phone) && member.Phone.Trim().Length < 6)
            throw new InvalidOperationException("Nomor telepon member tidak valid.");

        var isNew = member.Id == 0;
        var now = Db.Iso(DateTime.Now);
        var pendingId = member.Id;
        var pendingCode = member.Code;
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);

        if (!string.IsNullOrWhiteSpace(member.Phone))
        {
            using var check = conn.CreateCommand();
            check.Transaction = tx;
            check.CommandText = """
                SELECT id FROM members WHERE phone = $phone AND id <> $id LIMIT 1
                """;
            check.AddParam("$phone", member.Phone.Trim());
            check.AddParam("$id", pendingId);
            if (check.ExecuteScalar() is not null)
                throw new InvalidOperationException("Nomor telepon sudah dipakai member lain.");
        }

        var syncUuid = SyncIds.NewUuid();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        if (isNew)
        {
            cmd.CommandText = """
                INSERT INTO members(code, name, phone, email, address, points, total_spend,
                    is_active, note, created_at, updated_at, sync_uuid)
                VALUES($code, $name, $phone, $email, $address, $points, $spend, 1, $note, $now, $now, $uuid)
                """;
            cmd.AddParam("$code", BuildTemporaryCode());
            cmd.AddParam("$points", member.Points);
            cmd.AddParam("$spend", member.TotalSpend);
            cmd.AddParam("$uuid", syncUuid);
        }
        else
        {
            cmd.CommandText = """
                UPDATE members SET name = $name, phone = $phone, email = $email, address = $address,
                    note = $note, updated_at = $now
                WHERE id = $id
                """;
            cmd.AddParam("$id", pendingId);
        }
        cmd.AddParam("$name", member.Name.Trim());
        cmd.AddParam("$phone", member.Phone.Trim());
        cmd.AddParam("$email", member.Email.Trim());
        cmd.AddParam("$address", member.Address.Trim());
        cmd.AddParam("$note", member.Note.Trim());
        cmd.AddParam("$now", now);
        cmd.ExecuteNonQuery();

        if (isNew)
        {
            using var idCmd = conn.CreateCommand();
            idCmd.Transaction = tx;
            idCmd.CommandText = "SELECT last_insert_rowid()";
            pendingId = Convert.ToInt64(idCmd.ExecuteScalar() ?? 0L);
            pendingCode = "M" + pendingId.ToString("000000");
            using var codeCmd = conn.CreateCommand();
            codeCmd.Transaction = tx;
            codeCmd.CommandText = "UPDATE members SET code = $code WHERE id = $id";
            codeCmd.AddParam("$code", pendingCode);
            codeCmd.AddParam("$id", pendingId);
            codeCmd.ExecuteNonQuery();
        }
        else
        {
            using var uuidCmd = conn.CreateCommand();
            uuidCmd.Transaction = tx;
            uuidCmd.CommandText = "SELECT sync_uuid FROM members WHERE id=$id";
            uuidCmd.AddParam("$id", pendingId);
            syncUuid = uuidCmd.ExecuteScalar() as string ?? "";
        }

        if (isNew) WritePoints(conn, tx, pendingId, member.Points, 0, member.Points, "Saldo awal member", pendingCode, now);
        SyncRepository.LogChange(conn, tx, "member", syncUuid, "upsert",
            new { code = pendingCode, name = member.Name.Trim(), phone = member.Phone.Trim(), member.TotalSpend });
        SyncRepository.EnqueueOutbox(conn, tx, "member", syncUuid, pendingId.ToString());
        AuditLog.Write(conn, tx, isNew ? "member.add" : "member.update", $"{pendingCode} · {member.Name.Trim()}");
        tx.Commit();
        member.Id = pendingId; member.Code = pendingCode;

    }

    public void SetActive(long id, bool active)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE members SET is_active = $a, updated_at = $u WHERE id = $id";
        cmd.AddParam("$a", active ? 1 : 0);
        cmd.AddParam("$u", Db.Iso(DateTime.Now));
        cmd.AddParam("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Data tidak ditemukan.");
        using (var uuid = conn.CreateCommand())
        {
            uuid.Transaction = tx;
            uuid.CommandText = "SELECT sync_uuid FROM members WHERE id=$id";
            uuid.AddParam("$id", id);
            SyncRepository.EnqueueOutbox(conn, tx, "member", uuid.ExecuteScalar() as string ?? "", id.ToString());
        }
        AuditLog.Write(conn, tx, "member.active", $"#member {id}, aktif={active}");
        tx.Commit();
    }

    internal static void AddTransactionPoints(SqliteConnection conn, SqliteTransaction tx,
        long memberId, long earned, long redeemed, long spend, string now, bool validateRedemption = false, string reference = "", string kind = "Transaksi")
    {
        long points, totalSpend;
        bool active;
        using (var read = conn.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = "SELECT points,total_spend,is_active FROM members WHERE id=$id";
            read.AddParam("$id", memberId);
            using var row = read.ExecuteReader();
            if (!row.Read()) throw new InvalidOperationException("Member tidak ditemukan.");
            points = row.GetInt64(0); totalSpend = row.GetInt64(1); active = row.GetInt64(2) != 0;
        }
        if (validateRedemption && (!active || (redeemed > 0 && points < redeemed)))
            throw new InvalidOperationException("Member tidak aktif atau saldo poin tidak mencukupi. Muat ulang member.");
        var newPoints = checked(points + earned - redeemed);
        var newSpend = Math.Max(0, checked(totalSpend + spend));
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "UPDATE members SET points=$points,total_spend=$spend,updated_at=$now WHERE id=$id";
        cmd.AddParam("$points", newPoints); cmd.AddParam("$spend", newSpend);
        cmd.AddParam("$now", now); cmd.AddParam("$id", memberId); cmd.ExecuteNonQuery();
        WritePoints(conn, tx, memberId, earned, redeemed, newPoints, kind, reference, now);
    }

    internal static void ReverseReturnBenefits(SqliteConnection conn, SqliteTransaction tx,
        Sale sale, IReadOnlyDictionary<long, long> quantities, long totalRefunded)
    {
        long Target(long points) => sale.Items.Sum(item => (long)decimal.Floor(
            (decimal)Services.ReturnSettlement.Allocate(sale, item, points) *
            (item.ReturnedQty + quantities.GetValueOrDefault(item.Id)) / item.Qty));
        var earned = Target(sale.PointsEarned);
        var redeemed = Target(sale.PointsRedeemed);
        var spend = Math.Min(sale.Total, totalRefunded);
        long oldEarned = 0, oldRedeemed = 0, oldSpend = 0;
        using (var read = conn.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = "SELECT earned_reversed, redeemed_restored, spend_reversed FROM member_sale_reversals WHERE sale_id = $id";
            read.AddParam("$id", sale.Id);
            using var reader = read.ExecuteReader();
            if (reader.Read()) { oldEarned = reader.GetInt64(0); oldRedeemed = reader.GetInt64(1); oldSpend = reader.GetInt64(2); }
        }
        AddTransactionPoints(conn, tx, sale.MemberId!.Value, -(earned - oldEarned),
            -(redeemed - oldRedeemed), -(spend - oldSpend), Db.Iso(DateTime.Now), reference: sale.Number, kind: "Retur");
        using var save = conn.CreateCommand();
        save.Transaction = tx;
        save.CommandText = """
            INSERT INTO member_sale_reversals(sale_id, earned_reversed, redeemed_restored, spend_reversed)
            VALUES($id, $earned, $redeemed, $spend)
            ON CONFLICT(sale_id) DO UPDATE SET earned_reversed = excluded.earned_reversed,
                redeemed_restored = excluded.redeemed_restored, spend_reversed = excluded.spend_reversed
            """;
        save.AddParam("$id", sale.Id); save.AddParam("$earned", earned);
        save.AddParam("$redeemed", redeemed); save.AddParam("$spend", spend);
        save.ExecuteNonQuery();
    }

    private static void WritePoints(SqliteConnection conn, SqliteTransaction tx, long memberId,
        long earned, long redeemed, long balance, string kind, string reference, string now)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO member_point_history(member_id,earned,redeemed,balance,kind,reference,created_at) VALUES($id,$earned,$redeemed,$balance,$kind,$ref,$now)";
        cmd.AddParam("$id", memberId); cmd.AddParam("$earned", earned); cmd.AddParam("$redeemed", redeemed);
        cmd.AddParam("$balance", balance); cmd.AddParam("$kind", kind); cmd.AddParam("$ref", reference); cmd.AddParam("$now", now);
        cmd.ExecuteNonQuery();
    }

    public List<MemberPointEntry> GetPointHistory(long memberId, int offset = 0, int limit = 101)
    {
        if (offset < 0 || limit is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(limit));
        using var conn = Db.Open(); using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,created_at,earned,redeemed,balance,kind,reference FROM member_point_history WHERE member_id=$id ORDER BY id DESC LIMIT $limit OFFSET $offset";
        cmd.AddParam("$id", memberId); cmd.AddParam("$limit", limit); cmd.AddParam("$offset", offset);
        using var r = cmd.ExecuteReader(); var rows = new List<MemberPointEntry>();
        while(r.Read()) rows.Add(new(r.GetInt64(0),Db.ParseDate(r.GetString(1)),r.GetInt64(2),r.GetInt64(3),r.GetInt64(4),r.GetString(5),r.GetString(6)));
        return rows;
    }

    private static string BuildTemporaryCode()
        => "TMP-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();

    private static Member Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        Code = r.GetString(r.GetOrdinal("code")),
        Name = r.GetString(r.GetOrdinal("name")),
        Phone = r.GetString(r.GetOrdinal("phone")),
        Email = r.GetString(r.GetOrdinal("email")),
        Address = r.GetString(r.GetOrdinal("address")),
        Points = r.GetInt64(r.GetOrdinal("points")),
        TotalSpend = r.GetInt64(r.GetOrdinal("total_spend")),
        IsActive = r.GetInt64(r.GetOrdinal("is_active")) != 0,
        Note = r.GetString(r.GetOrdinal("note")),
        CreatedAt = Db.ParseDate(r.GetString(r.GetOrdinal("created_at"))),
        UpdatedAt = Db.ParseDate(r.GetString(r.GetOrdinal("updated_at"))),
        CreditLimit = r.GetInt64(r.GetOrdinal("credit_limit")),
        CreditBalance = r.GetInt64(r.GetOrdinal("credit_balance"))
    };

}
