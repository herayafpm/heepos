using System.Globalization;
using Microsoft.Data.Sqlite;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Services;

/// <summary>
/// Peringatan kedaluwarsa dan markdown otomatis berbasis batch. Aturan yang cocok
/// dibuat menjadi price_rules sementara (source_key = expiry:&lt;batchId&gt;) sehingga
/// harga kasir otomatis memakai harga markdown selama batch masih berlaku.
/// </summary>
public sealed class ExpiryMarkdownService
{
    public List<MarkdownRule> GetRules(bool includeInactive = true)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,name,days_before,discount_percent,active,created_at FROM markdown_rules" +
                          (includeInactive ? "" : " WHERE active=1") + " ORDER BY days_before, id";
        using var reader = cmd.ExecuteReader();
        var list = new List<MarkdownRule>();
        while (reader.Read())
        {
            list.Add(new MarkdownRule
            {
                Id = reader.GetInt64(0), Name = reader.GetString(1), DaysBefore = reader.GetInt32(2),
                DiscountPercent = reader.GetInt32(3), Active = reader.GetInt64(4) != 0,
                CreatedAt = Db.ParseDate(reader.GetString(5))
            });
        }
        return list;
    }

    public void SaveRule(MarkdownRule rule)
    {
        OperatorSession.RequireManager();
        if (string.IsNullOrWhiteSpace(rule.Name)) throw new InvalidOperationException("Nama aturan markdown wajib diisi.");
        if (rule.DaysBefore is < 1 or > 365) throw new InvalidOperationException("Hari sebelum kedaluwarsa harus 1-365.");
        if (rule.DiscountPercent is < 1 or > 90) throw new InvalidOperationException("Diskon markdown harus 1-90%.");
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        if (rule.Id == 0)
            cmd.CommandText = "INSERT INTO markdown_rules(name,days_before,discount_percent,active,created_at) VALUES($n,$d,$p,$a,$now)";
        else
        {
            cmd.CommandText = "UPDATE markdown_rules SET name=$n, days_before=$d, discount_percent=$p, active=$a WHERE id=$id";
            cmd.AddParam("$id", rule.Id);
        }
        cmd.AddParam("$n", rule.Name.Trim());
        cmd.AddParam("$d", rule.DaysBefore);
        cmd.AddParam("$p", rule.DiscountPercent);
        cmd.AddParam("$a", rule.Active ? 1 : 0);
        cmd.AddParam("$now", Db.Iso(DateTime.Now));
        if (cmd.ExecuteNonQuery() == 0 && rule.Id != 0) throw new InvalidOperationException("Aturan markdown tidak ditemukan.");
        AuditLog.Write(conn, tx, "markdown.rule.save", $"{rule.Name}: H-{rule.DaysBefore} {rule.DiscountPercent}%");
        tx.Commit();
    }

    public void DeleteRule(long id)
    {
        OperatorSession.RequireManager();
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM markdown_rules WHERE id=$id";
        cmd.AddParam("$id", id);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Aturan markdown tidak ditemukan.");
        AuditLog.Write(conn, tx, "markdown.rule.delete", "#" + id);
        tx.Commit();
    }

    public List<ExpiringBatchAlert> GetAlerts(int days = 30, DateTime? today = null)
    {
        var reference = (today ?? DateTime.Today).Date;
        var rules = GetRules(includeInactive: false);
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT b.id, b.product_id, p.name, p.unit, b.expiry_date, b.qty_remaining, b.unit_cost, p.sell_price
            FROM product_batches b JOIN products p ON p.id=b.product_id
            WHERE b.qty_remaining>0 AND p.is_active=1 AND p.is_stockless=0 AND b.expiry_date IS NOT NULL
              AND date(b.expiry_date) <= date($limitDate)
            ORDER BY date(b.expiry_date), p.name COLLATE NOCASE, b.id
            """;
        cmd.AddParam("$limitDate", reference.AddDays(Math.Clamp(days, 0, 3650)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        using var reader = cmd.ExecuteReader();
        var list = new List<ExpiringBatchAlert>();
        while (reader.Read())
        {
            var expiry = Db.ParseDate(reader.GetString(4));
            var daysLeft = (expiry.Date - reference).Days;
            var rule = MatchRule(rules, daysLeft);
            var regular = reader.GetInt64(7);
            var discount = rule?.DiscountPercent ?? 0;
            var suggested = discount > 0 ? Math.Max(1, Money.Round(regular * (100m - discount) / 100m)) : regular;
            list.Add(new ExpiringBatchAlert
            {
                BatchId = reader.GetInt64(0), ProductId = reader.GetInt64(1), ProductName = reader.GetString(2),
                Unit = reader.GetString(3), ExpiryDate = expiry, QtyRemaining = reader.GetInt64(5),
                UnitCost = reader.GetInt64(6), RegularPrice = regular, SuggestedPrice = suggested,
                DiscountPercent = discount
            });
        }
        return list;
    }

    public int ApplyDue(DateTime? today = null)
    {
        OperatorSession.RequireManager();
        var reference = (today ?? DateTime.Today).Date;
        var alerts = GetAlerts(days: 3650, today: reference)
            .Where(a => a.ExpiryDate.HasValue && a.ExpiryDate.Value.Date >= reference && a.DiscountPercent > 0)
            .ToList();
        var activeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        foreach (var alert in alerts)
        {
            var key = "expiry:" + alert.BatchId;
            activeKeys.Add(key);
            var title = $"Markdown kedaluwarsa {alert.ExpiryDate:dd/MM/yyyy}";
            var ends = alert.ExpiryDate!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var starts = reference.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            using var upsert = conn.CreateCommand();
            upsert.Transaction = tx;
            upsert.CommandText = """
                INSERT INTO price_rules(product_id,unit_id,title,min_qty,price,member_only,starts,ends,active,source_key)
                VALUES($p,NULL,$t,1,$price,0,$s,$e,1,$key)
                ON CONFLICT(source_key) WHERE source_key<>'' DO UPDATE SET
                    product_id=excluded.product_id, title=excluded.title, price=excluded.price,
                    starts=excluded.starts, ends=excluded.ends, active=1
                """;
            upsert.AddParam("$p", alert.ProductId);
            upsert.AddParam("$t", title);
            upsert.AddParam("$price", alert.SuggestedPrice);
            upsert.AddParam("$s", starts);
            upsert.AddParam("$e", ends);
            upsert.AddParam("$key", key);
            upsert.ExecuteNonQuery();
        }
        var stale = new List<long>();
        using (var read = conn.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = "SELECT id, source_key FROM price_rules WHERE source_key LIKE 'expiry:%' AND active=1";
            using var reader = read.ExecuteReader();
            while (reader.Read())
                if (!activeKeys.Contains(reader.GetString(1))) stale.Add(reader.GetInt64(0));
        }
        foreach (var id in stale)
        {
            using var deactivate = conn.CreateCommand();
            deactivate.Transaction = tx;
            deactivate.CommandText = "UPDATE price_rules SET active=0 WHERE id=$id";
            deactivate.AddParam("$id", id);
            deactivate.ExecuteNonQuery();
        }
        AuditLog.Write(conn, tx, "markdown.apply", $"{alerts.Count} batch diberi harga markdown, {stale.Count} aturan lama dinonaktifkan");
        tx.Commit();
        return alerts.Count;
    }

    private static MarkdownRule? MatchRule(IReadOnlyList<MarkdownRule> rules, int daysLeft)
    {
        MarkdownRule? best = null;
        foreach (var rule in rules)
        {
            if (daysLeft > rule.DaysBefore) continue;
            if (best is null || rule.DiscountPercent > best.DiscountPercent) best = rule;
        }
        return best;
    }
}
