using System.Text.Json;
using HeePOS.Models;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

public sealed class HeldCartRepository
{
    public List<HeldCart> GetAll(int limit = 100)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM held_carts ORDER BY id DESC LIMIT $limit";
        cmd.AddParam("$limit", Math.Clamp(limit, 1, 500));
        using var reader = cmd.ExecuteReader();
        var rows = new List<HeldCart>();
        while (reader.Read())
        {
            var cart = JsonSerializer.Deserialize<HeldCart>(reader.GetString(reader.GetOrdinal("payload")))
                ?? throw new InvalidOperationException("Data keranjang tersimpan tidak valid.");
            cart.Id = reader.GetInt64(reader.GetOrdinal("id"));
            cart.Revision = reader.GetInt64(reader.GetOrdinal("revision"));
            cart.Label = reader.GetString(reader.GetOrdinal("label"));
            cart.UpdatedAt = Db.ParseDate(reader.GetString(reader.GetOrdinal("updated_at")));
            rows.Add(cart);
        }
        return rows;
    }

    public void Save(HeldCart cart)
    {
        if (cart.Items.Count == 0 || cart.Items.Any(i => i.Qty <= 0 || i.Discount < 0) ||
            string.IsNullOrWhiteSpace(cart.Label) || cart.Label.Length > 150 || cart.TransactionDiscount < 0)
            throw new InvalidOperationException("Isi nama keranjang (maksimal 150 karakter) dan barang dengan jumlah positif.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = cart.Id == 0
            ? "INSERT INTO held_carts(label,payload,updated_at) VALUES($label,$json,$now) RETURNING id"
            : "UPDATE held_carts SET label=$label,payload=$json,updated_at=$now,revision=revision+1 WHERE id=$id AND revision=$rev RETURNING id";
        cmd.AddParam("$label", cart.Label.Trim()); cmd.AddParam("$json", JsonSerializer.Serialize(cart));
        cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.AddParam("$id", cart.Id); cmd.AddParam("$rev", cart.Revision);
        var id = cmd.ExecuteScalar();
        if (id is null) throw new InvalidOperationException("Keranjang sudah diubah atau diselesaikan. Muat ulang daftar keranjang.");
        CartDraftRepository.Clear(conn, tx);
        AuditLog.Write(conn, tx, "cart.held", $"Keranjang #{id} · {cart.Label}");
        tx.Commit();
        cart.Id = Convert.ToInt64(id); cart.Revision++;
    }

    public void Delete(long id, long revision)
    {
        using var conn = Db.Open(); using var tx = conn.BeginTransaction();
        Consume(conn, tx, id, revision);
        AuditLog.Write(conn, tx, "cart.deleted", $"Keranjang #{id}"); tx.Commit();
    }

    internal static void Consume(SqliteConnection conn, SqliteTransaction tx, long id, long revision)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM held_carts WHERE id=$id AND revision=$rev";
        cmd.AddParam("$id", id); cmd.AddParam("$rev", revision);
        if (cmd.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("Keranjang tersimpan telah diubah atau dibayar di jendela lain. Muat ulang keranjang.");
    }
}
