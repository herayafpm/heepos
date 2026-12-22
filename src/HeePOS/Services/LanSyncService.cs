using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;

namespace HeePOS.Services;

/// <summary>
/// Klien sinkronisasi LAN lokal-first: terminal menyimpan transaksi lokal di outbox,
/// mengirim penjualan ke host, lalu menarik katalog terbaru dari host. Semua komunikasi
/// memakai bingkai JSON AES-256-GCM dengan kode pasangan host.
/// </summary>
public sealed class LanSyncService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly SettingsRepository _settings;
    private readonly SyncRepository _sync = new();

    public LanSyncService(SettingsRepository settings) => _settings = settings;

    public static string EnsurePairCode(SettingsRepository settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.SyncPairCode)) return settings.SyncPairCode;
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var chars = new char[8];
        Span<byte> bytes = stackalloc byte[8];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        for (var i = 0; i < chars.Length; i++) chars[i] = alphabet[bytes[i] % alphabet.Length];
        var code = new string(chars);
        settings.SyncPairCode = code;
        return code;
    }

    public LanResponse SyncNow()
    {
        if (_settings.SyncMode != "terminal")
            throw new InvalidOperationException("Mode perangkat bukan Terminal. Atur mode di Pengaturan → Sinkronisasi.");
        var host = _settings.SyncHostAddress.Trim();
        if (host.Length == 0) throw new InvalidOperationException("Alamat host LAN belum diisi.");
        var pairCode = _settings.SyncPairCode.Trim();
        if (pairCode.Length == 0) throw new InvalidOperationException("Kode pasangan LAN belum diisi.");
        var device = _sync.EnsureDevice("terminal", _settings.SyncDeviceName);
        var pending = _sync.GetPendingOutbox(100);
        var sales = new List<LanSaleDto>();
        var pendingSales = new List<SyncOutboxEntry>();
        var saleRepo = new SaleRepository();
        foreach (var entry in pending.Where(e => e.Entity == "sale"))
        {
            if (!long.TryParse(entry.Payload, out var saleId)) continue;
            var sale = saleRepo.GetSale(saleId);
            if (sale is null)
            {
                _sync.MarkOutboxSent([entry.Seq]);
                continue;
            }
            var memberCode = MemberCode(sale.MemberId);
            sales.Add(LanSaleDto.FromSale(sale, memberCode));
            pendingSales.Add(entry);
        }
        var request = new LanRequest
        {
            Type = "sync", DeviceId = device.Id, DeviceName = _settings.SyncDeviceName,
            Token = _settings.SyncToken, SinceSeq = _settings.SyncLastHostSeq, Sales = sales
        };
        var response = SendRequest(host, pairCode, request, timeoutMs: 15000);
        if (!response.Ok)
        {
            _settings.SyncLastStatus = "Gagal: " + response.Error;
            throw new InvalidOperationException(response.Error);
        }
        if (!string.IsNullOrWhiteSpace(response.Token) && response.Token != _settings.SyncToken)
            _settings.SyncToken = response.Token;
        var accepted = new HashSet<string>(response.AcceptedSaleUuids, StringComparer.OrdinalIgnoreCase);
        var sentSeqs = pendingSales.Where(e => accepted.Contains(e.EntityUuid)).Select(e => e.Seq).ToList();
        if (sentSeqs.Count > 0) _sync.MarkOutboxSent(sentSeqs);
        foreach (var entry in pendingSales.Where(e => !accepted.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        if (response.Catalog is not null) ApplyCatalog(response.Catalog);
        _settings.SyncLastHostSeq = response.LastSeq;
        _settings.SyncLastSyncAt = DateTime.Now.ToString("O", CultureInfo.InvariantCulture);
        _settings.SyncLastStatus = $"Tersinkron {DateTime.Now:HH:mm:ss}" +
            (sales.Count > 0 ? $", {accepted.Count}/{sales.Count} penjualan terkirim" : ", katalog diperbarui") +
            (string.IsNullOrEmpty(response.Error) ? "" : $", catatan: {response.Error}");
        return response;
    }

    public LanResponse TestConnection()
    {
        var host = _settings.SyncHostAddress.Trim();
        if (host.Length == 0) throw new InvalidOperationException("Alamat host LAN belum diisi.");
        var response = SendRequest(host, _settings.SyncPairCode.Trim(),
            new LanRequest { Type = "ping", DeviceId = "", DeviceName = _settings.SyncDeviceName }, timeoutMs: 5000);
        if (!response.Ok) throw new InvalidOperationException(response.Error);
        return response;
    }

    public static LanResponse SendRequest(string hostAddress, string pairCode, LanRequest request, int timeoutMs = 10000)
    {
        var (host, port) = ParseHost(hostAddress, 47777);
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            using var client = new TcpClient();
            client.ConnectAsync(host, port, cts.Token).AsTask().GetAwaiter().GetResult();
            using var stream = client.GetStream();
            var key = LanCrypto.DeriveKey(pairCode);
            var json = JsonSerializer.Serialize(request);
            LanCrypto.SendAsync(stream, json, key, cts.Token).GetAwaiter().GetResult();
            var reply = LanCrypto.ReceiveAsync(stream, key, cts.Token).GetAwaiter().GetResult();
            return JsonSerializer.Deserialize<LanResponse>(reply, JsonOptions)
                   ?? throw new InvalidOperationException("Balasan host kosong.");
        }
        catch (OperationCanceledException) { throw new InvalidOperationException("Host LAN tidak merespons (timeout). Periksa alamat, port, firewall, dan host aktif."); }
        catch (SocketException ex) { throw new InvalidOperationException("Tidak dapat terhubung ke host LAN: " + ex.Message); }
        catch (InvalidDataException ex) { throw new InvalidOperationException(ex.Message); }
        catch (EndOfStreamException) { throw new InvalidOperationException("Host menolak pesan: kode pasangan salah atau koneksi ditutup."); }
        catch (IOException ex) { throw new InvalidOperationException("Komunikasi LAN gagal: " + ex.Message); }
    }

    private static (string Host, int Port) ParseHost(string address, int defaultPort)
    {
        address = address.Trim();
        if (address.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) address = address[7..];
        if (address.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) address = address[8..];
        address = address.TrimEnd('/');
        var colon = address.LastIndexOf(':');
        if (colon > 0 && int.TryParse(address[(colon + 1)..], out var port) && port is > 0 and <= 65535)
            return (address[..colon], port);
        return (address, defaultPort);
    }

    private string MemberCode(long? memberId)
    {
        if (!memberId.HasValue) return "";
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT code FROM members WHERE id=$id";
        cmd.AddParam("$id", memberId.Value);
        return cmd.ExecuteScalar() as string ?? "";
    }

    // ---------------- Host: katalog & penerapan penjualan ----------------

    public static LanCatalogDto BuildCatalog()
    {
        using var conn = Db.Open();
        var catalog = new LanCatalogDto();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT barcode,name,category,unit,COALESCE(scale_plu,''),cost_price,sell_price,stock,min_stock,
                       track_expiry,is_active,is_favorite,is_stockless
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
                    IsActive = r.GetInt64(10) != 0, IsFavorite = r.GetInt64(11) != 0, IsStockless = r.GetInt64(12) != 0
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
                       COALESCE((SELECT SUM(c.amount) FROM member_credit_entries c WHERE c.member_id=m.id),0)
                FROM members m ORDER BY m.id
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                catalog.Members.Add(new LanMemberDto
                {
                    Code = r.GetString(0), Name = r.GetString(1), Phone = r.GetString(2), Email = r.GetString(3),
                    Address = r.GetString(4), Note = r.GetString(5), Points = r.GetInt64(6), TotalSpend = r.GetInt64(7),
                    CreditLimit = r.GetInt64(8), IsActive = r.GetInt64(9) != 0, CreditBalance = r.GetInt64(10)
                });
            }
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT code,name,kind,value,min_purchase,max_discount,starts_at,ends_at,active,usage_limit,used_count,member_only FROM vouchers ORDER BY id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                catalog.Vouchers.Add(new LanVoucherDto
                {
                    Code = r.GetString(0), Name = r.GetString(1), Kind = r.GetString(2), Value = r.GetInt64(3),
                    MinPurchase = r.GetInt64(4), MaxDiscount = r.GetInt64(5), StartsAt = r.GetString(6),
                    EndsAt = r.GetString(7), Active = r.GetInt64(8) != 0, UsageLimit = r.GetInt64(9),
                    UsedCount = r.GetInt64(10), MemberOnly = r.GetInt64(11) != 0
                });
            }
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT code,balance,active,expires_at FROM gift_cards ORDER BY id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                catalog.GiftCards.Add(new LanGiftCardDto
                {
                    Code = r.GetString(0), Balance = r.GetInt64(1), Active = r.GetInt64(2) != 0,
                    ExpiresAt = r.IsDBNull(3) ? null : r.GetString(3)
                });
            }
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT code,name,is_default FROM stock_locations WHERE active=1 ORDER BY is_default DESC, id";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                catalog.Locations.Add(new LanLocationDto { Code = r.GetString(0), Name = r.GetString(1), IsDefault = r.GetInt64(2) != 0 });
        }
        return catalog;
    }

    public static void ApplyCatalog(LanCatalogDto catalog)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        var now = Db.Iso(DateTime.Now);
        foreach (var p in catalog.Products)
        {
            if (string.IsNullOrWhiteSpace(p.Barcode) || string.IsNullOrWhiteSpace(p.Name)) continue;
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
                        is_stockless=$sl, updated_at=$now WHERE id=$id
                    """;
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
                    VALUES($b,$plu,$n,$c,$u,$cost,$sell,$stock,$min,$track,$active,$now,$now,$fav,$sl,$uuid)
                    """;
                insert.AddParam("$b", p.Barcode.Trim()); insert.AddParam("$plu", p.ScalePlu.Trim());
                insert.AddParam("$n", p.Name.Trim()); insert.AddParam("$c", p.Category.Trim());
                insert.AddParam("$u", string.IsNullOrWhiteSpace(p.Unit) ? "pcs" : p.Unit.Trim());
                insert.AddParam("$cost", p.CostPrice); insert.AddParam("$sell", p.SellPrice);
                insert.AddParam("$stock", p.Stock); insert.AddParam("$min", p.MinStock);
                insert.AddParam("$track", p.TrackExpiry ? 1 : 0); insert.AddParam("$active", p.IsActive ? 1 : 0);
                insert.AddParam("$fav", p.IsFavorite ? 1 : 0); insert.AddParam("$sl", p.IsStockless ? 1 : 0);
                insert.AddParam("$uuid", SyncIds.NewUuid()); insert.AddParam("$now", now);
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
                        total_spend=$spend,credit_limit=$limit,is_active=$active,updated_at=$now WHERE id=$id
                    """;
                update.AddParam("$id", id.Value); update.AddParam("$c", m.Code.Trim()); update.AddParam("$n", m.Name.Trim());
                update.AddParam("$p", m.Phone.Trim()); update.AddParam("$e", m.Email.Trim()); update.AddParam("$a", m.Address.Trim());
                update.AddParam("$note", m.Note.Trim()); update.AddParam("$pts", m.Points); update.AddParam("$spend", m.TotalSpend);
                update.AddParam("$limit", m.CreditLimit); update.AddParam("$active", m.IsActive ? 1 : 0); update.AddParam("$now", now);
                update.ExecuteNonQuery();
            }
            else
            {
                const string uuidExpr = "lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6)))";
                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = $"""
                    INSERT INTO members(code,name,phone,email,address,points,total_spend,is_active,note,created_at,updated_at,credit_limit,sync_uuid)
                    VALUES($c,$n,$p,$e,$a,$pts,$spend,$active,$note,$now,$now,$limit,{uuidExpr})
                    """;
                insert.AddParam("$c", m.Code.Trim()); insert.AddParam("$n", m.Name.Trim()); insert.AddParam("$p", m.Phone.Trim());
                insert.AddParam("$e", m.Email.Trim()); insert.AddParam("$a", m.Address.Trim()); insert.AddParam("$pts", m.Points);
                insert.AddParam("$spend", m.TotalSpend); insert.AddParam("$active", m.IsActive ? 1 : 0);
                insert.AddParam("$note", m.Note.Trim()); insert.AddParam("$now", now); insert.AddParam("$limit", m.CreditLimit);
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
                VALUES($c,$n,$k,$v,$min,$max,$s,$e,$a,$l,$used,$m,'',$now,$now)
                ON CONFLICT(code) DO UPDATE SET name=excluded.name, kind=excluded.kind, value=excluded.value,
                    min_purchase=excluded.min_purchase, max_discount=excluded.max_discount, starts_at=excluded.starts_at,
                    ends_at=excluded.ends_at, active=excluded.active, usage_limit=excluded.usage_limit,
                    used_count=excluded.used_count, member_only=excluded.member_only, updated_at=excluded.updated_at
                """;
            cmd.AddParam("$c", v.Code.Trim().ToUpperInvariant()); cmd.AddParam("$n", v.Name); cmd.AddParam("$k", v.Kind);
            cmd.AddParam("$v", v.Value); cmd.AddParam("$min", v.MinPurchase); cmd.AddParam("$max", v.MaxDiscount);
            cmd.AddParam("$s", v.StartsAt); cmd.AddParam("$e", v.EndsAt); cmd.AddParam("$a", v.Active ? 1 : 0);
            cmd.AddParam("$l", v.UsageLimit); cmd.AddParam("$used", v.UsedCount); cmd.AddParam("$m", v.MemberOnly ? 1 : 0);
            cmd.AddParam("$now", now);
            cmd.ExecuteNonQuery();
        }
        foreach (var g in catalog.GiftCards)
        {
            if (string.IsNullOrWhiteSpace(g.Code)) continue;
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO gift_cards(code,initial_balance,balance,active,expires_at,sync_uuid,created_at,updated_at)
                VALUES($c,$b,$b,$a,$exp,'',$now,$now)
                ON CONFLICT(code) DO UPDATE SET balance=excluded.balance, active=excluded.active,
                    expires_at=excluded.expires_at, updated_at=excluded.updated_at
                """;
            cmd.AddParam("$c", g.Code.Trim().ToUpperInvariant()); cmd.AddParam("$b", g.Balance);
            cmd.AddParam("$a", g.Active ? 1 : 0); cmd.AddParam("$exp", g.ExpiresAt); cmd.AddParam("$now", now);
            cmd.ExecuteNonQuery();
        }
        foreach (var l in catalog.Locations)
        {
            if (string.IsNullOrWhiteSpace(l.Code)) continue;
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO stock_locations(code,name,is_default,active,created_at)
                VALUES($c,$n,0,1,$now)
                ON CONFLICT(code) DO UPDATE SET name=excluded.name
                """;
            cmd.AddParam("$c", l.Code.Trim().ToUpperInvariant()); cmd.AddParam("$n", l.Name); cmd.AddParam("$now", now);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public static bool SaleExists(SqliteConnection conn, SqliteTransaction tx, string syncUuid)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COUNT(*) FROM sales WHERE sync_uuid=$u";
        cmd.AddParam("$u", syncUuid);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>Menerapkan satu penjualan terminal ke database host secara idempoten berdasarkan sync_uuid.</summary>
    public static bool ApplyRemoteSale(SqliteConnection conn, SqliteTransaction tx, LanSaleDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Penjualan sinkronisasi tanpa UUID.");
        if (SaleExists(conn, tx, dto.SyncUuid)) return false;
        if (dto.Items.Count == 0) throw new InvalidOperationException($"Penjualan {dto.Number} tidak memiliki item.");

        var now = Db.Iso(DateTime.Now);
        var created = dto.CreatedAt == default ? DateTime.Now : dto.CreatedAt;
        var number = string.IsNullOrWhiteSpace(dto.Number) ? "INV-SYNC-" + dto.SyncUuid[..8].ToUpperInvariant() : dto.Number.Trim();
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM sales WHERE number=$n";
            check.AddParam("$n", number);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0)
                number = number + "-" + dto.SyncUuid[..4].ToUpperInvariant();
        }

        long? memberId = null;
        if (!string.IsNullOrWhiteSpace(dto.MemberCode))
        {
            using var findMember = conn.CreateCommand();
            findMember.Transaction = tx;
            findMember.CommandText = "SELECT id FROM members WHERE code=$c COLLATE NOCASE LIMIT 1";
            findMember.AddParam("$c", dto.MemberCode.Trim());
            if (findMember.ExecuteScalar() is long id) memberId = id;
        }

        using (var sale = conn.CreateCommand())
        {
            sale.Transaction = tx;
            sale.CommandText = """
                INSERT INTO sales(number,created_at,subtotal,item_discount_total,transaction_discount,member_discount,
                    discount_label,tax_rate,tax_included,tax_amount,total,paid_amount,change_amount,payment_method,
                    payment_detail,cost_total,status,note,member_id,member_name,points_earned,points_redeemed,
                    shift_id,operator_id,operator_name,rounding,voucher_code,voucher_discount,gift_card_amount,
                    tier_discount,sync_uuid)
                VALUES($number,$created,$subtotal,$itemDiscount,$trxDiscount,$memberDiscount,$discountLabel,$taxRate,
                    $taxIncluded,$taxAmount,$total,$paid,$change,$method,$detail,$cost,'Completed',$note,$member,
                    $memberName,$pointsEarned,$pointsRedeemed,NULL,NULL,$operatorName,$rounding,$voucherCode,
                    $voucherDiscount,$giftCardAmount,$tierDiscount,$syncUuid)
                """;
            sale.AddParam("$number", number); sale.AddParam("$created", Db.Iso(created));
            sale.AddParam("$subtotal", dto.Subtotal); sale.AddParam("$itemDiscount", dto.ItemDiscountTotal);
            sale.AddParam("$trxDiscount", dto.TransactionDiscount); sale.AddParam("$memberDiscount", dto.MemberDiscount);
            sale.AddParam("$discountLabel", dto.DiscountLabel ?? ""); sale.AddParam("$taxRate", string.IsNullOrWhiteSpace(dto.TaxRate) ? "0" : dto.TaxRate);
            sale.AddParam("$taxIncluded", dto.TaxIncluded ? 1 : 0); sale.AddParam("$taxAmount", dto.TaxAmount);
            sale.AddParam("$total", dto.Total); sale.AddParam("$paid", dto.PaidAmount); sale.AddParam("$change", dto.ChangeAmount);
            sale.AddParam("$method", dto.PaymentMethod); sale.AddParam("$detail", dto.PaymentDetail ?? "");
            sale.AddParam("$cost", dto.CostTotal); sale.AddParam("$note", dto.Note ?? "");
            sale.AddParam("$member", memberId); sale.AddParam("$memberName", dto.MemberName ?? "");
            sale.AddParam("$pointsEarned", dto.PointsEarned); sale.AddParam("$pointsRedeemed", dto.PointsRedeemed);
            sale.AddParam("$operatorName", dto.OperatorName ?? ""); sale.AddParam("$rounding", dto.Rounding);
            sale.AddParam("$voucherCode", dto.VoucherCode ?? ""); sale.AddParam("$voucherDiscount", dto.VoucherDiscount);
            sale.AddParam("$giftCardAmount", dto.GiftCardAmount); sale.AddParam("$tierDiscount", dto.TierDiscount);
            sale.AddParam("$syncUuid", dto.SyncUuid);
            sale.ExecuteNonQuery();
        }
        long saleId;
        using (var id = conn.CreateCommand()) { id.Transaction = tx; id.CommandText = "SELECT last_insert_rowid()"; saleId = Convert.ToInt64(id.ExecuteScalar()); }

        foreach (var item in dto.Items)
        {
            Product? product = null;
            using (var find = conn.CreateCommand())
            {
                find.Transaction = tx;
                find.CommandText = "SELECT * FROM products WHERE barcode=$b";
                find.AddParam("$b", item.Barcode.Trim());
                using var r = find.ExecuteReader();
                if (r.Read()) product = ProductRepository.Map(r);
            }
            if (product is null)
            {
                using var find = conn.CreateCommand();
                find.Transaction = tx;
                find.CommandText = "SELECT p.* FROM products p JOIN product_units u ON u.product_id=p.id WHERE u.barcode=$b LIMIT 1";
                find.AddParam("$b", item.Barcode.Trim());
                using var r = find.ExecuteReader();
                if (r.Read()) product = ProductRepository.Map(r);
            }
            if (product is null)
            {
                using var find = conn.CreateCommand();
                find.Transaction = tx;
                find.CommandText = "SELECT * FROM products WHERE name=$n COLLATE NOCASE LIMIT 1";
                find.AddParam("$n", item.Name.Trim());
                using var r = find.ExecuteReader();
                if (r.Read()) product = ProductRepository.Map(r);
            }
            if (product is null)
                throw new InvalidOperationException($"Produk \"{item.Name}\" ({item.Barcode}) tidak ditemukan di host.");
            long? unitId = null;
            var factor = item.UnitFactor < 1 ? 1 : item.UnitFactor;
            if (!string.IsNullOrWhiteSpace(item.UnitName) && !item.UnitName.Equals(product.Unit, StringComparison.OrdinalIgnoreCase))
            {
                using var unit = conn.CreateCommand();
                unit.Transaction = tx;
                unit.CommandText = "SELECT id FROM product_units WHERE product_id=$p AND name=$n COLLATE NOCASE LIMIT 1";
                unit.AddParam("$p", product.Id); unit.AddParam("$n", item.UnitName.Trim());
                if (unit.ExecuteScalar() is long unitValue) unitId = unitValue;
            }
            var stockless = item.IsStockless || product.IsStockless;
            using (var insert = conn.CreateCommand())
            {
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO sale_items(sale_id,product_id,barcode,name,qty,unit_price,unit_cost,discount_amount,
                        line_total,returned_qty,unit_id,unit_name,unit_factor,is_stockless)
                    VALUES($sale,$product,$barcode,$name,$qty,$price,$cost,$discount,$total,0,$unitId,$unitName,$factor,$stockless)
                    """;
                insert.AddParam("$sale", saleId); insert.AddParam("$product", product.Id);
                insert.AddParam("$barcode", item.Barcode); insert.AddParam("$name", item.Name);
                insert.AddParam("$qty", item.Qty); insert.AddParam("$price", item.UnitPrice);
                insert.AddParam("$cost", item.UnitCost); insert.AddParam("$discount", item.DiscountAmount);
                insert.AddParam("$total", item.LineTotal);
                insert.AddParam("$unitId", unitId);
                insert.AddParam("$unitName", string.IsNullOrWhiteSpace(item.UnitName) ? product.Unit : item.UnitName);
                insert.AddParam("$factor", factor); insert.AddParam("$stockless", stockless ? 1 : 0);
                insert.ExecuteNonQuery();
            }
            if (stockless) continue;
            var baseQty = checked(item.Qty * factor);
            using (var update = conn.CreateCommand())
            {
                update.Transaction = tx;
                update.CommandText = "UPDATE products SET stock=stock-$q, updated_at=$now WHERE id=$id";
                update.AddParam("$q", baseQty); update.AddParam("$now", now); update.AddParam("$id", product.Id);
                update.ExecuteNonQuery();
            }
            long batchTotal;
            using (var b = conn.CreateCommand())
            {
                b.Transaction = tx;
                b.CommandText = "SELECT COALESCE(SUM(qty_remaining),0) FROM product_batches WHERE product_id=$p";
                b.AddParam("$p", product.Id);
                batchTotal = Convert.ToInt64(b.ExecuteScalar());
            }
            if (batchTotal >= baseQty) StockBatchLedger.Take(conn, tx, product.Id, baseQty);
            ProductRepository.InsertMovement(conn, product.Id, -baseQty, "sale-sync", number,
                product.CostPrice, "Sinkronisasi LAN dari terminal", tx);
        }

        if (dto.Payments.Count > 0)
        {
            var pay = conn.CreateCommand();
            pay.Transaction = tx;
            pay.CommandText = "INSERT INTO sale_payments(sale_id,method,amount,detail) VALUES($sale,$method,$amount,$detail)";
            var pSale = pay.Parameters.Add("$sale", SqliteType.Integer);
            var pMethod = pay.Parameters.Add("$method", SqliteType.Text);
            var pAmount = pay.Parameters.Add("$amount", SqliteType.Integer);
            var pDetail = pay.Parameters.Add("$detail", SqliteType.Text);
            foreach (var payment in dto.Payments)
            {
                pSale.Value = saleId; pMethod.Value = payment.Method; pAmount.Value = payment.Amount; pDetail.Value = payment.Detail ?? "";
                pay.ExecuteNonQuery();
            }
            pay.Dispose();
        }
        else
        {
            using var pay = conn.CreateCommand();
            pay.Transaction = tx;
            pay.CommandText = "INSERT INTO sale_payments(sale_id,method,amount,detail) VALUES($sale,$method,$amount,$detail)";
            pay.AddParam("$sale", saleId); pay.AddParam("$method", dto.PaymentMethod);
            pay.AddParam("$amount", dto.PaidAmount); pay.AddParam("$detail", dto.PaymentDetail ?? "");
            pay.ExecuteNonQuery();
        }

        if (!string.IsNullOrWhiteSpace(dto.VoucherCode) && dto.VoucherDiscount > 0)
        {
            var afterTier = Math.Max(0, dto.Subtotal - dto.TransactionDiscount - dto.MemberDiscount - dto.TierDiscount);
            var quote = VoucherRepository.Quote(conn, tx, dto.VoucherCode, afterTier, memberId, created.Date)
                ?? throw new InvalidOperationException($"Voucher {dto.VoucherCode} tidak lagi berlaku di host.");
            if (quote.Discount != dto.VoucherDiscount)
                throw new InvalidOperationException($"Nilai voucher {dto.VoucherCode} berbeda di host.");
            VoucherRepository.Redeem(conn, tx, quote, saleId, memberId);
        }
        if (dto.GiftCardAmount > 0)
        {
            if (string.IsNullOrWhiteSpace(dto.GiftCardCode)) throw new InvalidOperationException("Gift card tanpa kode pada penjualan sinkronisasi.");
            GiftCardRepository.Redeem(conn, tx, dto.GiftCardCode, saleId, dto.GiftCardAmount);
        }
        if (memberId.HasValue && (dto.PointsEarned != 0 || dto.PointsRedeemed != 0 || dto.Total > 0))
            MemberRepository.AddTransactionPoints(conn, tx, memberId.Value, dto.PointsEarned, dto.PointsRedeemed,
                dto.Total, now, validateRedemption: false, reference: number, kind: "Penjualan");

        using (var inbox = conn.CreateCommand())
        {
            inbox.Transaction = tx;
            inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,$d,$now)";
            inbox.AddParam("$u", "sale:" + dto.SyncUuid); inbox.AddParam("$d", "terminal"); inbox.AddParam("$now", now);
            inbox.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "sale", dto.SyncUuid, "upsert",
            new { number, total = dto.Total, from = "terminal" });
        return true;
    }

    public static long CurrentChangeSeq(SqliteConnection conn, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COALESCE(MAX(seq),0) FROM sync_change_log";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }
}
