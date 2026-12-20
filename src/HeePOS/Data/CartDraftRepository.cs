using System.Text.Json;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

/// <summary>
/// Salinan keranjang kasir yang sedang berjalan (tabel satu baris), agar transaksi bisa dilanjutkan
/// setelah listrik padam atau aplikasi tertutup. Tanpa audit karena ditulis setiap keranjang berubah.
/// </summary>
public sealed class CartDraftRepository
{
    /// <summary>Simpan isi keranjang; null berarti keranjang kosong.</summary>
    public void Save(string? payload)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = payload is null
            ? "DELETE FROM cart_draft"
            : "INSERT INTO cart_draft(id,payload,updated_at) VALUES(1,$json,$now) " +
              "ON CONFLICT(id) DO UPDATE SET payload=$json,updated_at=$now";
        if (payload is not null) { cmd.AddParam("$json", payload); cmd.AddParam("$now", Db.Iso(DateTime.Now)); }
        cmd.ExecuteNonQuery();
    }

    public HeldCart? Load()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload FROM cart_draft WHERE id=1";
        if (cmd.ExecuteScalar() is not string payload) return null;
        try { return JsonSerializer.Deserialize<HeldCart>(payload); }
        catch (JsonException ex) { AppLog.Warning("cart", "Keranjang berjalan tidak terbaca: " + ex.Message); return null; }
    }

    /// <summary>Hapus dalam transaksi pembayaran/simpan keranjang agar tidak muncul dua kali.</summary>
    internal static void Clear(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM cart_draft";
        cmd.ExecuteNonQuery();
    }
}
