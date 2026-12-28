using System.Globalization;
using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed record VoucherQuote(long VoucherId, string Code, long Discount);

public sealed class VoucherRepository
{
    private const string Columns = "id,code,name,kind,value,min_purchase,max_discount,starts_at,ends_at,active,usage_limit,used_count,member_only,sync_uuid";

    public List<Voucher> GetAll(bool includeInactive = true)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM vouchers" + (includeInactive ? "" : " WHERE active=1") + " ORDER BY active DESC, code COLLATE NOCASE";
        using var reader = cmd.ExecuteReader();
        var list = new List<Voucher>();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public Voucher? GetByCode(string code)
    {
        using var conn = Db.Open();
        return GetByCode(conn, null, code);
    }

    public Voucher? GetById(long id)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM vouchers WHERE id=$id";
        cmd.AddParam("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public Voucher? GetByCode(SqliteConnection conn, SqliteTransaction? tx, string code)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT {Columns} FROM vouchers WHERE code=$code COLLATE NOCASE";
        cmd.AddParam("$code", (code ?? "").Trim());
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Save(Voucher voucher)
    {
        OperatorSession.RequireManager();
        var code = (voucher.Code ?? "").Trim().ToUpperInvariant();
        if (code.Length is < 3 or > 40) throw new InvalidOperationException("Kode voucher 3-40 karakter.");
        if (string.IsNullOrWhiteSpace(voucher.Name)) throw new InvalidOperationException("Nama voucher wajib diisi.");
        if (voucher.Kind is not ("nominal" or "percent")) throw new InvalidOperationException("Jenis voucher harus nominal atau persen.");
        if (voucher.Value <= 0) throw new InvalidOperationException("Nilai voucher harus lebih dari nol.");
        if (voucher.Kind == "percent" && voucher.Value > 100) throw new InvalidOperationException("Diskon persen tidak boleh lebih dari 100.");
        if (voucher.MinPurchase < 0 || voucher.MaxDiscount < 0 || voucher.UsageLimit < 0)
            throw new InvalidOperationException("Batas voucher tidak boleh negatif.");
        if (voucher.EndsAt.Date < voucher.StartsAt.Date) throw new InvalidOperationException("Tanggal berakhir harus setelah tanggal mulai.");
        voucher.Code = code;
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        if (voucher.Id == 0)
        {
            if (GetByCode(conn, tx, code) is not null) throw new InvalidOperationException($"Kode voucher {code} sudah dipakai.");
            voucher.SyncUuid = SyncIds.NewUuid();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO vouchers(code,name,kind,value,min_purchase,max_discount,starts_at,ends_at,active,usage_limit,member_only,sync_uuid,created_at,updated_at)
                VALUES($code,$name,$kind,$value,$min,$max,$starts,$ends,$active,$limit,$member,$uuid,$now,$now)
                """;
            Bind(cmd, voucher);
            cmd.AddParam("$uuid", voucher.SyncUuid);
            cmd.AddParam("$now", Db.Iso(DateTime.Now));
            cmd.ExecuteNonQuery();
            using var id = conn.CreateCommand();
            id.Transaction = tx; id.CommandText = "SELECT last_insert_rowid()";
            voucher.Id = Convert.ToInt64(id.ExecuteScalar());
        }
        else
        {
            var existing = GetByCode(conn, tx, code);
            if (existing is not null && existing.Id != voucher.Id) throw new InvalidOperationException($"Kode voucher {code} sudah dipakai.");
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE vouchers SET code=$code,name=$name,kind=$kind,value=$value,min_purchase=$min,max_discount=$max,
                    starts_at=$starts,ends_at=$ends,active=$active,usage_limit=$limit,member_only=$member,updated_at=$now
                WHERE id=$id
                """;
            Bind(cmd, voucher);
            cmd.AddParam("$now", Db.Iso(DateTime.Now));
            cmd.AddParam("$id", voucher.Id);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Voucher tidak ditemukan.");
        }
        SyncRepository.LogChange(conn, tx, "voucher", voucher.SyncUuid, "upsert", new { voucher.Code, voucher.Name, voucher.Active });
        SyncRepository.EnqueueOutbox(conn, tx, "voucher", voucher.SyncUuid, voucher.Id.ToString());
        AuditLog.Write(conn, tx, "voucher.save", $"{voucher.Code} — {voucher.Name}");
        tx.Commit();
    }

    private static void Bind(SqliteCommand cmd, Voucher v)
    {
        cmd.AddParam("$code", v.Code);
        cmd.AddParam("$name", v.Name.Trim());
        cmd.AddParam("$kind", v.Kind);
        cmd.AddParam("$value", v.Value);
        cmd.AddParam("$min", v.MinPurchase);
        cmd.AddParam("$max", v.MaxDiscount);
        cmd.AddParam("$starts", v.StartsAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.AddParam("$ends", v.EndsAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.AddParam("$active", v.Active ? 1 : 0);
        cmd.AddParam("$limit", v.UsageLimit);
        cmd.AddParam("$member", v.MemberOnly ? 1 : 0);
    }

    public void SetActive(long id, bool active)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE vouchers SET active=$a, updated_at=$now WHERE id=$id";
        cmd.AddParam("$a", active ? 1 : 0);
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.AddParam("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Voucher tidak ditemukan.");
        var voucher = GetByCode(conn, tx, ScalarString(conn, tx, "SELECT code FROM vouchers WHERE id=$id", id));
        if (voucher is not null)
        {
            SyncRepository.LogChange(conn, tx, "voucher", voucher.SyncUuid, "upsert", new { voucher.Code, voucher.Active });
            SyncRepository.EnqueueOutbox(conn, tx, "voucher", voucher.SyncUuid, id.ToString());
        }
        tx.Commit();
    }

    public void Delete(long id)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        var code = ScalarString(conn, tx, "SELECT code FROM vouchers WHERE id=$id", id);
        var voucher = code.Length > 0 ? GetByCode(conn, tx, code) : null;
        using (var used = conn.CreateCommand())
        {
            used.Transaction = tx;
            used.CommandText = "SELECT COUNT(*) FROM voucher_redemptions WHERE voucher_id=$id";
            used.AddParam("$id", id);
            if (Convert.ToInt64(used.ExecuteScalar()) > 0) throw new InvalidOperationException("Voucher sudah pernah dipakai; nonaktifkan saja agar riwayat tetap utuh.");
        }
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM vouchers WHERE id=$id";
        cmd.AddParam("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Voucher tidak ditemukan.");
        if (voucher is not null) SyncRepository.Tombstone(conn, tx, "voucher", voucher.SyncUuid);
        AuditLog.Write(conn, tx, "voucher.delete", voucher?.Code ?? ("#" + id));
        tx.Commit();
    }

    /// <summary>Menghitung diskon voucher tanpa mengubah kuota. Dipakai UI dan validasi checkout.</summary>
    public VoucherQuote? Quote(string code, long amountBeforeVoucher, long? memberId, DateTime? date = null)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        using var conn = Db.Open();
        return Quote(conn, null, code, amountBeforeVoucher, memberId, date ?? DateTime.Today);
    }

    public static VoucherQuote? Quote(SqliteConnection conn, SqliteTransaction? tx, string code,
        long amountBeforeVoucher, long? memberId, DateTime date)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        Voucher? voucher;
        using (var read = conn.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = $"SELECT {Columns} FROM vouchers WHERE code=$code COLLATE NOCASE";
            read.AddParam("$code", code.Trim());
            using var reader = read.ExecuteReader();
            voucher = reader.Read() ? Map(reader) : null;
        }
        if (voucher is null) throw new InvalidOperationException("Kode voucher tidak ditemukan.");
        if (!voucher.Active) throw new InvalidOperationException("Voucher sudah nonaktif.");
        var today = date.Date;
        if (today < voucher.StartsAt.Date) throw new InvalidOperationException("Voucher belum berlaku.");
        if (today > voucher.EndsAt.Date) throw new InvalidOperationException("Voucher sudah kedaluwarsa.");
        if (voucher.MemberOnly && !memberId.HasValue) throw new InvalidOperationException("Voucher ini khusus member.");
        if (voucher.UsageLimit > 0 && voucher.UsedCount >= voucher.UsageLimit)
            throw new InvalidOperationException("Kuota penggunaan voucher sudah habis.");
        if (amountBeforeVoucher < voucher.MinPurchase)
            throw new InvalidOperationException($"Minimal belanja untuk voucher ini {Money.Format(voucher.MinPurchase)}.");
        long discount;
        if (voucher.Kind == "percent")
        {
            discount = Money.Round(amountBeforeVoucher * (decimal)voucher.Value / 100m);
            if (voucher.MaxDiscount > 0) discount = Math.Min(discount, voucher.MaxDiscount);
        }
        else discount = voucher.Value;
        discount = Math.Clamp(discount, 0, amountBeforeVoucher);
        return discount > 0 ? new VoucherQuote(voucher.Id, voucher.Code, discount) : null;
    }

    public static void Redeem(SqliteConnection conn, SqliteTransaction tx, VoucherQuote quote, long saleId, long? memberId)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE vouchers SET used_count=used_count+1, updated_at=$now
                WHERE id=$id AND active=1 AND (usage_limit=0 OR used_count<usage_limit)
                """;
            cmd.AddParam("$now", Db.Iso(DateTime.Now));
            cmd.AddParam("$id", quote.VoucherId);
            if (cmd.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("Voucher tidak dapat dipakai lagi (nonaktif atau kuota habis).");
        }
        using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO voucher_redemptions(voucher_id, sale_id, member_id, code, amount, created_at)
            VALUES($v,$s,$m,$c,$a,$now)
            """;
        insert.AddParam("$v", quote.VoucherId);
        insert.AddParam("$s", saleId);
        insert.AddParam("$m", memberId);
        insert.AddParam("$c", quote.Code);
        insert.AddParam("$a", quote.Discount);
        insert.AddParam("$now", Db.Iso(DateTime.Now));
        insert.ExecuteNonQuery();
    }

    private static string ScalarString(SqliteConnection conn, SqliteTransaction tx, string sql, long id)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx; cmd.CommandText = sql; cmd.AddParam("$id", id);
        return cmd.ExecuteScalar() as string ?? "";
    }

    private static Voucher Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), Code = r.GetString(1), Name = r.GetString(2), Kind = r.GetString(3),
        Value = r.GetInt64(4), MinPurchase = r.GetInt64(5), MaxDiscount = r.GetInt64(6),
        StartsAt = Db.ParseDate(r.GetString(7)), EndsAt = Db.ParseDate(r.GetString(8)),
        Active = r.GetInt64(9) != 0, UsageLimit = r.GetInt64(10), UsedCount = r.GetInt64(11),
        MemberOnly = r.GetInt64(12) != 0, SyncUuid = r.GetString(13)
    };
}
