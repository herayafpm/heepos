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
    public static LanCatalogDto BuildCatalog()
    {
        using var conn = Db.Open();
        var catalog = new LanCatalogDto();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT barcode,name,category,unit,COALESCE(scale_plu,''),cost_price,sell_price,stock,min_stock,
                       track_expiry,is_active,is_favorite,is_stockless,updated_at,sync_uuid
                FROM products ORDER BY id
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                catalog.Products.Add(new LanProductDto
                {
                    Barcode = r.GetString(0), Name = r.GetString(1), Category = r.GetString(2), Unit = r.GetString(3),
                    ScalePlu = r.GetString(4), CostPrice = r.GetInt64(5), SellPrice = r.GetInt64(6),
                    Stock = r.GetInt64(7), MinStock = r.GetInt64(8), TrackExpiry = r.GetInt64(9) != 0,
                    IsActive = r.GetInt64(10) != 0, IsFavorite = r.GetInt64(11) != 0, IsStockless = r.GetInt64(12) != 0,
                    UpdatedAt = r.GetString(13), SyncUuid = r.GetString(14)
                });
            }
        }
        var units = new Dictionary<string, LanProductDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in catalog.Products) units[p.Barcode] = p;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT p.barcode,u.name,u.barcode,u.factor,u.sell_price,u.is_active
                FROM product_units u JOIN products p ON p.id=u.product_id
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (units.TryGetValue(r.GetString(0), out var product))
                    product.Units.Add(new LanUnitDto
                    {
                        Name = r.GetString(1), Barcode = r.GetString(2), Factor = r.GetInt64(3),
                        SellPrice = r.GetInt64(4), IsActive = r.GetInt64(5) != 0
                    });
            }
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT m.code,m.name,m.phone,m.email,m.address,m.note,m.points,m.total_spend,m.credit_limit,m.is_active,
                       COALESCE((SELECT SUM(c.amount) FROM member_credit_entries c WHERE c.member_id=m.id),0),
                       m.updated_at,m.sync_uuid
                FROM members m ORDER BY m.id
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                catalog.Members.Add(new LanMemberDto
                {
                    Code = r.GetString(0), Name = r.GetString(1), Phone = r.GetString(2), Email = r.GetString(3),
                    Address = r.GetString(4), Note = r.GetString(5), Points = r.GetInt64(6), TotalSpend = r.GetInt64(7),
                    CreditLimit = r.GetInt64(8), IsActive = r.GetInt64(9) != 0, CreditBalance = r.GetInt64(10),
                    UpdatedAt = r.GetString(11), SyncUuid = r.GetString(12)
                });
            }
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT code,name,kind,value,min_purchase,max_discount,starts_at,ends_at,active,usage_limit,used_count,member_only,updated_at,sync_uuid FROM vouchers ORDER BY id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                catalog.Vouchers.Add(new LanVoucherDto
                {
                    Code = r.GetString(0), Name = r.GetString(1), Kind = r.GetString(2), Value = r.GetInt64(3),
                    MinPurchase = r.GetInt64(4), MaxDiscount = r.GetInt64(5), StartsAt = r.GetString(6),
                    EndsAt = r.GetString(7), Active = r.GetInt64(8) != 0, UsageLimit = r.GetInt64(9),
                    UsedCount = r.GetInt64(10), MemberOnly = r.GetInt64(11) != 0,
                    UpdatedAt = r.GetString(12), SyncUuid = r.GetString(13)
                });
            }
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT code,balance,active,expires_at,initial_balance,updated_at,sync_uuid FROM gift_cards ORDER BY id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                catalog.GiftCards.Add(new LanGiftCardDto
                {
                    Code = r.GetString(0), Balance = r.GetInt64(1), Active = r.GetInt64(2) != 0,
                    ExpiresAt = r.IsDBNull(3) ? null : r.GetString(3), InitialBalance = r.GetInt64(4),
                    UpdatedAt = r.GetString(5), SyncUuid = r.GetString(6)
                });
            }
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT code,name,is_default,kind FROM stock_locations WHERE active=1 ORDER BY is_default DESC, id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                catalog.Locations.Add(new LanLocationDto { Code = r.GetString(0), Name = r.GetString(1), IsDefault = r.GetInt64(2) != 0, Kind = r.GetString(3) });
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT code,name,address,phone,is_default,active FROM outlets ORDER BY is_default DESC, id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                catalog.Outlets.Add(new LanOutletDto
                {
                    Code = r.GetString(0), Name = r.GetString(1), Address = r.GetString(2), Phone = r.GetString(3),
                    IsDefault = r.GetInt64(4) != 0, Active = r.GetInt64(5) != 0
                });
        }
        return catalog;
    }

    public static void ApplyCatalog(LanCatalogDto catalog)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        var now = Db.Iso(DateTime.Now);
        var pendingGiftUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var pending = conn.CreateCommand())
        {
            pending.Transaction = tx;
            pending.CommandText = "SELECT DISTINCT entity_uuid FROM sync_outbox WHERE entity='gift_card' AND status='pending'";
            using var reader = pending.ExecuteReader();
            while (reader.Read()) pendingGiftUuids.Add(reader.GetString(0));
        }
        foreach (var p in catalog.Products)
        {
            if (string.IsNullOrWhiteSpace(p.Barcode) || string.IsNullOrWhiteSpace(p.Name)) continue;
            var updatedAt = string.IsNullOrWhiteSpace(p.UpdatedAt) ? now : p.UpdatedAt;
            long id;
            using var find = conn.CreateCommand();
            find.Transaction = tx;
            find.CommandText = "SELECT id FROM products WHERE barcode=$b";
            find.AddParam("$b", p.Barcode.Trim());
            var existing = find.ExecuteScalar();
            if (existing is not null)
            {
                id = Convert.ToInt64(existing);
                using var update = conn.CreateCommand();
                update.Transaction = tx;
                update.CommandText = """
                    UPDATE products SET name=$n, category=$c, unit=$u, scale_plu=$plu, cost_price=$cost, sell_price=$sell,
                        stock=$stock, min_stock=$min, track_expiry=$track, is_active=$active, is_favorite=$fav,
                        is_stockless=$sl, updated_at=$updated,
                        sync_uuid=CASE WHEN $uuid<>'' THEN $uuid ELSE sync_uuid END WHERE id=$id
                    """;
                update.AddParam("$updated", updatedAt);
                update.AddParam("$uuid", p.SyncUuid ?? "");
                update.AddParam("$id", id); update.AddParam("$n", p.Name.Trim()); update.AddParam("$c", p.Category.Trim());
                update.AddParam("$u", string.IsNullOrWhiteSpace(p.Unit) ? "pcs" : p.Unit.Trim());
                update.AddParam("$plu", p.ScalePlu.Trim()); update.AddParam("$cost", p.CostPrice);
                update.AddParam("$sell", p.SellPrice); update.AddParam("$stock", p.Stock); update.AddParam("$min", p.MinStock);
                update.AddParam("$track", p.TrackExpiry ? 1 : 0); update.AddParam("$active", p.IsActive ? 1 : 0);
                update.AddParam("$fav", p.IsFavorite ? 1 : 0); update.AddParam("$sl", p.IsStockless ? 1 : 0);
                update.AddParam("$now", now);
                update.ExecuteNonQuery();
            }
            else
            {
                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO products(barcode,scale_plu,name,category,unit,cost_price,sell_price,stock,min_stock,
                        track_expiry,is_active,created_at,updated_at,is_favorite,is_stockless,sync_uuid)
                    VALUES($b,$plu,$n,$c,$u,$cost,$sell,$stock,$min,$track,$active,$now,$updated,$fav,$sl,$uuid)
                    """;
                insert.AddParam("$updated", updatedAt);
                insert.AddParam("$b", p.Barcode.Trim()); insert.AddParam("$plu", p.ScalePlu.Trim());
                insert.AddParam("$n", p.Name.Trim()); insert.AddParam("$c", p.Category.Trim());
                insert.AddParam("$u", string.IsNullOrWhiteSpace(p.Unit) ? "pcs" : p.Unit.Trim());
                insert.AddParam("$cost", p.CostPrice); insert.AddParam("$sell", p.SellPrice);
                insert.AddParam("$stock", p.Stock); insert.AddParam("$min", p.MinStock);
                insert.AddParam("$track", p.TrackExpiry ? 1 : 0); insert.AddParam("$active", p.IsActive ? 1 : 0);
                insert.AddParam("$fav", p.IsFavorite ? 1 : 0); insert.AddParam("$sl", p.IsStockless ? 1 : 0);
                insert.AddParam("$uuid", string.IsNullOrWhiteSpace(p.SyncUuid) ? SyncIds.NewUuid() : p.SyncUuid);
                insert.AddParam("$now", now);
                insert.ExecuteNonQuery();
                using var idCmd = conn.CreateCommand();
                idCmd.Transaction = tx; idCmd.CommandText = "SELECT last_insert_rowid()";
                id = Convert.ToInt64(idCmd.ExecuteScalar());
                if (p.Stock > 0 && !p.IsStockless) StockBatchLedger.Add(conn, tx, id, p.Stock, p.CostPrice);
            }
            foreach (var u in p.Units)
            {
                if (string.IsNullOrWhiteSpace(u.Name)) continue;
                using var unitCmd = conn.CreateCommand();
                unitCmd.Transaction = tx;
                unitCmd.CommandText = """
                    INSERT INTO product_units(product_id,name,barcode,factor,sell_price,is_active)
                    VALUES($p,$n,$b,$f,$s,$a)
                    ON CONFLICT(product_id,name) DO UPDATE SET barcode=excluded.barcode, factor=excluded.factor,
                        sell_price=excluded.sell_price, is_active=excluded.is_active
                    """;
                unitCmd.AddParam("$p", id); unitCmd.AddParam("$n", u.Name.Trim()); unitCmd.AddParam("$b", u.Barcode.Trim());
                unitCmd.AddParam("$f", u.Factor); unitCmd.AddParam("$s", u.SellPrice); unitCmd.AddParam("$a", u.IsActive ? 1 : 0);
                unitCmd.ExecuteNonQuery();
            }
        }
        foreach (var m in catalog.Members)
        {
            if (string.IsNullOrWhiteSpace(m.Name) || string.IsNullOrWhiteSpace(m.Code)) continue;
            long? id = null;
            using (var find = conn.CreateCommand())
            {
                find.Transaction = tx;
                find.CommandText = "SELECT id FROM members WHERE code=$c COLLATE NOCASE LIMIT 1";
                find.AddParam("$c", m.Code.Trim());
                if (find.ExecuteScalar() is long existingId) id = existingId;
            }
            if (id is null)
            {
                using var findPhone = conn.CreateCommand();
                findPhone.Transaction = tx;
                findPhone.CommandText = "SELECT id FROM members WHERE phone=$p AND phone<>'' LIMIT 1";
                findPhone.AddParam("$p", m.Phone.Trim());
                if (findPhone.ExecuteScalar() is long phoneId) id = phoneId;
            }
            if (id is not null)
            {
                using var update = conn.CreateCommand();
                update.Transaction = tx;
                update.CommandText = """
                    UPDATE members SET code=$c,name=$n,phone=$p,email=$e,address=$a,note=$note,points=$pts,
                        total_spend=$spend,credit_limit=$limit,is_active=$active,updated_at=$updated,
                        sync_uuid=CASE WHEN $uuid<>'' THEN $uuid ELSE sync_uuid END WHERE id=$id
                    """;
                update.AddParam("$id", id.Value); update.AddParam("$c", m.Code.Trim()); update.AddParam("$n", m.Name.Trim());
                update.AddParam("$p", m.Phone.Trim()); update.AddParam("$e", m.Email.Trim()); update.AddParam("$a", m.Address.Trim());
                update.AddParam("$note", m.Note.Trim()); update.AddParam("$pts", m.Points); update.AddParam("$spend", m.TotalSpend);
                update.AddParam("$limit", m.CreditLimit); update.AddParam("$active", m.IsActive ? 1 : 0);
                update.AddParam("$now", now); update.AddParam("$updated", string.IsNullOrWhiteSpace(m.UpdatedAt) ? now : m.UpdatedAt);
                update.AddParam("$uuid", m.SyncUuid ?? "");
                update.ExecuteNonQuery();
            }
            else
            {
                const string uuidExpr = "lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6)))";
                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = $"""
                    INSERT INTO members(code,name,phone,email,address,points,total_spend,is_active,note,created_at,updated_at,credit_limit,sync_uuid)
                    VALUES($c,$n,$p,$e,$a,$pts,$spend,$active,$note,$now,$updated,$limit,{uuidExpr})
                    """;
                insert.AddParam("$c", m.Code.Trim()); insert.AddParam("$n", m.Name.Trim()); insert.AddParam("$p", m.Phone.Trim());
                insert.AddParam("$e", m.Email.Trim()); insert.AddParam("$a", m.Address.Trim()); insert.AddParam("$pts", m.Points);
                insert.AddParam("$spend", m.TotalSpend); insert.AddParam("$active", m.IsActive ? 1 : 0);
                insert.AddParam("$note", m.Note.Trim()); insert.AddParam("$now", now); insert.AddParam("$limit", m.CreditLimit);
                insert.AddParam("$updated", string.IsNullOrWhiteSpace(m.UpdatedAt) ? now : m.UpdatedAt);
                insert.ExecuteNonQuery();
                using var idCmd = conn.CreateCommand();
                idCmd.Transaction = tx; idCmd.CommandText = "SELECT last_insert_rowid()";
                id = Convert.ToInt64(idCmd.ExecuteScalar());
                using var history = conn.CreateCommand();
                history.Transaction = tx;
                history.CommandText = "INSERT INTO member_point_history(member_id,earned,redeemed,balance,kind,reference,created_at) VALUES($id,$p,0,$p,'Saldo awal sinkronisasi',$ref,$now)";
                history.AddParam("$id", id.Value); history.AddParam("$p", m.Points); history.AddParam("$ref", m.Code.Trim()); history.AddParam("$now", now);
                history.ExecuteNonQuery();
            }
            // Selaraskan saldo kasbon lokal ke nilai host lewat entri koreksi.
            long localBalance;
            using (var read = conn.CreateCommand())
            {
                read.Transaction = tx;
                read.CommandText = "SELECT COALESCE(SUM(amount),0) FROM member_credit_entries WHERE member_id=$id";
                read.AddParam("$id", id.Value);
                localBalance = Convert.ToInt64(read.ExecuteScalar());
            }
            var diff = m.CreditBalance - localBalance;
            if (diff != 0)
            {
                using var adjust = conn.CreateCommand();
                adjust.Transaction = tx;
                adjust.CommandText = """
                    INSERT INTO member_credit_entries(member_id,kind,amount,method,reference,note,created_at,operator_name)
                    VALUES($id,'Koreksi',$amount,'LAN','Sinkronisasi LAN','Penyesuaian saldo kasbon dari host',$now,'Sinkronisasi LAN')
                    """;
                adjust.AddParam("$id", id.Value); adjust.AddParam("$amount", diff); adjust.AddParam("$now", now);
                adjust.ExecuteNonQuery();
            }
        }
        foreach (var v in catalog.Vouchers)
        {
            if (string.IsNullOrWhiteSpace(v.Code)) continue;
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO vouchers(code,name,kind,value,min_purchase,max_discount,starts_at,ends_at,active,usage_limit,used_count,member_only,sync_uuid,created_at,updated_at)
                VALUES($c,$n,$k,$v,$min,$max,$s,$e,$a,$l,$used,$m,$uuid,$now,$updated)
                ON CONFLICT(code) DO UPDATE SET name=excluded.name, kind=excluded.kind, value=excluded.value,
                    min_purchase=excluded.min_purchase, max_discount=excluded.max_discount, starts_at=excluded.starts_at,
                    ends_at=excluded.ends_at, active=excluded.active, usage_limit=excluded.usage_limit,
                    used_count=excluded.used_count, member_only=excluded.member_only, updated_at=excluded.updated_at,
                    sync_uuid=CASE WHEN excluded.sync_uuid<>'' THEN excluded.sync_uuid ELSE vouchers.sync_uuid END
                """;
            cmd.AddParam("$c", v.Code.Trim().ToUpperInvariant()); cmd.AddParam("$n", v.Name); cmd.AddParam("$k", v.Kind);
            cmd.AddParam("$v", v.Value); cmd.AddParam("$min", v.MinPurchase); cmd.AddParam("$max", v.MaxDiscount);
            cmd.AddParam("$s", v.StartsAt); cmd.AddParam("$e", v.EndsAt); cmd.AddParam("$a", v.Active ? 1 : 0);
            cmd.AddParam("$l", v.UsageLimit); cmd.AddParam("$used", v.UsedCount); cmd.AddParam("$m", v.MemberOnly ? 1 : 0);
            cmd.AddParam("$now", now);
            cmd.AddParam("$updated", string.IsNullOrWhiteSpace(v.UpdatedAt) ? now : v.UpdatedAt);
            cmd.AddParam("$uuid", v.SyncUuid ?? "");
            cmd.ExecuteNonQuery();
        }
        foreach (var g in catalog.GiftCards)
        {
            if (string.IsNullOrWhiteSpace(g.Code)) continue;
            var keepLocal = !string.IsNullOrWhiteSpace(g.SyncUuid) && pendingGiftUuids.Contains(g.SyncUuid);
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO gift_cards(code,initial_balance,balance,active,expires_at,sync_uuid,created_at,updated_at)
                VALUES($c,$init,$b,$a,$exp,$uuid,$now,$updated)
                ON CONFLICT(code) DO UPDATE SET
                    balance=CASE WHEN $keep=1 THEN gift_cards.balance ELSE excluded.balance END,
                    active=CASE WHEN $keep=1 THEN gift_cards.active ELSE excluded.active END,
                    expires_at=CASE WHEN $keep=1 THEN gift_cards.expires_at ELSE excluded.expires_at END,
                    updated_at=CASE WHEN $keep=1 THEN gift_cards.updated_at ELSE excluded.updated_at END,
                    sync_uuid=CASE WHEN excluded.sync_uuid<>'' THEN excluded.sync_uuid ELSE gift_cards.sync_uuid END
                """;
            cmd.AddParam("$c", g.Code.Trim().ToUpperInvariant()); cmd.AddParam("$b", g.Balance);
            cmd.AddParam("$init", g.InitialBalance > 0 ? g.InitialBalance : g.Balance);
            cmd.AddParam("$a", g.Active ? 1 : 0); cmd.AddParam("$exp", g.ExpiresAt); cmd.AddParam("$now", now);
            cmd.AddParam("$updated", string.IsNullOrWhiteSpace(g.UpdatedAt) ? now : g.UpdatedAt);
            cmd.AddParam("$uuid", g.SyncUuid ?? "");
            cmd.AddParam("$keep", keepLocal ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
        foreach (var l in catalog.Locations)
        {
            if (string.IsNullOrWhiteSpace(l.Code)) continue;
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO stock_locations(code,name,is_default,active,created_at,kind)
                VALUES($c,$n,0,1,$now,$k)
                ON CONFLICT(code) DO UPDATE SET name=excluded.name, kind=excluded.kind
                """;
            cmd.AddParam("$c", l.Code.Trim().ToUpperInvariant()); cmd.AddParam("$n", l.Name); cmd.AddParam("$now", now);
            cmd.AddParam("$k", l.Kind == "gudang" ? "gudang" : "outlet");
            cmd.ExecuteNonQuery();
        }
        foreach (var o in catalog.Outlets)
        {
            if (string.IsNullOrWhiteSpace(o.Code)) continue;
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO outlets(code,name,address,phone,is_default,active,created_at)
                VALUES($c,$n,$a,$p,0,$active,$now)
                ON CONFLICT(code) DO UPDATE SET name=excluded.name, address=excluded.address, phone=excluded.phone,
                    active=excluded.active
                """;
            cmd.AddParam("$c", o.Code.Trim().ToUpperInvariant()); cmd.AddParam("$n", o.Name);
            cmd.AddParam("$a", o.Address ?? ""); cmd.AddParam("$p", o.Phone ?? "");
            cmd.AddParam("$active", o.Active ? 1 : 0); cmd.AddParam("$now", now);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Urutan perubahan terakhir untuk snapshot katalog host.</summary>
    public static long CurrentChangeSeq(SqliteConnection conn, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COALESCE(MAX(seq),0) FROM sync_change_log";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }
}
