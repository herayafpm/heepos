using System.Text.Json;
using Microsoft.Data.Sqlite;
using HeePOS.Models;

namespace HeePOS.Data;

public static class SyncIds
{
    public static string NewUuid() => Guid.NewGuid().ToString("D");
}

/// <summary>
/// Fondasi sinkronisasi lokal: identitas perangkat, change log, tombstone, outbox penjualan,
/// dan daftar perangkat yang dipasangkan ke host LAN.
/// </summary>
public sealed class SyncRepository
{
    public static string DeviceId(SqliteConnection conn, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT value FROM settings WHERE key='sync.device_id'";
        return cmd.ExecuteScalar() as string ?? "local";
    }

    public static string DeviceIdCollisionSafe(SqliteConnection conn, SqliteTransaction? tx = null)
        => DeviceId(conn, tx);

    public static string Mode(SqliteConnection conn, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT value FROM settings WHERE key='sync.mode'";
        return cmd.ExecuteScalar() as string ?? "standalone";
    }

    public static void EnqueueOutbox(SqliteConnection conn, SqliteTransaction? tx, string entity,
        string entityUuid, string payload)
    {
        if (Mode(conn, tx) != "terminal" || string.IsNullOrWhiteSpace(entityUuid)) return;
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO sync_outbox(operation_uuid, entity, entity_uuid, operation, payload, device_id, created_at)
            VALUES($u, $e, $uuid, 'upsert', $p, $d, $now)
            """;
        cmd.AddParam("$u", SyncIds.NewUuid());
        cmd.AddParam("$e", entity);
        cmd.AddParam("$uuid", entityUuid);
        cmd.AddParam("$p", payload);
        cmd.AddParam("$d", DeviceId(conn, tx));
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
    }

    public static void LogChange(SqliteConnection conn, SqliteTransaction? tx, string entity,
        string entityUuid, string operation, object? payload = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO sync_change_log(entity, entity_uuid, operation, payload, device_id, created_at)
            VALUES($e, $u, $o, $p, $d, $now)
            """;
        cmd.AddParam("$e", entity);
        cmd.AddParam("$u", entityUuid);
        cmd.AddParam("$o", operation);
        cmd.AddParam("$p", payload is null ? "{}" : JsonSerializer.Serialize(payload));
        cmd.AddParam("$d", DeviceId(conn, tx));
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
    }

    public static void Tombstone(SqliteConnection conn, SqliteTransaction? tx, string entity, string entityUuid)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO sync_tombstones(entity, entity_uuid, device_id, deleted_at)
            VALUES($e, $u, $d, $now)
            ON CONFLICT(entity, entity_uuid) DO UPDATE SET device_id=excluded.device_id, deleted_at=excluded.deleted_at
            """;
        cmd.AddParam("$e", entity);
        cmd.AddParam("$u", entityUuid);
        cmd.AddParam("$d", DeviceId(conn, tx));
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
        LogChange(conn, tx, entity, entityUuid, "delete");
    }

    public List<SyncChange> GetChangesSince(long sinceSeq, int limit = 500, string? excludeDevice = null)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT seq, entity, entity_uuid, operation, payload, device_id, created_at
            FROM sync_change_log
            WHERE seq > $since AND ($device = '' OR device_id <> $device)
            ORDER BY seq LIMIT $limit
            """;
        cmd.AddParam("$since", sinceSeq);
        cmd.AddParam("$device", excludeDevice ?? "");
        cmd.AddParam("$limit", Math.Clamp(limit, 1, 2000));
        using var reader = cmd.ExecuteReader();
        var list = new List<SyncChange>();
        while (reader.Read())
        {
            list.Add(new SyncChange
            {
                Seq = reader.GetInt64(0), Entity = reader.GetString(1), EntityUuid = reader.GetString(2),
                Operation = reader.GetString(3), Payload = reader.GetString(4),
                DeviceId = reader.GetString(5), CreatedAt = Db.ParseDate(reader.GetString(6))
            });
        }
        return list;
    }

    public List<SyncTombstone> GetTombstones(string? entity = null)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT entity, entity_uuid, device_id, deleted_at FROM sync_tombstones" +
                          (entity is null ? "" : " WHERE entity=$e") + " ORDER BY deleted_at DESC";
        if (entity is not null) cmd.AddParam("$e", entity);
        using var reader = cmd.ExecuteReader();
        var list = new List<SyncTombstone>();
        while (reader.Read())
            list.Add(new SyncTombstone(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                Db.ParseDate(reader.GetString(3))));
        return list;
    }

    public List<SyncOutboxEntry> GetPendingOutbox(int limit = 100)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT seq, operation_uuid, entity, entity_uuid, operation, payload, device_id, created_at, attempts, last_error
            FROM sync_outbox WHERE status='pending' ORDER BY seq LIMIT $limit
            """;
        cmd.AddParam("$limit", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<SyncOutboxEntry>();
        while (reader.Read())
        {
            list.Add(new SyncOutboxEntry
            {
                Seq = reader.GetInt64(0), OperationUuid = reader.GetString(1), Entity = reader.GetString(2),
                EntityUuid = reader.GetString(3), Operation = reader.GetString(4), Payload = reader.GetString(5),
                DeviceId = reader.GetString(6), CreatedAt = Db.ParseDate(reader.GetString(7)),
                Attempts = reader.GetInt32(8), LastError = reader.GetString(9)
            });
        }
        return list;
    }

    public void MarkOutboxSent(IEnumerable<long> seqs)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        foreach (var seq in seqs)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE sync_outbox SET status='sent' WHERE seq=$seq";
            cmd.AddParam("$seq", seq);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void MarkOutboxFailed(long seq, string error)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE sync_outbox SET attempts=attempts+1, last_error=$e WHERE seq=$seq";
        cmd.AddParam("$e", error.Length > 500 ? error[..500] : error);
        cmd.AddParam("$seq", seq);
        cmd.ExecuteNonQuery();
    }

    public bool RecordInbox(string operationUuid, string deviceId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO sync_inbox(operation_uuid, device_id, applied_at)
            VALUES($u, $d, $now)
            """;
        cmd.AddParam("$u", operationUuid);
        cmd.AddParam("$d", deviceId);
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        return cmd.ExecuteNonQuery() == 1;
    }

    public SyncDeviceRegistration EnsureDevice(string role, string name)
    {
        using var conn = Db.Open();
        var now = Db.Iso(DateTime.Now);
        string id;
        using (var read = conn.CreateCommand())
        {
            read.CommandText = "SELECT value FROM settings WHERE key='sync.device_id'";
            id = read.ExecuteScalar() as string ?? "";
        }
        if (string.IsNullOrWhiteSpace(id))
        {
            id = SyncIds.NewUuid();
            using var insert = conn.CreateCommand();
            insert.CommandText = "INSERT INTO settings(key,value) VALUES('sync.device_id',$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
            insert.AddParam("$v", id);
            insert.ExecuteNonQuery();
        }
        using (var device = conn.CreateCommand())
        {
            device.CommandText = """
                INSERT INTO sync_devices(id, name, role, last_seen_at, created_at)
                VALUES($id, $name, $role, $now, $now)
                ON CONFLICT(id) DO UPDATE SET name=CASE WHEN excluded.name<>'' THEN excluded.name ELSE name END,
                    role=excluded.role, last_seen_at=excluded.last_seen_at
                """;
            device.AddParam("$id", id);
            device.AddParam("$name", name.Trim());
            device.AddParam("$role", role);
            device.AddParam("$now", now);
            device.ExecuteNonQuery();
        }
        return new SyncDeviceRegistration { Id = id, Name = name, Role = role, CreatedAt = DateTime.Now };
    }

    public static void RecordConflict(SqliteConnection conn, SqliteTransaction? tx, string entity,
        string entityUuid, string deviceId, string resolution, string detail, string payload = "")
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO sync_conflicts(entity,entity_uuid,device_id,resolution,detail,payload,created_at)
            VALUES($e,$u,$d,$r,$x,$p,$now)
            """;
        cmd.AddParam("$e", entity); cmd.AddParam("$u", entityUuid);
        cmd.AddParam("$d", deviceId ?? ""); cmd.AddParam("$r", resolution);
        cmd.AddParam("$x", detail ?? ""); cmd.AddParam("$p", payload ?? ""); cmd.AddParam("$now", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
    }

    public static void MarkConflictResolved(SqliteConnection conn, SqliteTransaction? tx, long id, string resolution)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE sync_conflicts SET resolved_at=$now, resolution=$r WHERE id=$id";
        cmd.AddParam("$now", Db.Iso(DateTime.Now)); cmd.AddParam("$r", resolution); cmd.AddParam("$id", id);
        cmd.ExecuteNonQuery();
    }

    public List<SyncConflict> GetConflicts(int limit = 200, bool includeResolved = false)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,entity,entity_uuid,device_id,resolution,detail,payload,resolved_at,created_at FROM sync_conflicts" +
                          (includeResolved ? "" : " WHERE resolved_at=''") + " ORDER BY id DESC LIMIT $limit";
        cmd.AddParam("$limit", Math.Clamp(limit, 1, 1000));
        using var reader = cmd.ExecuteReader();
        var list = new List<SyncConflict>();
        while (reader.Read())
        {
            list.Add(new SyncConflict
            {
                Id = reader.GetInt64(0), Entity = reader.GetString(1), EntityUuid = reader.GetString(2),
                DeviceId = reader.GetString(3), Resolution = reader.GetString(4), Detail = reader.GetString(5),
                Payload = reader.GetString(6),
                ResolvedAt = string.IsNullOrWhiteSpace(reader.GetString(7)) ? null : Db.ParseDate(reader.GetString(7)),
                CreatedAt = Db.ParseDate(reader.GetString(8))
            });
        }
        return list;
    }

    public void DismissConflict(long id)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        MarkConflictResolved(conn, tx, id, "manual_host_kept");
        tx.Commit();
    }

    public List<SyncDevice> GetDevices()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, role, last_seen_at, created_at FROM sync_devices ORDER BY name COLLATE NOCASE";
        using var reader = cmd.ExecuteReader();
        var list = new List<SyncDevice>();
        while (reader.Read())
        {
            list.Add(new SyncDevice
            {
                Id = reader.GetString(0), Name = reader.GetString(1), Role = reader.GetString(2),
                LastSeenAt = string.IsNullOrWhiteSpace(reader.GetString(3)) ? null : Db.ParseDate(reader.GetString(3)),
                CreatedAt = Db.ParseDate(reader.GetString(4))
            });
        }
        return list;
    }

    public int PendingOutboxCount()
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sync_outbox WHERE status='pending'";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }
}

public sealed record SyncTombstone(string Entity, string EntityUuid, string DeviceId, DateTime DeletedAt);
