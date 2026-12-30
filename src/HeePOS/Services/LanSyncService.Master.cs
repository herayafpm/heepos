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
    public static bool ApplyRemoteMember(SqliteConnection conn, SqliteTransaction tx, LanMemberDto dto, string deviceId = "", bool force = false)
    {
        if (string.IsNullOrWhiteSpace(dto.Name)) throw new InvalidOperationException("Member sinkronisasi tanpa nama.");
        var now = Db.Iso(DateTime.Now);
        var incoming = Db.ParseDate(string.IsNullOrWhiteSpace(dto.UpdatedAt) ? now : dto.UpdatedAt);
        var incomingUpdated = Db.Iso(incoming == DateTime.MinValue ? DateTime.Now : incoming);
        long? existing = null;
        string hostUpdated = "";
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT id,updated_at FROM members
                WHERE ($uuid<>'' AND sync_uuid=$uuid)
                   OR ($code<>'' AND code=$code COLLATE NOCASE)
                   OR ($phone<>'' AND phone=$phone)
                ORDER BY CASE WHEN $uuid<>'' AND sync_uuid=$uuid THEN 0 ELSE 1 END LIMIT 1
                """;
            find.AddParam("$uuid", dto.SyncUuid ?? ""); find.AddParam("$code", (dto.Code ?? "").Trim());
            find.AddParam("$phone", (dto.Phone ?? "").Trim());
            using var r = find.ExecuteReader();
            if (r.Read()) { existing = r.GetInt64(0); hostUpdated = r.GetString(1); }
        }
        if (!force && existing is not null && incoming < Db.ParseDate(hostUpdated))
        {
            SyncRepository.RecordConflict(conn, tx, "member", dto.SyncUuid ?? dto.Code ?? "", deviceId,
                "host_wins_newer", $"Versi host {hostUpdated} lebih baru dari kiriman {dto.UpdatedAt}",
                JsonSerializer.Serialize(dto));
            return false;
        }
        var uuid = string.IsNullOrWhiteSpace(dto.SyncUuid) ? SyncIds.NewUuid() : dto.SyncUuid;
        if (existing is null)
        {
            var code = string.IsNullOrWhiteSpace(dto.Code) ? "M" + now.Replace("-", "").Replace(" ", "").Replace(":", "")[..10] + SyncIds.NewUuid()[..4].ToUpperInvariant() : dto.Code.Trim();
            using (var conflict = conn.CreateCommand())
            {
                conflict.Transaction = tx;
                conflict.CommandText = "SELECT COUNT(*) FROM members WHERE code=$c COLLATE NOCASE";
                conflict.AddParam("$c", code);
                if (Convert.ToInt64(conflict.ExecuteScalar()) > 0) code += "-" + dto.SyncUuid?[..4].ToUpperInvariant();
            }
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO members(code,name,phone,email,address,points,total_spend,is_active,note,created_at,updated_at,credit_limit,sync_uuid)
                VALUES($c,$n,$p,$e,$a,$pts,$spend,$active,$note,$now,$updated,$limit,$uuid)
                """;
            insert.AddParam("$c", code); insert.AddParam("$n", dto.Name.Trim()); insert.AddParam("$p", dto.Phone ?? "");
            insert.AddParam("$e", dto.Email ?? ""); insert.AddParam("$a", dto.Address ?? ""); insert.AddParam("$pts", dto.Points);
            insert.AddParam("$spend", dto.TotalSpend); insert.AddParam("$active", dto.IsActive ? 1 : 0);
            insert.AddParam("$note", dto.Note ?? ""); insert.AddParam("$now", now); insert.AddParam("$updated", incomingUpdated);
            insert.AddParam("$limit", dto.CreditLimit); insert.AddParam("$uuid", uuid);
            insert.ExecuteNonQuery();
            using var idCmd = conn.CreateCommand();
            idCmd.Transaction = tx; idCmd.CommandText = "SELECT last_insert_rowid()";
            var newId = Convert.ToInt64(idCmd.ExecuteScalar());
            if (dto.CreditBalance != 0)
            {
                using var credit = conn.CreateCommand();
                credit.Transaction = tx;
                credit.CommandText = """
                    INSERT INTO member_credit_entries(member_id,kind,amount,method,reference,note,created_at,operator_name)
                    VALUES($id,'Koreksi',$amount,'LAN','Sinkronisasi LAN','Saldo kasbon awal member dari terminal',$now,'Sinkronisasi LAN')
                    """;
                credit.AddParam("$id", newId); credit.AddParam("$amount", dto.CreditBalance); credit.AddParam("$now", now);
                credit.ExecuteNonQuery();
            }
        }
        else
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE members SET code=CASE WHEN $c<>'' THEN $c ELSE code END, name=$n, phone=$p, email=$e,
                    address=$a, note=$note, credit_limit=$limit, is_active=$active, updated_at=$updated,
                    sync_uuid=CASE WHEN $uuid<>'' THEN $uuid ELSE sync_uuid END WHERE id=$id
                """;
            update.AddParam("$c", (dto.Code ?? "").Trim()); update.AddParam("$n", dto.Name.Trim());
            update.AddParam("$p", dto.Phone ?? ""); update.AddParam("$e", dto.Email ?? ""); update.AddParam("$a", dto.Address ?? "");
            update.AddParam("$note", dto.Note ?? ""); update.AddParam("$limit", dto.CreditLimit);
            update.AddParam("$active", dto.IsActive ? 1 : 0); update.AddParam("$updated", incomingUpdated);
            update.AddParam("$uuid", dto.SyncUuid ?? ""); update.AddParam("$id", existing.Value);
            update.ExecuteNonQuery();
        }
        using var inbox = conn.CreateCommand();
        inbox.Transaction = tx;
        inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
        inbox.AddParam("$u", "member:" + dto.Code + ":" + incomingUpdated); inbox.AddParam("$now", now);
        inbox.ExecuteNonQuery();
        SyncRepository.LogChange(conn, tx, "member", dto.Code ?? "", "upsert", new { dto.Code, dto.Name });
        return true;
    }

    public static bool ApplyRemoteVoucher(SqliteConnection conn, SqliteTransaction tx, LanVoucherDto dto, string deviceId = "", bool force = false)
    {
        if (string.IsNullOrWhiteSpace(dto.Code)) throw new InvalidOperationException("Voucher sinkronisasi tanpa kode.");
        var now = Db.Iso(DateTime.Now);
        var incoming = Db.ParseDate(string.IsNullOrWhiteSpace(dto.UpdatedAt) ? now : dto.UpdatedAt);
        var incomingUpdated = Db.Iso(incoming == DateTime.MinValue ? DateTime.Now : incoming);
        long? existing = null;
        string hostUpdated = "";
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT id,updated_at FROM vouchers
                WHERE ($uuid<>'' AND sync_uuid=$uuid) OR code=$code COLLATE NOCASE
                ORDER BY CASE WHEN $uuid<>'' AND sync_uuid=$uuid THEN 0 ELSE 1 END LIMIT 1
                """;
            find.AddParam("$uuid", dto.SyncUuid ?? ""); find.AddParam("$code", dto.Code.Trim());
            using var r = find.ExecuteReader();
            if (r.Read()) { existing = r.GetInt64(0); hostUpdated = r.GetString(1); }
        }
        if (!force && existing is not null && incoming < Db.ParseDate(hostUpdated))
        {
            SyncRepository.RecordConflict(conn, tx, "voucher", dto.SyncUuid ?? dto.Code, deviceId,
                "host_wins_newer", $"Versi host {hostUpdated} lebih baru dari kiriman {dto.UpdatedAt}",
                JsonSerializer.Serialize(dto));
            return false;
        }
        var uuid = string.IsNullOrWhiteSpace(dto.SyncUuid) ? SyncIds.NewUuid() : dto.SyncUuid;
        if (existing is null)
        {
            using var check = conn.CreateCommand();
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM vouchers WHERE code=$c COLLATE NOCASE";
            check.AddParam("$c", dto.Code.Trim().ToUpperInvariant());
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) return false;
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO vouchers(code,name,kind,value,min_purchase,max_discount,starts_at,ends_at,active,usage_limit,used_count,member_only,sync_uuid,created_at,updated_at)
                VALUES($c,$n,$k,$v,$min,$max,$s,$e,$a,$l,0,$m,$uuid,$now,$updated)
                """;
            insert.AddParam("$c", dto.Code.Trim().ToUpperInvariant()); insert.AddParam("$n", dto.Name ?? "");
            insert.AddParam("$k", dto.Kind); insert.AddParam("$v", dto.Value); insert.AddParam("$min", dto.MinPurchase);
            insert.AddParam("$max", dto.MaxDiscount); insert.AddParam("$s", dto.StartsAt); insert.AddParam("$e", dto.EndsAt);
            insert.AddParam("$a", dto.Active ? 1 : 0); insert.AddParam("$l", dto.UsageLimit);
            insert.AddParam("$m", dto.MemberOnly ? 1 : 0); insert.AddParam("$uuid", uuid);
            insert.AddParam("$now", now); insert.AddParam("$updated", incomingUpdated);
            insert.ExecuteNonQuery();
        }
        else
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE vouchers SET code=$c, name=$n, kind=$k, value=$v, min_purchase=$min, max_discount=$max,
                    starts_at=$s, ends_at=$e, active=$a, usage_limit=$l, member_only=$m, updated_at=$updated,
                    sync_uuid=CASE WHEN $uuid<>'' THEN $uuid ELSE sync_uuid END
                WHERE id=$id
                """;
            update.AddParam("$c", dto.Code.Trim().ToUpperInvariant()); update.AddParam("$n", dto.Name ?? "");
            update.AddParam("$k", dto.Kind); update.AddParam("$v", dto.Value); update.AddParam("$min", dto.MinPurchase);
            update.AddParam("$max", dto.MaxDiscount); update.AddParam("$s", dto.StartsAt); update.AddParam("$e", dto.EndsAt);
            update.AddParam("$a", dto.Active ? 1 : 0); update.AddParam("$l", dto.UsageLimit);
            update.AddParam("$m", dto.MemberOnly ? 1 : 0); update.AddParam("$updated", incomingUpdated);
            update.AddParam("$uuid", dto.SyncUuid ?? ""); update.AddParam("$id", existing.Value);
            update.ExecuteNonQuery();
        }
        using var inbox = conn.CreateCommand();
        inbox.Transaction = tx;
        inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
        inbox.AddParam("$u", "voucher:" + dto.Code.Trim().ToUpperInvariant() + ":" + incomingUpdated); inbox.AddParam("$now", now);
        inbox.ExecuteNonQuery();
        SyncRepository.LogChange(conn, tx, "voucher", dto.Code ?? "", "upsert", new { dto.Code, dto.Active });
        return true;
    }

    public static bool ApplyRemoteGiftCard(SqliteConnection conn, SqliteTransaction tx, LanGiftCardDto dto, string deviceId = "", bool force = false)
    {
        if (string.IsNullOrWhiteSpace(dto.Code)) throw new InvalidOperationException("Gift card sinkronisasi tanpa kode.");
        var now = Db.Iso(DateTime.Now);
        var incoming = Db.ParseDate(string.IsNullOrWhiteSpace(dto.UpdatedAt) ? now : dto.UpdatedAt);
        var incomingUpdated = Db.Iso(incoming == DateTime.MinValue ? DateTime.Now : incoming);
        var code = dto.Code.Trim().ToUpperInvariant();
        if (!force && IsGiftCardOperation(dto))
            return ApplyRemoteGiftCardOperation(conn, tx, dto, code, deviceId, now, incomingUpdated);
        long? existing = null;
        string hostUpdated = "";
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT id,updated_at FROM gift_cards
                WHERE ($uuid<>'' AND sync_uuid=$uuid) OR code=$code COLLATE NOCASE
                ORDER BY CASE WHEN $uuid<>'' AND sync_uuid=$uuid THEN 0 ELSE 1 END LIMIT 1
                """;
            find.AddParam("$uuid", dto.SyncUuid ?? ""); find.AddParam("$code", dto.Code.Trim());
            using var r = find.ExecuteReader();
            if (r.Read()) { existing = r.GetInt64(0); hostUpdated = r.GetString(1); }
        }
        if (!force && existing is not null && incoming < Db.ParseDate(hostUpdated))
        {
            SyncRepository.RecordConflict(conn, tx, "gift_card", dto.SyncUuid ?? dto.Code, deviceId,
                "host_wins_newer", $"Versi host {hostUpdated} lebih baru dari kiriman {dto.UpdatedAt}",
                JsonSerializer.Serialize(dto));
            return false;
        }
        var uuid = string.IsNullOrWhiteSpace(dto.SyncUuid) ? SyncIds.NewUuid() : dto.SyncUuid;
        if (existing is null)
        {
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO gift_cards(code,initial_balance,balance,active,expires_at,sync_uuid,created_at,updated_at)
                VALUES($c,$init,$b,$a,$exp,$uuid,$now,$updated)
                """;
            insert.AddParam("$c", dto.Code.Trim().ToUpperInvariant());
            insert.AddParam("$init", dto.InitialBalance > 0 ? dto.InitialBalance : dto.Balance);
            insert.AddParam("$b", Math.Max(0, dto.Balance)); insert.AddParam("$a", dto.Active ? 1 : 0);
            insert.AddParam("$exp", dto.ExpiresAt); insert.AddParam("$uuid", uuid);
            insert.AddParam("$now", now); insert.AddParam("$updated", incomingUpdated);
            insert.ExecuteNonQuery();
        }
        else
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE gift_cards SET balance=$b, active=$a, expires_at=$exp, updated_at=$updated,
                    sync_uuid=CASE WHEN $uuid<>'' THEN $uuid ELSE sync_uuid END WHERE id=$id
                """;
            update.AddParam("$b", Math.Max(0, dto.Balance)); update.AddParam("$a", dto.Active ? 1 : 0);
            update.AddParam("$exp", dto.ExpiresAt); update.AddParam("$updated", incomingUpdated);
            update.AddParam("$uuid", dto.SyncUuid ?? ""); update.AddParam("$id", existing.Value);
            update.ExecuteNonQuery();
        }
        using var inbox = conn.CreateCommand();
        inbox.Transaction = tx;
        inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
        inbox.AddParam("$u", "gift_card:" + code + ":" + incomingUpdated); inbox.AddParam("$now", now);
        inbox.ExecuteNonQuery();
        SyncRepository.LogChange(conn, tx, "gift_card", dto.Code ?? "", "upsert", new { dto.Code, dto.Balance });
        return true;
    }

    private static bool ApplyRemoteGiftCardOperation(SqliteConnection conn, SqliteTransaction tx, LanGiftCardDto dto,
        string code, string deviceId, string now, string incomingUpdated)
    {
        var operationUuid = "gift_op:" + (deviceId ?? "").Trim() + ":" + dto.OperationId.Trim();
        using (var applied = conn.CreateCommand())
        {
            applied.Transaction = tx;
            applied.CommandText = "SELECT 1 FROM sync_inbox WHERE operation_uuid=$u";
            applied.AddParam("$u", operationUuid);
            if (applied.ExecuteScalar() is not null) return true;
        }

        long? existing = null;
        long hostBalance = 0;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT id,balance FROM gift_cards
                WHERE ($uuid<>'' AND sync_uuid=$uuid) OR code=$code COLLATE NOCASE
                ORDER BY CASE WHEN $uuid<>'' AND sync_uuid=$uuid THEN 0 ELSE 1 END LIMIT 1
                """;
            find.AddParam("$uuid", dto.SyncUuid ?? ""); find.AddParam("$code", code);
            using var r = find.ExecuteReader();
            if (r.Read()) { existing = r.GetInt64(0); hostBalance = r.GetInt64(1); }
        }

        var kind = dto.OperationKind;
        var delta = dto.OperationDelta;
        var uuid = string.IsNullOrWhiteSpace(dto.SyncUuid) ? SyncIds.NewUuid() : dto.SyncUuid;
        long finalBalance;
        if (kind == "create")
        {
            if (existing is not null)
                return RecordGiftCardOperationConflict(conn, tx, dto, deviceId,
                    "gift_card_exists", $"Gift card {code} sudah ada di host; operasi create tidak diterapkan.");
            if (delta < 0)
                return RecordGiftCardOperationConflict(conn, tx, dto, deviceId,
                    "gift_card_delta_invalid", $"Saldo awal gift card {code} negatif.");
            using (var insert = conn.CreateCommand())
            {
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO gift_cards(code,initial_balance,balance,active,expires_at,sync_uuid,created_at,updated_at)
                    VALUES($c,$init,$b,$a,$exp,$uuid,$now,$updated)
                    """;
                insert.AddParam("$c", code); insert.AddParam("$init", delta); insert.AddParam("$b", delta);
                insert.AddParam("$a", dto.Active ? 1 : 0); insert.AddParam("$exp", dto.ExpiresAt);
                insert.AddParam("$uuid", uuid); insert.AddParam("$now", now);
                insert.AddParam("$updated", incomingUpdated);
                insert.ExecuteNonQuery();
            }
            var id = Convert.ToInt64(Scalar(conn, tx, "SELECT last_insert_rowid()"));
            if (delta > 0) AddGiftCardTransaction(conn, tx, id, delta, "topup", "Saldo awal sinkronisasi", now);
            finalBalance = delta;
        }
        else if (kind is "topup" or "adjust" or "refund")
        {
            if (kind == "refund" && delta <= 0)
                return RecordGiftCardOperationConflict(conn, tx, dto, deviceId,
                    "gift_card_delta_invalid", $"Nominal refund gift card {code} harus lebih dari nol.");
            if (existing is null)
            {
                if (kind == "refund" || delta < 0)
                    return RecordGiftCardOperationConflict(conn, tx, dto, deviceId,
                        "gift_card_missing", $"Gift card {code} tidak ditemukan di host untuk operasi {kind}.");
                using (var insert = conn.CreateCommand())
                {
                    insert.Transaction = tx;
                    insert.CommandText = """
                        INSERT INTO gift_cards(code,initial_balance,balance,active,expires_at,sync_uuid,created_at,updated_at)
                        VALUES($c,$init,$b,$a,$exp,$uuid,$now,$updated)
                        """;
                    insert.AddParam("$c", code); insert.AddParam("$init", delta); insert.AddParam("$b", delta);
                    insert.AddParam("$a", dto.Active ? 1 : 0); insert.AddParam("$exp", dto.ExpiresAt);
                    insert.AddParam("$uuid", uuid); insert.AddParam("$now", now);
                    insert.AddParam("$updated", incomingUpdated);
                    insert.ExecuteNonQuery();
                }
                var id = Convert.ToInt64(Scalar(conn, tx, "SELECT last_insert_rowid()"));
                AddGiftCardTransaction(conn, tx, id, delta, TransactionKind(kind), "Sinkronisasi delta", now);
                finalBalance = delta;
            }
            else
            {
                long newBalance;
                try { newBalance = checked(hostBalance + delta); }
                catch (OverflowException)
                {
                    return RecordGiftCardOperationConflict(conn, tx, dto, deviceId,
                        "gift_card_overflow", $"Saldo gift card {code} di luar batas.");
                }
                if (newBalance < 0)
                    return RecordGiftCardOperationConflict(conn, tx, dto, deviceId,
                        "gift_card_insufficient", $"Saldo gift card {code} di host ({hostBalance}) tidak cukup untuk delta {delta}.");
                using (var update = conn.CreateCommand())
                {
                    update.Transaction = tx;
                    update.CommandText = "UPDATE gift_cards SET balance=$b, updated_at=$updated WHERE id=$id";
                    update.AddParam("$b", newBalance); update.AddParam("$updated", incomingUpdated);
                    update.AddParam("$id", existing.Value);
                    update.ExecuteNonQuery();
                }
                AddGiftCardTransaction(conn, tx, existing.Value, delta,
                    TransactionKind(kind), "Sinkronisasi delta", now);
                finalBalance = newBalance;
            }
        }
        else
        {
            if (existing is null)
                return RecordGiftCardOperationConflict(conn, tx, dto, deviceId,
                    "gift_card_missing", $"Gift card {code} tidak ditemukan di host untuk set_active.");
            using (var update = conn.CreateCommand())
            {
                update.Transaction = tx;
                update.CommandText = "UPDATE gift_cards SET active=$a, expires_at=$exp, updated_at=$updated WHERE id=$id";
                update.AddParam("$a", dto.Active ? 1 : 0); update.AddParam("$exp", dto.ExpiresAt);
                update.AddParam("$updated", incomingUpdated); update.AddParam("$id", existing.Value);
                update.ExecuteNonQuery();
            }
            finalBalance = hostBalance;
        }

        using (var inbox = conn.CreateCommand())
        {
            inbox.Transaction = tx;
            inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,$d,$now)";
            inbox.AddParam("$u", operationUuid);
            inbox.AddParam("$d", string.IsNullOrWhiteSpace(deviceId) ? "terminal" : deviceId.Trim());
            inbox.AddParam("$now", now);
            inbox.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "gift_card", dto.SyncUuid ?? code, "upsert",
            new { Code = code, Balance = finalBalance });
        return true;
    }

    private static string TransactionKind(string kind)
        => kind is "adjust" or "refund" ? kind : "topup";

    private static bool RecordGiftCardOperationConflict(SqliteConnection conn, SqliteTransaction tx,
        LanGiftCardDto dto, string? deviceId, string resolution, string detail)
    {
        SyncRepository.RecordConflict(conn, tx, "gift_card", dto.SyncUuid ?? dto.Code, (deviceId ?? "").Trim(),
            resolution, detail, JsonSerializer.Serialize(dto));
        return false;
    }

    private static object? Scalar(SqliteConnection conn, SqliteTransaction tx, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static void AddGiftCardTransaction(SqliteConnection conn, SqliteTransaction tx,
        long giftCardId, long amount, string kind, string note, string now)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO gift_card_transactions(gift_card_id, sale_id, amount, kind, note, created_at)
            VALUES($c, NULL, $a, $k, $n, $now)
            """;
        cmd.AddParam("$c", giftCardId); cmd.AddParam("$a", amount); cmd.AddParam("$k", kind);
        cmd.AddParam("$n", note); cmd.AddParam("$now", now);
        cmd.ExecuteNonQuery();
    }
}
