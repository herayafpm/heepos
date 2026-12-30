using System.IO;
using System.Text.Json;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Services;

/// <summary>
/// Paket sinkronisasi lokal terenkripsi (AES-256-GCM kontainer backup) untuk bertukar
/// master data lewat folder bersama, USB, atau network share tanpa server.
/// </summary>
public sealed class SyncPackageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    public sealed class Package
    {
        public int FormatVersion { get; set; } = 1;
        public DateTime CreatedAt { get; set; }
        public string DeviceId { get; set; } = "";
        public List<PackageProduct> Products { get; set; } = new();
        public List<PackageMember> Members { get; set; } = new();
        public List<PackageSupplier> Suppliers { get; set; } = new();
        public List<Voucher> Vouchers { get; set; } = new();
        public List<PackageGiftCard> GiftCards { get; set; } = new();
    }

    public sealed class PackageProduct
    {
        public string Barcode { get; set; } = "";
        public string Name { get; set; } = "";
        public string Category { get; set; } = "";
        public string Unit { get; set; } = "pcs";
        public long CostPrice { get; set; }
        public long SellPrice { get; set; }
        public long Stock { get; set; }
        public long MinStock { get; set; }
        public bool TrackExpiry { get; set; }
        public bool IsFavorite { get; set; }
        public bool IsStockless { get; set; }
        public string ScalePlu { get; set; } = "";
    }

    public sealed class PackageMember
    {
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string Phone { get; set; } = "";
        public string Email { get; set; } = "";
        public string Address { get; set; } = "";
        public string Note { get; set; } = "";
        public long CreditLimit { get; set; }
    }

    public sealed class PackageSupplier
    {
        public string Name { get; set; } = "";
        public string Phone { get; set; } = "";
        public string Address { get; set; } = "";
        public string Note { get; set; } = "";
    }

    public sealed class PackageGiftCard
    {
        public string Code { get; set; } = "";
        public long Balance { get; set; }
        public long InitialBalance { get; set; }
        public bool Active { get; set; } = true;
        public DateTime? ExpiresAt { get; set; }
    }

    public SyncPackageSummary Export(string targetPath, DateTime? since = null)
    {
        var package = BuildPackage(since);
        var json = JsonSerializer.SerializeToUtf8Bytes(package, JsonOptions);
        BackupCrypto.EncryptBytesToFile(json, targetPath);
        var summary = Summarize(package);
        new SettingsRepository().AddAudit("sync.package.export",
            $"{Path.GetFileName(targetPath)}: {package.Products.Count} produk, {package.Members.Count} member" +
            (since.HasValue ? $" (delta sejak {since.Value:yyyy-MM-dd HH:mm})" : ""));
        return summary;
    }

    public SyncPackageSummary Import(string sourcePath)
    {
        OperatorSession.RequireManager();
        var bytes = BackupCrypto.DecryptFileToBytes(sourcePath);
        var package = JsonSerializer.Deserialize<Package>(bytes, JsonOptions)
            ?? throw new InvalidOperationException("Paket sinkronisasi tidak berisi data.");
        if (package.FormatVersion != 1) throw new InvalidOperationException("Versi paket sinkronisasi tidak didukung.");
        ValidatePackage(package);
        Apply(package);
        var summary = Summarize(package);
        new SettingsRepository().AddAudit("sync.package.import", $"{Path.GetFileName(sourcePath)}: {package.Products.Count} produk, {package.Members.Count} member");
        return summary;
    }

    private static void ValidatePackage(Package package)
    {
        foreach (var p in package.Products)
        {
            if (string.IsNullOrWhiteSpace(p.Barcode) || string.IsNullOrWhiteSpace(p.Name)) continue;
            if (p.SellPrice <= 0 || p.CostPrice < 0 || p.Stock < 0 || p.MinStock < 0)
                throw new InvalidOperationException($"Paket berisi nilai produk tidak valid: {p.Barcode}.");
            if (p.IsStockless && p.Stock != 0)
                throw new InvalidOperationException($"Produk non-stok tidak boleh memiliki stok: {p.Barcode}.");
            if (p.ScalePlu.Length > 20 || (p.ScalePlu.Length > 0 && !p.ScalePlu.All(char.IsDigit)))
                throw new InvalidOperationException($"PLU timbangan produk tidak valid: {p.Barcode}.");
        }
        foreach (var m in package.Members)
        {
            if (string.IsNullOrWhiteSpace(m.Name)) continue;
            if (m.CreditLimit < 0)
                throw new InvalidOperationException($"Batas kasbon member tidak valid: {m.Name}.");
            if (m.Phone.Length > 0 && (m.Phone.Trim().Length < 6 || m.Phone.Contains('\n') || m.Phone.Contains('\r')))
                throw new InvalidOperationException($"Telepon member tidak valid: {m.Name}.");
        }
        foreach (var v in package.Vouchers)
        {
            if (string.IsNullOrWhiteSpace(v.Code)) continue;
            if (v.Value < 0 || v.MinPurchase < 0 || v.MaxDiscount < 0 || v.UsageLimit < 0)
                throw new InvalidOperationException($"Nilai voucher tidak valid: {v.Code}.");
        }
        foreach (var g in package.GiftCards)
        {
            if (string.IsNullOrWhiteSpace(g.Code)) continue;
            if (g.Balance < 0 || g.InitialBalance < 0)
                throw new InvalidOperationException($"Saldo gift card tidak valid: {g.Code}.");
        }
    }

    private static Package BuildPackage(DateTime? since)
    {
        using var conn = Db.Open();
        var sinceIso = since.HasValue ? Db.Iso(since.Value) : "";
        var package = new Package
        {
            CreatedAt = DateTime.Now,
            DeviceId = SyncRepository.DeviceId(conn)
        };
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT barcode,name,category,unit,cost_price,sell_price,stock,min_stock,track_expiry,is_favorite,is_stockless,COALESCE(scale_plu,'') FROM products WHERE is_active=1 AND ($since='' OR updated_at>=$since) ORDER BY barcode";
            cmd.AddParam("$since", sinceIso);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                package.Products.Add(new PackageProduct
                {
                    Barcode = r.GetString(0), Name = r.GetString(1), Category = r.GetString(2), Unit = r.GetString(3),
                    CostPrice = r.GetInt64(4), SellPrice = r.GetInt64(5), Stock = r.GetInt64(6), MinStock = r.GetInt64(7),
                    TrackExpiry = r.GetInt64(8) != 0, IsFavorite = r.GetInt64(9) != 0, IsStockless = r.GetInt64(10) != 0,
                    ScalePlu = r.GetString(11)
                });
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT code,name,phone,email,address,note,credit_limit FROM members WHERE is_active=1 AND ($since='' OR updated_at>=$since) ORDER BY code";
            cmd.AddParam("$since", sinceIso);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                package.Members.Add(new PackageMember
                {
                    Code = r.GetString(0), Name = r.GetString(1), Phone = r.GetString(2), Email = r.GetString(3),
                    Address = r.GetString(4), Note = r.GetString(5), CreditLimit = r.GetInt64(6)
                });
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name,phone,address,note FROM suppliers WHERE is_active=1 AND ($since='' OR updated_at>=$since) ORDER BY name";
            cmd.AddParam("$since", sinceIso);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                package.Suppliers.Add(new PackageSupplier
                {
                    Name = r.GetString(0), Phone = r.GetString(1), Address = r.GetString(2), Note = r.GetString(3)
                });
        }
        var voucherCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var giftCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (sinceIso.Length > 0)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT code FROM vouchers WHERE updated_at>=$since";
                cmd.AddParam("$since", sinceIso);
                using var r = cmd.ExecuteReader();
                while (r.Read()) voucherCodes.Add(r.GetString(0));
            }
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT code FROM gift_cards WHERE updated_at>=$since";
                cmd.AddParam("$since", sinceIso);
                using var r = cmd.ExecuteReader();
                while (r.Read()) giftCodes.Add(r.GetString(0));
            }
        }
        package.Vouchers = new VoucherRepository().GetAll(includeInactive: true)
            .Where(v => sinceIso.Length == 0 || voucherCodes.Contains(v.Code)).ToList();
        package.GiftCards = new GiftCardRepository().GetAll()
            .Where(g => sinceIso.Length == 0 || giftCodes.Contains(g.Code))
            .Select(g => new PackageGiftCard
            {
                Code = g.Code, Balance = g.Balance, InitialBalance = g.InitialBalance,
                Active = g.Active, ExpiresAt = g.ExpiresAt
            }).ToList();
        return package;
    }

    private static void Apply(Package package)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        OperatorSession.ValidateManager(conn, tx);
        var now = Db.Iso(DateTime.Now);
        foreach (var p in package.Products)
        {
            if (string.IsNullOrWhiteSpace(p.Barcode) || string.IsNullOrWhiteSpace(p.Name)) continue;
            using var exists = conn.CreateCommand();
            exists.Transaction = tx;
            exists.CommandText = "SELECT id FROM products WHERE barcode=$b";
            exists.AddParam("$b", p.Barcode.Trim());
            var existing = exists.ExecuteScalar();
            if (existing is not null)
            {
                using var update = conn.CreateCommand();
                update.Transaction = tx;
                update.CommandText = """
                    UPDATE products SET name=$n, category=$c, unit=$u, cost_price=$cost, sell_price=$sell,
                        min_stock=$min, track_expiry=$track, is_favorite=$fav, is_stockless=$sl,
                        scale_plu=$plu, updated_at=$now
                    WHERE id=$id
                    """;
                update.AddParam("$n", p.Name.Trim()); update.AddParam("$c", p.Category.Trim());
                update.AddParam("$u", string.IsNullOrWhiteSpace(p.Unit) ? "pcs" : p.Unit.Trim());
                update.AddParam("$cost", p.CostPrice); update.AddParam("$sell", p.SellPrice);
                update.AddParam("$min", p.MinStock); update.AddParam("$track", p.TrackExpiry ? 1 : 0);
                update.AddParam("$fav", p.IsFavorite ? 1 : 0);
                update.AddParam("$sl", p.IsStockless ? 1 : 0); update.AddParam("$plu", p.ScalePlu.Trim());
                update.AddParam("$now", now);
                update.AddParam("$id", Convert.ToInt64(existing));
                update.ExecuteNonQuery();
            }
            else
            {
                var product = new Product
                {
                    Barcode = p.Barcode.Trim(), Name = p.Name.Trim(), Category = p.Category.Trim(),
                    Unit = string.IsNullOrWhiteSpace(p.Unit) ? "pcs" : p.Unit.Trim(),
                    CostPrice = p.CostPrice, SellPrice = p.SellPrice, Stock = p.Stock, MinStock = p.MinStock,
                    TrackExpiry = p.TrackExpiry, IsFavorite = p.IsFavorite, IsStockless = p.IsStockless,
                    ScalePlu = p.ScalePlu
                };
                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO products(barcode,scale_plu,name,category,unit,cost_price,sell_price,stock,min_stock,
                        track_expiry,is_active,created_at,updated_at,is_favorite,is_stockless,sync_uuid)
                    VALUES($b,$plu,$n,$c,$u,$cost,$sell,$stock,$min,$track,1,$now,$now,$fav,$sl,$uuid)
                    """;
                insert.AddParam("$b", product.Barcode); insert.AddParam("$plu", product.ScalePlu);
                insert.AddParam("$n", product.Name); insert.AddParam("$c", product.Category);
                insert.AddParam("$u", product.Unit); insert.AddParam("$cost", product.CostPrice);
                insert.AddParam("$sell", product.SellPrice); insert.AddParam("$stock", product.Stock);
                insert.AddParam("$min", product.MinStock); insert.AddParam("$track", product.TrackExpiry ? 1 : 0);
                insert.AddParam("$fav", product.IsFavorite ? 1 : 0); insert.AddParam("$sl", product.IsStockless ? 1 : 0);
                insert.AddParam("$uuid", SyncIds.NewUuid()); insert.AddParam("$now", now);
                insert.ExecuteNonQuery();
                var id = Convert.ToInt64(Scalar(conn, tx, "SELECT last_insert_rowid()"));
                if (product.Stock > 0 && !product.IsStockless)
                {
                    ProductRepository.InsertMovement(conn, id, product.Stock, "opening", "", product.CostPrice,
                        "Stok awal impor paket sync", tx);
                    StockBatchLedger.Add(conn, tx, id, product.Stock, product.CostPrice);
                }
            }
        }
        foreach (var m in package.Members)
        {
            if (string.IsNullOrWhiteSpace(m.Name)) continue;
            using var find = conn.CreateCommand();
            find.Transaction = tx;
            find.CommandText = "SELECT id FROM members WHERE (code<>'' AND code=$c COLLATE NOCASE) OR (phone<>'' AND phone=$p) LIMIT 1";
            find.AddParam("$c", m.Code.Trim()); find.AddParam("$p", m.Phone.Trim());
            var existing = find.ExecuteScalar();
            if (existing is not null)
            {
                using var update = conn.CreateCommand();
                update.Transaction = tx;
                update.CommandText = """
                    UPDATE members SET name=$n, phone=CASE WHEN $p<>'' THEN $p ELSE phone END,
                        code=CASE WHEN $c<>'' THEN $c ELSE code END,
                        email=$e, address=$a, note=$note, credit_limit=$limit, is_active=1, updated_at=$now
                    WHERE id=$id
                    """;
                update.AddParam("$id", Convert.ToInt64(existing)); update.AddParam("$n", m.Name.Trim());
                update.AddParam("$p", m.Phone.Trim()); update.AddParam("$c", m.Code.Trim().ToUpperInvariant());
                update.AddParam("$e", m.Email.Trim()); update.AddParam("$a", m.Address.Trim());
                update.AddParam("$note", m.Note.Trim()); update.AddParam("$limit", Math.Max(0, m.CreditLimit));
                update.AddParam("$now", now);
                update.ExecuteNonQuery();
            }
            else
            {
                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                const string uuidExpr = "lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6)))";
                insert.CommandText = $"""
                    INSERT INTO members(code,name,phone,email,address,points,total_spend,is_active,note,created_at,updated_at,credit_limit,sync_uuid)
                    VALUES(CASE WHEN $code='' THEN 'SYNC-'||substr(hex(randomblob(4)),1,8) ELSE $code END,$n,$p,$e,$a,0,0,1,$note,$now,$now,$limit,{uuidExpr})
                    """;
                insert.AddParam("$code", m.Code.Trim()); insert.AddParam("$n", m.Name.Trim());
                insert.AddParam("$p", m.Phone.Trim()); insert.AddParam("$e", m.Email.Trim());
                insert.AddParam("$a", m.Address.Trim()); insert.AddParam("$note", m.Note.Trim());
                insert.AddParam("$limit", Math.Max(0, m.CreditLimit)); insert.AddParam("$now", now);
                insert.ExecuteNonQuery();
            }
        }
        foreach (var s in package.Suppliers)
        {
            if (string.IsNullOrWhiteSpace(s.Name)) continue;
            using var exists = conn.CreateCommand();
            exists.Transaction = tx;
            exists.CommandText = "SELECT id FROM suppliers WHERE name=$n COLLATE NOCASE";
            exists.AddParam("$n", s.Name.Trim());
            var existing = exists.ExecuteScalar();
            if (existing is not null)
            {
                using var update = conn.CreateCommand();
                update.Transaction = tx;
                update.CommandText = "UPDATE suppliers SET phone=$p,address=$a,note=$note,updated_at=$now WHERE id=$id";
                update.AddParam("$id", Convert.ToInt64(existing)); update.AddParam("$p", s.Phone.Trim());
                update.AddParam("$a", s.Address.Trim()); update.AddParam("$note", s.Note.Trim()); update.AddParam("$now", now);
                update.ExecuteNonQuery();
            }
            else
            {
                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                const string uuidExpr = "lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6)))";
                insert.CommandText = $"""
                    INSERT INTO suppliers(name,phone,address,note,is_active,created_at,updated_at,sync_uuid)
                    VALUES($n,$p,$a,$note,1,$now,$now,{uuidExpr})
                    """;
                insert.AddParam("$n", s.Name.Trim()); insert.AddParam("$p", s.Phone.Trim());
                insert.AddParam("$a", s.Address.Trim()); insert.AddParam("$note", s.Note.Trim()); insert.AddParam("$now", now);
                insert.ExecuteNonQuery();
            }
        }
        foreach (var v in package.Vouchers)
        {
            using var exists = conn.CreateCommand();
            exists.Transaction = tx;
            exists.CommandText = "SELECT id FROM vouchers WHERE code=$c COLLATE NOCASE";
            exists.AddParam("$c", v.Code.Trim());
            var existing = exists.ExecuteScalar();
            if (existing is not null)
            {
                using var update = conn.CreateCommand();
                update.Transaction = tx;
                update.CommandText = "UPDATE vouchers SET name=$n,kind=$k,value=$v,min_purchase=$min,max_discount=$max,starts_at=$s,ends_at=$e,active=$a,usage_limit=$l,member_only=$m,updated_at=$now WHERE id=$id";
                update.AddParam("$id", Convert.ToInt64(existing)); update.AddParam("$n", v.Name);
                update.AddParam("$k", v.Kind); update.AddParam("$v", v.Value); update.AddParam("$min", v.MinPurchase);
                update.AddParam("$max", v.MaxDiscount); update.AddParam("$s", v.StartsAt.ToString("yyyy-MM-dd"));
                update.AddParam("$e", v.EndsAt.ToString("yyyy-MM-dd")); update.AddParam("$a", v.Active ? 1 : 0);
                update.AddParam("$l", v.UsageLimit); update.AddParam("$m", v.MemberOnly ? 1 : 0); update.AddParam("$now", now);
                update.ExecuteNonQuery();
            }
            else
            {
                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                const string uuidExpr = "lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6)))";
                insert.CommandText = $"""
                    INSERT INTO vouchers(code,name,kind,value,min_purchase,max_discount,starts_at,ends_at,active,usage_limit,used_count,member_only,sync_uuid,created_at,updated_at)
                    VALUES($c,$n,$k,$v,$min,$max,$s,$e,$a,$l,0,$m,{uuidExpr},$now,$now)
                    """;
                insert.AddParam("$c", v.Code.Trim().ToUpperInvariant()); insert.AddParam("$n", v.Name);
                insert.AddParam("$k", v.Kind); insert.AddParam("$v", v.Value); insert.AddParam("$min", v.MinPurchase);
                insert.AddParam("$max", v.MaxDiscount); insert.AddParam("$s", v.StartsAt.ToString("yyyy-MM-dd"));
                insert.AddParam("$e", v.EndsAt.ToString("yyyy-MM-dd")); insert.AddParam("$a", v.Active ? 1 : 0);
                insert.AddParam("$l", v.UsageLimit); insert.AddParam("$m", v.MemberOnly ? 1 : 0); insert.AddParam("$now", now);
                insert.ExecuteNonQuery();
            }
        }
        foreach (var g in package.GiftCards)
        {
            if (string.IsNullOrWhiteSpace(g.Code)) continue;
            var code = g.Code.Trim().ToUpperInvariant();
            var initial = Math.Max(0, g.InitialBalance > 0 ? g.InitialBalance : g.Balance);
            var balance = Math.Max(0, g.Balance);
            var expires = g.ExpiresAt.HasValue ? g.ExpiresAt.Value.ToString("yyyy-MM-dd") : null;
            long? existingId = null;
            long existingBalance = 0;
            using (var exists = conn.CreateCommand())
            {
                exists.Transaction = tx;
                exists.CommandText = "SELECT id,balance FROM gift_cards WHERE code=$c COLLATE NOCASE";
                exists.AddParam("$c", code);
                using var r = exists.ExecuteReader();
                if (r.Read()) { existingId = r.GetInt64(0); existingBalance = r.GetInt64(1); }
            }
            if (existingId is null)
            {
                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                const string uuidExpr = "lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6)))";
                insert.CommandText = $"""
                    INSERT INTO gift_cards(code,initial_balance,balance,active,expires_at,sync_uuid,created_at,updated_at)
                    VALUES($c,$init,$b,$a,$exp,{uuidExpr},$now,$now)
                    """;
                insert.AddParam("$c", code); insert.AddParam("$init", initial); insert.AddParam("$b", balance);
                insert.AddParam("$a", g.Active ? 1 : 0); insert.AddParam("$exp", expires); insert.AddParam("$now", now);
                insert.ExecuteNonQuery();
                var id = Convert.ToInt64(Scalar(conn, tx, "SELECT last_insert_rowid()"));
                if (balance > 0) AddGiftCardTransaction(conn, tx, id, balance, "topup", "Saldo awal impor", now);
            }
            else
            {
                using var update = conn.CreateCommand();
                update.Transaction = tx;
                update.CommandText = """
                    UPDATE gift_cards SET initial_balance=$init, balance=$b, active=$a, expires_at=$exp, updated_at=$now
                    WHERE id=$id
                    """;
                update.AddParam("$init", initial); update.AddParam("$b", balance);
                update.AddParam("$a", g.Active ? 1 : 0); update.AddParam("$exp", expires); update.AddParam("$now", now);
                update.AddParam("$id", existingId.Value);
                update.ExecuteNonQuery();
                var delta = balance - existingBalance;
                if (delta != 0) AddGiftCardTransaction(conn, tx, existingId.Value, delta, "adjust", "Impor paket sync", now);
            }
        }
        AuditLog.Write(conn, tx, "sync.package.import", $"{package.Products.Count} produk, {package.Members.Count} member, {package.Suppliers.Count} pemasok");
        tx.Commit();
    }

    private static object? Scalar(Microsoft.Data.Sqlite.SqliteConnection conn, Microsoft.Data.Sqlite.SqliteTransaction tx, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx; cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static void AddGiftCardTransaction(Microsoft.Data.Sqlite.SqliteConnection conn,
        Microsoft.Data.Sqlite.SqliteTransaction tx, long giftCardId, long amount, string kind, string note, string now)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO gift_card_transactions(gift_card_id, sale_id, amount, kind, note, created_at)
            VALUES($id, NULL, $amount, $kind, $note, $now)
            """;
        cmd.AddParam("$id", giftCardId); cmd.AddParam("$amount", amount);
        cmd.AddParam("$kind", kind); cmd.AddParam("$note", note); cmd.AddParam("$now", now);
        cmd.ExecuteNonQuery();
    }

    private static SyncPackageSummary Summarize(Package package) => new()
    {
        Products = package.Products.Count, Members = package.Members.Count, Suppliers = package.Suppliers.Count,
        Vouchers = package.Vouchers.Count, GiftCards = package.GiftCards.Count,
        CreatedAt = package.CreatedAt, DeviceId = package.DeviceId
    };
}
