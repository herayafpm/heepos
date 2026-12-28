using System.Globalization;
using Microsoft.Data.Sqlite;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Data;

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
