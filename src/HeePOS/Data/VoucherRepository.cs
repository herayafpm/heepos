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

public sealed class MemberTierRepository
{
    public List<MemberTier> GetAll()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,name,min_spend,discount_percent,point_multiplier,created_at FROM member_tiers ORDER BY min_spend DESC, id";
        using var reader = cmd.ExecuteReader();
        var list = new List<MemberTier>();
        while (reader.Read())
        {
            list.Add(new MemberTier
            {
                Id = reader.GetInt64(0), Name = reader.GetString(1), MinSpend = reader.GetInt64(2),
                DiscountPercent = reader.GetInt32(3), PointMultiplier = reader.GetInt32(4),
                CreatedAt = Db.ParseDate(reader.GetString(5))
            });
        }
        return list;
    }

    public static MemberTier Resolve(SqliteConnection conn, SqliteTransaction? tx, long totalSpend)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id,name,min_spend,discount_percent,point_multiplier,created_at FROM member_tiers WHERE min_spend<=$s ORDER BY min_spend DESC, id LIMIT 1";
        cmd.AddParam("$s", Math.Max(0, totalSpend));
        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            return new MemberTier
            {
                Id = reader.GetInt64(0), Name = reader.GetString(1), MinSpend = reader.GetInt64(2),
                DiscountPercent = reader.GetInt32(3), PointMultiplier = reader.GetInt32(4),
                CreatedAt = Db.ParseDate(reader.GetString(5))
            };
        }
        return new MemberTier { Name = "Reguler", PointMultiplier = 10 };
    }

    public static MemberTier ResolveForMember(long memberId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT total_spend FROM members WHERE id=$id";
        cmd.AddParam("$id", memberId);
        var spend = cmd.ExecuteScalar() is long value ? value : 0L;
        return Resolve(conn, null, spend);
    }

    public void Save(MemberTier tier)
    {
        OperatorSession.RequireManager();
        if (string.IsNullOrWhiteSpace(tier.Name)) throw new InvalidOperationException("Nama tier wajib diisi.");
        if (tier.MinSpend < 0 || tier.DiscountPercent is < 0 or > 100 || tier.PointMultiplier < 10)
            throw new InvalidOperationException("Nilai tier tidak valid.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        if (tier.Id == 0)
        {
            cmd.CommandText = "INSERT INTO member_tiers(name,min_spend,discount_percent,point_multiplier,created_at) VALUES($n,$s,$d,$m,$now)";
        }
        else
        {
            cmd.CommandText = "UPDATE member_tiers SET name=$n,min_spend=$s,discount_percent=$d,point_multiplier=$m WHERE id=$id";
            cmd.AddParam("$id", tier.Id);
        }
        cmd.AddParam("$n", tier.Name.Trim());
        cmd.AddParam("$s", tier.MinSpend);
        cmd.AddParam("$d", tier.DiscountPercent);
        cmd.AddParam("$m", tier.PointMultiplier);
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        try { cmd.ExecuteNonQuery(); }
        catch (SqliteException) { throw new InvalidOperationException("Nama tier sudah dipakai."); }
        AuditLog.Write(conn, tx, "tier.save", $"{tier.Name}: min {tier.MinSpend:N0}, diskon {tier.DiscountPercent}%");
        tx.Commit();
    }

    public void Delete(long id)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using var count = conn.CreateCommand();
        count.Transaction = tx;
        count.CommandText = "SELECT COUNT(*) FROM member_tiers";
        if (Convert.ToInt64(count.ExecuteScalar()) <= 1) throw new InvalidOperationException("Minimal satu tier harus tersisa.");
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM member_tiers WHERE id=$id";
        cmd.AddParam("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Tier tidak ditemukan.");
        AuditLog.Write(conn, tx, "tier.delete", "#" + id);
        tx.Commit();
    }
}

public sealed class GiftCardRepository
{
    private const string Columns = "id,code,initial_balance,balance,active,expires_at,sync_uuid";

    public List<GiftCard> GetAll()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM gift_cards ORDER BY active DESC, code COLLATE NOCASE";
        using var reader = cmd.ExecuteReader();
        var list = new List<GiftCard>();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public GiftCard? GetByCode(string code)
    {
        using var conn = Db.Open();
        return ReadByCode(conn, null, code);
    }

    private static GiftCard? ReadByCode(SqliteConnection conn, SqliteTransaction? tx, string code)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT {Columns} FROM gift_cards WHERE code=$code COLLATE NOCASE";
        cmd.AddParam("$code", (code ?? "").Trim());
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public GiftCard Create(string code, long initialBalance, DateTime? expiresAt = null)
    {
        OperatorSession.RequireManager();
        code = (code ?? "").Trim().ToUpperInvariant();
        if (code.Length is < 4 or > 40) throw new InvalidOperationException("Kode gift card 4-40 karakter.");
        if (initialBalance < 0) throw new InvalidOperationException("Saldo awal tidak boleh negatif.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        if (ReadByCode(conn, tx, code) is not null) throw new InvalidOperationException($"Kode gift card {code} sudah ada.");
        var uuid = SyncIds.NewUuid();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO gift_cards(code,initial_balance,balance,active,expires_at,sync_uuid,created_at,updated_at)
            VALUES($code,$init,$balance,1,$expires,$uuid,$now,$now)
            """;
        cmd.AddParam("$code", code);
        cmd.AddParam("$init", initialBalance);
        cmd.AddParam("$balance", initialBalance);
        cmd.AddParam("$expires", expiresAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.AddParam("$uuid", uuid);
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
        var id = Convert.ToInt64(CommandScalar(conn, tx, "SELECT last_insert_rowid()"));
        if (initialBalance > 0)
            AddTransaction(conn, tx, id, null, initialBalance, "topup", "Saldo awal");
        SyncRepository.LogChange(conn, tx, "gift_card", uuid, "upsert", new { code, balance = initialBalance });
        SyncRepository.EnqueueOutbox(conn, tx, "gift_card", uuid, id.ToString());
        AuditLog.Write(conn, tx, "giftcard.create", $"{code} saldo awal {initialBalance:N0}");
        tx.Commit();
        return GetByCode(code)!;
    }

    public void TopUp(string code, long amount, string note = "")
    {
        OperatorSession.RequireManager();
        if (amount <= 0) throw new InvalidOperationException("Nominal top up harus lebih dari nol.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        var card = ReadByCode(conn, tx, code) ?? throw new InvalidOperationException("Gift card tidak ditemukan.");
        if (!card.Active) throw new InvalidOperationException("Gift card nonaktif.");
        if (card.ExpiresAt.HasValue && card.ExpiresAt.Value.Date < DateTime.Today) throw new InvalidOperationException("Gift card sudah kedaluwarsa.");
        var balance = checked(card.Balance + amount);
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE gift_cards SET balance=$b, updated_at=$now WHERE id=$id";
            cmd.AddParam("$b", balance); cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.AddParam("$id", card.Id);
            cmd.ExecuteNonQuery();
        }
        AddTransaction(conn, tx, card.Id, null, amount, "topup", note);
        SyncRepository.LogChange(conn, tx, "gift_card", card.SyncUuid, "upsert", new { card.Code, balance });
        SyncRepository.EnqueueOutbox(conn, tx, "gift_card", card.SyncUuid, card.Id.ToString());
        AuditLog.Write(conn, tx, "giftcard.topup", $"{card.Code} +{amount:N0} {note}".Trim());
        tx.Commit();
    }

    public void SetActive(long id, bool active)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE gift_cards SET active=$a, updated_at=$now WHERE id=$id";
        cmd.AddParam("$a", active ? 1 : 0); cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.AddParam("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Gift card tidak ditemukan.");
        using var uuid = conn.CreateCommand();
        uuid.Transaction = tx;
        uuid.CommandText = "SELECT sync_uuid FROM gift_cards WHERE id=$id";
        uuid.AddParam("$id", id);
        SyncRepository.EnqueueOutbox(conn, tx, "gift_card", uuid.ExecuteScalar() as string ?? "", id.ToString());
        tx.Commit();
    }

    public void Adjust(string code, long delta, string note)
    {
        OperatorSession.RequireManager();
        if (delta == 0) throw new InvalidOperationException("Nominal penyesuaian tidak boleh nol.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        var card = ReadByCode(conn, tx, code) ?? throw new InvalidOperationException("Gift card tidak ditemukan.");
        var balance = checked(card.Balance + delta);
        if (balance < 0) throw new InvalidOperationException("Saldo gift card tidak boleh negatif.");
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE gift_cards SET balance=$b, updated_at=$now WHERE id=$id";
            cmd.AddParam("$b", balance); cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.AddParam("$id", card.Id);
            cmd.ExecuteNonQuery();
        }
        AddTransaction(conn, tx, card.Id, null, delta, "adjust", note);
        SyncRepository.LogChange(conn, tx, "gift_card", card.SyncUuid, "upsert", new { card.Code, balance });
        SyncRepository.EnqueueOutbox(conn, tx, "gift_card", card.SyncUuid, card.Id.ToString());
        AuditLog.Write(conn, tx, "giftcard.adjust", $"{card.Code} {delta:+0;-0} {note}".Trim());
        tx.Commit();
    }

    public static long Redeem(SqliteConnection conn, SqliteTransaction tx, string code, long saleId, long amount)
    {
        if (string.IsNullOrWhiteSpace(code)) throw new InvalidOperationException("Kode gift card wajib diisi.");
        if (amount <= 0) throw new InvalidOperationException("Nominal gift card harus lebih dari nol.");
        var card = ReadByCode(conn, tx, code) ?? throw new InvalidOperationException("Gift card tidak ditemukan.");
        if (!card.Active) throw new InvalidOperationException("Gift card nonaktif.");
        if (card.ExpiresAt.HasValue && card.ExpiresAt.Value.Date < DateTime.Today) throw new InvalidOperationException("Gift card sudah kedaluwarsa.");
        if (card.Balance < amount) throw new InvalidOperationException($"Saldo gift card {card.Code} hanya {Money.Format(card.Balance)}.");
        var balance = card.Balance - amount;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE gift_cards SET balance=$b, updated_at=$now WHERE id=$id AND balance>=$a";
            cmd.AddParam("$b", balance); cmd.AddParam("$a", amount);
            cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.AddParam("$id", card.Id);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Saldo gift card berubah. Coba lagi.");
        }
        AddTransaction(conn, tx, card.Id, saleId, -amount, "redeem", "Pembayaran penjualan");
        SyncRepository.LogChange(conn, tx, "gift_card", card.SyncUuid, "upsert", new { card.Code, balance });
        return balance;
    }

    public static void Refund(SqliteConnection conn, SqliteTransaction tx, string code, long saleId, long amount, string note)
    {
        if (string.IsNullOrWhiteSpace(code) || amount <= 0) return;
        var card = ReadByCode(conn, tx, code) ?? throw new InvalidOperationException("Gift card untuk refund tidak ditemukan.");
        var balance = checked(card.Balance + amount);
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE gift_cards SET balance=$b, updated_at=$now WHERE id=$id";
            cmd.AddParam("$b", balance); cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.AddParam("$id", card.Id);
            cmd.ExecuteNonQuery();
        }
        AddTransaction(conn, tx, card.Id, saleId, amount, "refund", note);
    }

    private static void AddTransaction(SqliteConnection conn, SqliteTransaction tx, long cardId, long? saleId,
        long amount, string kind, string note)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO gift_card_transactions(gift_card_id, sale_id, amount, kind, note, created_at)
            VALUES($c,$s,$a,$k,$n,$now)
            """;
        cmd.AddParam("$c", cardId); cmd.AddParam("$s", saleId); cmd.AddParam("$a", amount);
        cmd.AddParam("$k", kind); cmd.AddParam("$n", note ?? ""); cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
    }

    public List<GiftCardTransaction> GetTransactions(long cardId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,gift_card_id,sale_id,amount,kind,note,created_at FROM gift_card_transactions WHERE gift_card_id=$id ORDER BY id DESC LIMIT 200";
        cmd.AddParam("$id", cardId);
        using var reader = cmd.ExecuteReader();
        var list = new List<GiftCardTransaction>();
        while (reader.Read())
        {
            list.Add(new GiftCardTransaction
            {
                Id = reader.GetInt64(0), GiftCardId = reader.GetInt64(1),
                SaleId = reader.IsDBNull(2) ? null : reader.GetInt64(2), Amount = reader.GetInt64(3),
                Kind = reader.GetString(4), Note = reader.GetString(5), CreatedAt = Db.ParseDate(reader.GetString(6))
            });
        }
        return list;
    }

    private static object? CommandScalar(SqliteConnection conn, SqliteTransaction tx, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx; cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static GiftCard Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), Code = r.GetString(1), InitialBalance = r.GetInt64(2), Balance = r.GetInt64(3),
        Active = r.GetInt64(4) != 0,
        ExpiresAt = r.IsDBNull(5) ? null : Db.ParseDate(r.GetString(5)),
        SyncUuid = r.GetString(6)
    };
}
