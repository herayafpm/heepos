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
