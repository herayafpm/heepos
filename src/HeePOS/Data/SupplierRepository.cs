using Microsoft.Data.Sqlite;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

public sealed class SupplierRepository
{
    public List<Supplier> GetAll(bool includeInactive = false)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM suppliers" +
                          (includeInactive ? "" : " WHERE is_active = 1") +
                          " ORDER BY name COLLATE NOCASE";
        using var reader = cmd.ExecuteReader();
        var list = new List<Supplier>();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public List<Supplier> Search(string query, int limit = 50)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM suppliers
            WHERE is_active = 1 AND (name LIKE $q OR phone LIKE $q OR address LIKE $q)
            ORDER BY name COLLATE NOCASE LIMIT $limit
            """;
        cmd.AddParam("$q", $"%{(query ?? "").Trim()}%");
        cmd.AddParam("$limit", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<Supplier>();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public Supplier? GetById(long id)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM suppliers WHERE id = $id";
        cmd.AddParam("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Save(Supplier supplier)
    {
        if (string.IsNullOrWhiteSpace(supplier.Name))
            throw new InvalidOperationException("Nama pemasok wajib diisi.");

        var isNew = supplier.Id == 0;
        var pendingId = supplier.Id;
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = """
                SELECT id FROM suppliers
                WHERE name = $name COLLATE NOCASE AND id <> $id LIMIT 1
                """;
            check.AddParam("$name", supplier.Name.Trim());
            check.AddParam("$id", pendingId);
            if (check.ExecuteScalar() is not null)
                throw new InvalidOperationException($"Pemasok \"{supplier.Name.Trim()}\" sudah ada.");
        }

        var now = Db.Iso(DateTime.Now);
        var syncUuid = SyncIds.NewUuid();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        if (isNew)
        {
            cmd.CommandText = """
                INSERT INTO suppliers(name, phone, address, note, is_active, created_at, updated_at, sync_uuid)
                VALUES($name, $phone, $address, $note, 1, $now, $now, $uuid)
                """;
            cmd.AddParam("$uuid", syncUuid);
        }
        else
        {
            cmd.CommandText = """
                UPDATE suppliers SET name = $name, phone = $phone, address = $address,
                    note = $note, updated_at = $now WHERE id = $id
                """;
            cmd.AddParam("$id", pendingId);
        }
        cmd.AddParam("$name", supplier.Name.Trim());
        cmd.AddParam("$phone", supplier.Phone.Trim());
        cmd.AddParam("$address", supplier.Address.Trim());
        cmd.AddParam("$note", supplier.Note.Trim());
        cmd.AddParam("$now", now);
        cmd.ExecuteNonQuery();

        if (isNew)
        {
            using var idCmd = conn.CreateCommand();
            idCmd.Transaction = tx;
            idCmd.CommandText = "SELECT last_insert_rowid()";
            pendingId = Convert.ToInt64(idCmd.ExecuteScalar() ?? 0L);
        }

        if (!isNew)
        {
            using var uuidCmd = conn.CreateCommand();
            uuidCmd.Transaction = tx;
            uuidCmd.CommandText = "SELECT sync_uuid FROM suppliers WHERE id=$id";
            uuidCmd.AddParam("$id", pendingId);
            syncUuid = uuidCmd.ExecuteScalar() as string ?? "";
        }
        AuditLog.Write(conn, tx, isNew ? "supplier.add" : "supplier.update", supplier.Name.Trim());
        SyncRepository.LogChange(conn, tx, "supplier", syncUuid, "upsert",
            new { name = supplier.Name.Trim(), phone = supplier.Phone.Trim() });
        tx.Commit();
        supplier.Id = pendingId;

    }

    public void SetActive(long id, bool active)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE suppliers SET is_active = $a, updated_at = $u WHERE id = $id";
        cmd.AddParam("$a", active ? 1 : 0);
        cmd.AddParam("$u", Db.Iso(DateTime.Now));
        cmd.AddParam("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Data tidak ditemukan.");
        AuditLog.Write(conn, tx, "supplier.active", $"#supplier {id}, aktif={active}");
        tx.Commit();
    }

    internal static Supplier Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        Name = r.GetString(r.GetOrdinal("name")),
        Phone = r.GetString(r.GetOrdinal("phone")),
        Address = r.GetString(r.GetOrdinal("address")),
        Note = r.GetString(r.GetOrdinal("note")),
        IsActive = r.GetInt64(r.GetOrdinal("is_active")) != 0,
        CreatedAt = Db.ParseDate(r.GetString(r.GetOrdinal("created_at"))),
        UpdatedAt = Db.ParseDate(r.GetString(r.GetOrdinal("updated_at")))
    };

}
