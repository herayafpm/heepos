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
    public static void ApplyRemoteShift(SqliteConnection conn, SqliteTransaction tx, LanShiftDto dto, string deviceId)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Shift sinkronisasi tanpa UUID.");
        var now = Db.Iso(DateTime.Now);
        if (dto.Status == "Open")
        {
            using var closeOther = conn.CreateCommand();
            closeOther.Transaction = tx;
            closeOther.CommandText = """
                UPDATE cash_shifts SET status='Closed', closed_at=COALESCE(closed_at,$now)
                WHERE origin_device_id=$d AND status='Open' AND sync_uuid<>$u
                """;
            closeOther.AddParam("$d", deviceId); closeOther.AddParam("$u", dto.SyncUuid); closeOther.AddParam("$now", now);
            closeOther.ExecuteNonQuery();
        }
        long? existing = null;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id FROM cash_shifts WHERE sync_uuid=$u LIMIT 1";
            find.AddParam("$u", dto.SyncUuid);
            if (find.ExecuteScalar() is long id) existing = id;
        }
        var opened = dto.OpenedAt == default ? DateTime.Now : dto.OpenedAt;
        if (existing is null)
        {
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO cash_shifts(opened_at,opened_by,opening_cash,closed_at,closing_cash,expected_cash,difference,
                    note,status,closed_by,handover_from,handover_to,handover_at,handover_note,sync_uuid,origin_device_id)
                VALUES($opened,$by,$cash,$closed,$closing,$expected,$diff,$note,$status,$closedBy,$hf,$ht,$hat,$hn,$uuid,$dev)
                """;
            insert.AddParam("$opened", Db.Iso(opened)); insert.AddParam("$by", dto.OpenedBy ?? "");
            insert.AddParam("$cash", dto.OpeningCash);
            insert.AddParam("$closed", dto.ClosedAt.HasValue ? Db.Iso(dto.ClosedAt.Value) : null);
            insert.AddParam("$closing", dto.ClosingCash); insert.AddParam("$expected", dto.ExpectedCash);
            insert.AddParam("$diff", dto.Difference); insert.AddParam("$note", dto.Note ?? "");
            insert.AddParam("$status", dto.Status == "Open" ? "Open" : "Closed");
            insert.AddParam("$closedBy", dto.ClosedBy ?? ""); insert.AddParam("$hf", dto.HandoverFrom ?? "");
            insert.AddParam("$ht", dto.HandoverTo ?? ""); insert.AddParam("$hat", dto.HandoverAt.HasValue ? Db.Iso(dto.HandoverAt.Value) : null);
            insert.AddParam("$hn", dto.HandoverNote ?? ""); insert.AddParam("$uuid", dto.SyncUuid);
            insert.AddParam("$dev", deviceId);
            insert.ExecuteNonQuery();
            using var id = conn.CreateCommand();
            id.Transaction = tx; id.CommandText = "SELECT last_insert_rowid()";
            existing = Convert.ToInt64(id.ExecuteScalar());
        }
        else
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE cash_shifts SET opened_at=$opened, opened_by=$by, opening_cash=$cash, closed_at=$closed,
                    closing_cash=$closing, expected_cash=$expected, difference=$diff, note=$note, status=$status,
                    closed_by=$closedBy, handover_from=$hf, handover_to=$ht, handover_at=$hat, handover_note=$hn,
                    origin_device_id=$dev WHERE id=$id
                """;
            update.AddParam("$id", existing.Value);
            update.AddParam("$opened", Db.Iso(opened)); update.AddParam("$by", dto.OpenedBy ?? "");
            update.AddParam("$cash", dto.OpeningCash);
            update.AddParam("$closed", dto.ClosedAt.HasValue ? Db.Iso(dto.ClosedAt.Value) : null);
            update.AddParam("$closing", dto.ClosingCash); update.AddParam("$expected", dto.ExpectedCash);
            update.AddParam("$diff", dto.Difference); update.AddParam("$note", dto.Note ?? "");
            update.AddParam("$status", dto.Status == "Open" ? "Open" : "Closed");
            update.AddParam("$closedBy", dto.ClosedBy ?? ""); update.AddParam("$hf", dto.HandoverFrom ?? "");
            update.AddParam("$ht", dto.HandoverTo ?? ""); update.AddParam("$hat", dto.HandoverAt.HasValue ? Db.Iso(dto.HandoverAt.Value) : null);
            update.AddParam("$hn", dto.HandoverNote ?? ""); update.AddParam("$dev", deviceId);
            update.ExecuteNonQuery();
        }
        using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM cash_movements WHERE shift_id=$id";
            del.AddParam("$id", existing.Value);
            del.ExecuteNonQuery();
        }
        foreach (var movement in dto.Movements)
        {
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "INSERT INTO cash_movements(shift_id,type,amount,note,created_at) VALUES($s,$t,$a,$n,$c)";
            insert.AddParam("$s", existing.Value); insert.AddParam("$t", movement.Type);
            insert.AddParam("$a", movement.Amount); insert.AddParam("$n", movement.Note ?? "");
            insert.AddParam("$c", Db.Iso(movement.CreatedAt == default ? opened : movement.CreatedAt));
            insert.ExecuteNonQuery();
        }
        using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM cash_counts WHERE shift_id=$id";
            del.AddParam("$id", existing.Value);
            del.ExecuteNonQuery();
        }
        foreach (var count in dto.Counts)
        {
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO cash_counts(shift_id,kind,denominations_json,total,expected,difference,blind,counted_by,created_at)
                VALUES($s,$k,$j,$t,$e,$d,$b,$by,$c)
                """;
            insert.AddParam("$s", existing.Value); insert.AddParam("$k", count.Kind);
            insert.AddParam("$j", string.IsNullOrWhiteSpace(count.DenominationsJson) ? "{}" : count.DenominationsJson);
            insert.AddParam("$t", count.Total); insert.AddParam("$e", count.Expected); insert.AddParam("$d", count.Difference);
            insert.AddParam("$b", count.Blind ? 1 : 0); insert.AddParam("$by", count.CountedBy ?? "");
            insert.AddParam("$c", Db.Iso(count.CreatedAt == default ? opened : count.CreatedAt));
            insert.ExecuteNonQuery();
        }
        using (var inbox = conn.CreateCommand())
        {
            inbox.Transaction = tx;
            inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,$d,$now)";
            inbox.AddParam("$u", "shift:" + dto.SyncUuid); inbox.AddParam("$d", deviceId); inbox.AddParam("$now", now);
            inbox.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "shift", dto.SyncUuid, "upsert", new { dto.Status, dto.OpeningCash, dto.ClosingCash, deviceId });
    }
}
