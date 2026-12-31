using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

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
        EnqueueGiftCardOperation(conn, tx, uuid, id, "create", initialBalance);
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
        EnqueueGiftCardOperation(conn, tx, card.SyncUuid, card.Id, "topup", amount);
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
        EnqueueGiftCardOperation(conn, tx, uuid.ExecuteScalar() as string ?? "", id, "set_active", 0);
        tx.Commit();
    }

    private static void EnqueueGiftCardOperation(SqliteConnection conn, SqliteTransaction tx,
        string entityUuid, long giftCardId, string kind, long delta)
    {
        var payload = JsonSerializer.Serialize(new LanGiftCardOperation
        { GiftCardId = giftCardId, Kind = kind, Delta = delta });
        SyncRepository.EnqueueOutbox(conn, tx, "gift_card", entityUuid, payload);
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
        EnqueueGiftCardOperation(conn, tx, card.SyncUuid, card.Id, "adjust", delta);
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

    /// <summary>
    /// Menahan (reservasi) saldo gift card di host untuk pembayaran terminal yang
    /// sedang berjalan. Idempoten berdasarkan ReservationId yang disimpan di note transaksi.
    /// </summary>
    public static long Reserve(SqliteConnection conn, SqliteTransaction tx, string code, long amount,
        string reservationId, string now)
    {
        if (string.IsNullOrWhiteSpace(code)) throw new InvalidOperationException("Kode gift card wajib diisi.");
        if (amount <= 0) throw new InvalidOperationException("Nominal gift card harus lebih dari nol.");
        if (string.IsNullOrWhiteSpace(reservationId)) throw new InvalidOperationException("ID reservasi gift card kosong.");
        var note = "reservasi:" + reservationId.Trim();
        var card = ReadByCode(conn, tx, code) ?? throw new InvalidOperationException("Gift card tidak ditemukan.");
        using (var existing = conn.CreateCommand())
        {
            existing.Transaction = tx;
            existing.CommandText = "SELECT gift_card_id,amount FROM gift_card_transactions WHERE kind='redeem' AND note=$n LIMIT 1";
            existing.AddParam("$n", note);
            using var r = existing.ExecuteReader();
            if (r.Read())
            {
                if (r.GetInt64(0) != card.Id || r.GetInt64(1) != -amount)
                    throw new InvalidOperationException("ID reservasi gift card sudah dipakai untuk kartu atau nominal lain.");
                return card.Balance;
            }
        }
        if (!card.Active) throw new InvalidOperationException("Gift card nonaktif.");
        if (card.ExpiresAt.HasValue && card.ExpiresAt.Value.Date < DateTime.Today)
            throw new InvalidOperationException("Gift card sudah kedaluwarsa.");
        if (card.Balance < amount) throw new InvalidOperationException($"Saldo gift card {card.Code} hanya {Money.Format(card.Balance)}.");
        var balance = card.Balance - amount;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE gift_cards SET balance=$b, updated_at=$now WHERE id=$id AND balance>=$a";
            cmd.AddParam("$b", balance); cmd.AddParam("$a", amount);
            cmd.AddParam("$now", now); cmd.AddParam("$id", card.Id);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Saldo gift card berubah. Coba lagi.");
        }
        using (var insert = conn.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO gift_card_transactions(gift_card_id, sale_id, amount, kind, note, created_at)
                VALUES($c, NULL, $a, 'redeem', $n, $now)
                """;
            insert.AddParam("$c", card.Id); insert.AddParam("$a", -amount);
            insert.AddParam("$n", note); insert.AddParam("$now", now);
            insert.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "gift_card", card.SyncUuid, "upsert", new { card.Code, balance });
        return balance;
    }

    /// <summary>
    /// Menyelesaikan reservasi saat penjualan tersinkron; bila reservasi tidak ada
    /// (kedaluwarsa/dirilis atau terminal lama) jatuh kembali ke Redeem biasa.
    /// </summary>
    public static long ConsumeReservation(SqliteConnection conn, SqliteTransaction tx, string code, long amount,
        string reservationId, long saleId)
    {
        var note = "reservasi:" + reservationId.Trim();
        long transactionId;
        long? transactionSaleId;
        long transactionAmount;
        long cardBalance;
        string cardUuid;
        string cardCode;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT t.id,t.sale_id,t.amount,c.balance,c.sync_uuid,c.code
                FROM gift_card_transactions t JOIN gift_cards c ON c.id=t.gift_card_id
                WHERE c.code=$code COLLATE NOCASE AND t.kind='redeem' AND t.note=$note LIMIT 1
                """;
            find.AddParam("$code", (code ?? "").Trim()); find.AddParam("$note", note);
            using var r = find.ExecuteReader();
            if (!r.Read())
                return Redeem(conn, tx, (code ?? "").Trim().ToUpperInvariant(), saleId, amount);
            transactionId = r.GetInt64(0);
            transactionSaleId = r.IsDBNull(1) ? null : r.GetInt64(1);
            transactionAmount = r.GetInt64(2);
            cardBalance = r.GetInt64(3);
            cardUuid = r.GetString(4);
            cardCode = r.GetString(5);
        }
        if (transactionAmount != -amount)
            throw new InvalidOperationException("Nominal reservasi gift card tidak cocok dengan penjualan.");
        if (transactionSaleId.HasValue)
        {
            if (transactionSaleId.Value == saleId) return cardBalance;
            throw new InvalidOperationException("Reservasi gift card sudah dipakai penjualan lain.");
        }
        using (var update = conn.CreateCommand())
        {
            update.Transaction = tx;
            update.CommandText = "UPDATE gift_card_transactions SET sale_id=$sale, note='Pembayaran penjualan (reservasi)' WHERE id=$id";
            update.AddParam("$sale", saleId); update.AddParam("$id", transactionId);
            update.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "gift_card", cardUuid, "upsert", new { Code = cardCode, Balance = cardBalance });
        return cardBalance;
    }

    /// <summary>
    /// Melepas reservasi yang belum dipakai penjualan secara eksplisit (mis. checkout
    /// gagal). Idempoten: reservasi yang tidak ditemukan atau sudah dilepas/kedaluwarsa
    /// tidak mengubah saldo lagi. Reservasi yang sudah dikonsumsi penjualan tidak disentuh.
    /// </summary>
    public static bool ReleaseReservation(SqliteConnection conn, SqliteTransaction tx,
        string reservationId, string reasonPrefix, string now)
    {
        if (string.IsNullOrWhiteSpace(reservationId))
            throw new InvalidOperationException("ID reservasi gift card kosong.");
        var note = "reservasi:" + reservationId.Trim();
        long id, cardId, amount;
        string? syncUuid;
        string code;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT t.id,t.gift_card_id,t.amount,c.sync_uuid,c.code
                FROM gift_card_transactions t JOIN gift_cards c ON c.id=t.gift_card_id
                WHERE t.kind='redeem' AND t.sale_id IS NULL AND t.note=$note LIMIT 1
                """;
            find.AddParam("$note", note);
            using var r = find.ExecuteReader();
            if (!r.Read()) return false;
            id = r.GetInt64(0); cardId = r.GetInt64(1); amount = r.GetInt64(2);
            syncUuid = r.IsDBNull(3) ? null : r.GetString(3); code = r.GetString(4);
        }
        var prefix = string.IsNullOrWhiteSpace(reasonPrefix) ? "dibatalkan" : reasonPrefix.Trim();
        ReleaseReservationRow(conn, tx, id, cardId, amount, syncUuid, code, prefix + ":" + note, now);
        return true;
    }

    /// <summary>Melepas reservasi gift card yang kedaluwarsa (belum dipakai penjualan).</summary>
    public static int ReleaseExpiredReservations(SqliteConnection conn, SqliteTransaction tx, string cutoffIso, string now)
    {
        var expired = new List<(long Id, long CardId, long Amount, string? SyncUuid, string Code, string Note)>();
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT t.id,t.gift_card_id,t.amount,c.sync_uuid,c.code,t.note
                FROM gift_card_transactions t JOIN gift_cards c ON c.id=t.gift_card_id
                WHERE t.kind='redeem' AND t.sale_id IS NULL AND t.note LIKE 'reservasi:%' AND t.created_at < $cutoff
                """;
            find.AddParam("$cutoff", cutoffIso);
            using var r = find.ExecuteReader();
            while (r.Read())
                expired.Add((r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.IsDBNull(3) ? null : r.GetString(3),
                    r.GetString(4), r.GetString(5)));
        }
        foreach (var item in expired)
            ReleaseReservationRow(conn, tx, item.Id, item.CardId, item.Amount, item.SyncUuid, item.Code,
                "kedaluwarsa:" + item.Note, now);
        return expired.Count;
    }

    private static void ReleaseReservationRow(SqliteConnection conn, SqliteTransaction tx,
        long transactionId, long cardId, long amount, string? syncUuid, string code, string newNote, string now)
    {
        var restore = -amount;
        using (var update = conn.CreateCommand())
        {
            update.Transaction = tx;
            update.CommandText = "UPDATE gift_cards SET balance=balance+$r, updated_at=$now WHERE id=$id";
            update.AddParam("$r", restore); update.AddParam("$now", now); update.AddParam("$id", cardId);
            update.ExecuteNonQuery();
        }
        using (var mark = conn.CreateCommand())
        {
            mark.Transaction = tx;
            mark.CommandText = "UPDATE gift_card_transactions SET note=$note WHERE id=$id AND sale_id IS NULL";
            mark.AddParam("$note", newNote); mark.AddParam("$id", transactionId);
            if (mark.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("Reservasi gift card sudah berubah. Coba lagi.");
        }
        if (!string.IsNullOrWhiteSpace(syncUuid))
            SyncRepository.LogChange(conn, tx, "gift_card", syncUuid, "upsert", new { Code = code, delta = restore });
    }

    public static void SaveSaleReservationId(SqliteConnection conn, SqliteTransaction tx, long saleId, string reservationId)
    {
        if (string.IsNullOrWhiteSpace(reservationId)) return;
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO settings(key,value) VALUES($k,$v)
            ON CONFLICT(key) DO UPDATE SET value=excluded.value
            """;
        cmd.AddParam("$k", "giftcard.reservation." + saleId.ToString(CultureInfo.InvariantCulture));
        cmd.AddParam("$v", reservationId.Trim());
        cmd.ExecuteNonQuery();
    }

    public static string GetSaleReservationId(long saleId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key=$k";
        cmd.AddParam("$k", "giftcard.reservation." + saleId.ToString(CultureInfo.InvariantCulture));
        return cmd.ExecuteScalar() as string ?? "";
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
        SyncRepository.LogChange(conn, tx, "gift_card", card.SyncUuid, "upsert", new { card.Code, balance });
        EnqueueGiftCardOperation(conn, tx, card.SyncUuid, card.Id, "refund", amount);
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
