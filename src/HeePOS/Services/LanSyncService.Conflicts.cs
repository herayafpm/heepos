using System.Globalization;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Services;

public sealed partial class LanSyncService
{
    /// <summary>Menyelesaikan konflik dengan menerapkan paksa data terminal yang tersimpan di antrean.</summary>
    public static bool AcceptConflictPayload(SyncConflict conflict)
    {
        if (conflict.IsResolved) return false;
        if (string.IsNullOrWhiteSpace(conflict.Payload)) throw new InvalidOperationException("Payload konflik tidak tersedia.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        var stamp = Db.Iso(DateTime.Now);
        bool applied;
        switch (conflict.Entity)
        {
            case "product":
                var product = JsonSerializer.Deserialize<LanProductDto>(conflict.Payload, JsonOptions)
                    ?? throw new InvalidOperationException("Payload produk tidak valid.");
                product.UpdatedAt = stamp;
                applied = ApplyRemoteProduct(conn, tx, product, "manual", force: true);
                break;
            case "member":
                var member = JsonSerializer.Deserialize<LanMemberDto>(conflict.Payload, JsonOptions)
                    ?? throw new InvalidOperationException("Payload member tidak valid.");
                member.UpdatedAt = stamp;
                applied = ApplyRemoteMember(conn, tx, member, "manual", force: true);
                break;
            case "voucher":
                var voucher = JsonSerializer.Deserialize<LanVoucherDto>(conflict.Payload, JsonOptions)
                    ?? throw new InvalidOperationException("Payload voucher tidak valid.");
                voucher.UpdatedAt = stamp;
                applied = ApplyRemoteVoucher(conn, tx, voucher, "manual", force: true);
                break;
            case "gift_card":
                var gift = JsonSerializer.Deserialize<LanGiftCardDto>(conflict.Payload, JsonOptions)
                    ?? throw new InvalidOperationException("Payload gift card tidak valid.");
                gift.UpdatedAt = stamp;
                applied = ApplyRemoteGiftCard(conn, tx, gift, "manual", force: true);
                break;
            default:
                throw new InvalidOperationException("Jenis konflik tidak dapat diterapkan otomatis: " + conflict.Entity);
        }
        SyncRepository.MarkConflictResolved(conn, tx, conflict.Id, "manual_terminal_applied");
        tx.Commit();
        return applied;
    }
}
