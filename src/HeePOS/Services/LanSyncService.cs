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
        var pending = _sync.GetPendingOutbox(200);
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
            var dto = LanSaleDto.FromSale(sale, MemberCode(sale.MemberId));
            dto.ShiftSyncUuid = ShiftSyncUuid(sale.ShiftId);
            dto.OutletCode = string.IsNullOrWhiteSpace(_settings.SyncOutletCode) ? OutletCode(sale.OutletId) : _settings.SyncOutletCode.Trim();
            sales.Add(dto);
            pendingSales.Add(entry);
        }
        var shifts = new List<LanShiftDto>();
        var pendingShifts = new List<SyncOutboxEntry>();
        var sentShiftUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending.Where(e => e.Entity == "shift"))
        {
            if (!sentShiftUuids.Add(entry.EntityUuid)) { pendingShifts.Add(entry); continue; }
            if (!long.TryParse(entry.Payload, out var shiftId)) continue;
            var shift = LoadShiftDto(shiftId);
            if (shift is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
            shifts.Add(shift);
            pendingShifts.Add(entry);
        }
        var products = new List<LanProductDto>();
        var pendingProducts = new List<SyncOutboxEntry>();
        var sentProductUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending.Where(e => e.Entity == "product"))
        {
            if (!sentProductUuids.Add(entry.EntityUuid)) { pendingProducts.Add(entry); continue; }
            if (!long.TryParse(entry.Payload, out var productId)) continue;
            var product = LoadProductDto(productId);
            if (product is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
            products.Add(product);
            pendingProducts.Add(entry);
        }
        var transfers = new List<LanTransferDto>();
        var pendingTransfers = new List<SyncOutboxEntry>();
        var sentTransferUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending.Where(e => e.Entity == "stock_transfer"))
        {
            if (!sentTransferUuids.Add(entry.EntityUuid)) { pendingTransfers.Add(entry); continue; }
            if (!long.TryParse(entry.Payload, out var transferId)) continue;
            var transfer = LoadTransferDto(transferId);
            if (transfer is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
            transfers.Add(transfer);
            pendingTransfers.Add(entry);
        }
        var members = new List<LanMemberDto>();
        var pendingMembers = new List<SyncOutboxEntry>();
        var sentMemberUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending.Where(e => e.Entity == "member"))
        {
            if (!sentMemberUuids.Add(entry.EntityUuid)) { pendingMembers.Add(entry); continue; }
            if (!long.TryParse(entry.Payload, out var memberId)) continue;
            var member = LoadMemberDto(memberId);
            if (member is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
            members.Add(member); pendingMembers.Add(entry);
        }
        var vouchers = new List<LanVoucherDto>();
        var pendingVouchers = new List<SyncOutboxEntry>();
        var sentVoucherUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending.Where(e => e.Entity == "voucher"))
        {
            if (!sentVoucherUuids.Add(entry.EntityUuid)) { pendingVouchers.Add(entry); continue; }
            if (!long.TryParse(entry.Payload, out var voucherId)) continue;
            var voucher = LoadVoucherDto(voucherId);
            if (voucher is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
            vouchers.Add(voucher); pendingVouchers.Add(entry);
        }
        var giftCards = new List<LanGiftCardDto>();
        var pendingGiftCards = new List<SyncOutboxEntry>();
        var sentGiftUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending.Where(e => e.Entity == "gift_card"))
        {
            if (!sentGiftUuids.Add(entry.EntityUuid)) { pendingGiftCards.Add(entry); continue; }
            if (!long.TryParse(entry.Payload, out var giftId)) continue;
            var gift = LoadGiftCardDto(giftId);
            if (gift is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
            giftCards.Add(gift); pendingGiftCards.Add(entry);
        }
        var purchaseOrders = new List<LanPurchaseOrderDto>();
        var pendingPurchaseOrders = new List<SyncOutboxEntry>();
        var sentPoUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending.Where(e => e.Entity == "purchase_order"))
        {
            if (!sentPoUuids.Add(entry.EntityUuid)) { pendingPurchaseOrders.Add(entry); continue; }
            if (!long.TryParse(entry.Payload, out var poId)) continue;
            var po = LoadPurchaseOrderDto(poId);
            if (po is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
            purchaseOrders.Add(po); pendingPurchaseOrders.Add(entry);
        }
        var supplierInvoices = new List<LanSupplierInvoiceDto>();
        var pendingSupplierInvoices = new List<SyncOutboxEntry>();
        var sentInvoiceUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending.Where(e => e.Entity == "supplier_invoice"))
        {
            if (!sentInvoiceUuids.Add(entry.EntityUuid)) { pendingSupplierInvoices.Add(entry); continue; }
            if (!long.TryParse(entry.Payload, out var invoiceId)) continue;
            var invoice = LoadSupplierInvoiceDto(invoiceId);
            if (invoice is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
            supplierInvoices.Add(invoice); pendingSupplierInvoices.Add(entry);
        }
        var supplierPayments = new List<LanSupplierPaymentDto>();
        var pendingSupplierPayments = new List<SyncOutboxEntry>();
        var sentPaymentUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending.Where(e => e.Entity == "supplier_payment"))
        {
            if (!sentPaymentUuids.Add(entry.EntityUuid)) { pendingSupplierPayments.Add(entry); continue; }
            if (!long.TryParse(entry.Payload, out var paymentId)) continue;
            var payment = LoadSupplierPaymentDto(paymentId);
            if (payment is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
            supplierPayments.Add(payment); pendingSupplierPayments.Add(entry);
        }
        var supplierReturns = new List<LanSupplierReturnDto>();
        var pendingSupplierReturns = new List<SyncOutboxEntry>();
        var sentReturnUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending.Where(e => e.Entity == "supplier_return"))
        {
            if (!sentReturnUuids.Add(entry.EntityUuid)) { pendingSupplierReturns.Add(entry); continue; }
            if (!long.TryParse(entry.Payload, out var returnId)) continue;
            var item = LoadSupplierReturnDto(returnId);
            if (item is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
            supplierReturns.Add(item); pendingSupplierReturns.Add(entry);
        }
        var supplierRefunds = new List<LanSupplierRefundDto>();
        var pendingSupplierRefunds = new List<SyncOutboxEntry>();
        var sentRefundUuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending.Where(e => e.Entity == "supplier_refund"))
        {
            if (!sentRefundUuids.Add(entry.EntityUuid)) { pendingSupplierRefunds.Add(entry); continue; }
            if (!long.TryParse(entry.Payload, out var refundId)) continue;
            var item = LoadSupplierRefundDto(refundId);
            if (item is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
            supplierRefunds.Add(item); pendingSupplierRefunds.Add(entry);
        }
        var outletCode = string.IsNullOrWhiteSpace(_settings.SyncOutletCode) ? OutletCode(null) : _settings.SyncOutletCode.Trim();
        var request = new LanRequest
        {
            Type = "sync", DeviceId = device.Id, DeviceName = _settings.SyncDeviceName,
            OutletCode = outletCode,
            Token = _settings.SyncToken, SinceSeq = _settings.SyncLastHostSeq,
            Sales = sales, Shifts = shifts, Products = products, Transfers = transfers,
            Members = members, Vouchers = vouchers, GiftCards = giftCards, PurchaseOrders = purchaseOrders,
            SupplierInvoices = supplierInvoices, SupplierPayments = supplierPayments,
            SupplierReturns = supplierReturns, SupplierRefunds = supplierRefunds
        };
        var response = SendRequest(host, pairCode, request, timeoutMs: 20000,
            useTls: _settings.SyncTls,
            pinnedFingerprint: string.IsNullOrWhiteSpace(_settings.SyncHostCert) ? null : _settings.SyncHostCert,
            learnFingerprint: fp =>
            {
                if (_settings.SyncTls && string.IsNullOrWhiteSpace(_settings.SyncHostCert))
                    _settings.SyncHostCert = fp;
            });
        if (!response.Ok)
        {
            _settings.SyncLastStatus = "Gagal: " + response.Error;
            throw new InvalidOperationException(response.Error);
        }
        if (!string.IsNullOrWhiteSpace(response.Token) && response.Token != _settings.SyncToken)
            _settings.SyncToken = response.Token;
        var acceptedSales = new HashSet<string>(response.AcceptedSaleUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedShifts = new HashSet<string>(response.AcceptedShiftUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedProducts = new HashSet<string>(response.AcceptedProductUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedTransfers = new HashSet<string>(response.AcceptedTransferUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedMembers = new HashSet<string>(response.AcceptedMemberUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedVouchers = new HashSet<string>(response.AcceptedVoucherUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedGiftCards = new HashSet<string>(response.AcceptedGiftCardUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedPurchaseOrders = new HashSet<string>(response.AcceptedPurchaseOrderUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedSupplierInvoices = new HashSet<string>(response.AcceptedSupplierInvoiceUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedSupplierPayments = new HashSet<string>(response.AcceptedSupplierPaymentUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedSupplierReturns = new HashSet<string>(response.AcceptedSupplierReturnUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedSupplierRefunds = new HashSet<string>(response.AcceptedSupplierRefundUuids, StringComparer.OrdinalIgnoreCase);
        var sentSeqs = new List<long>();
        sentSeqs.AddRange(pendingSales.Where(e => acceptedSales.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingShifts.Where(e => acceptedShifts.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingProducts.Where(e => acceptedProducts.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingTransfers.Where(e => acceptedTransfers.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingMembers.Where(e => acceptedMembers.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingVouchers.Where(e => acceptedVouchers.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingGiftCards.Where(e => acceptedGiftCards.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingPurchaseOrders.Where(e => acceptedPurchaseOrders.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingSupplierInvoices.Where(e => acceptedSupplierInvoices.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingSupplierPayments.Where(e => acceptedSupplierPayments.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingSupplierReturns.Where(e => acceptedSupplierReturns.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingSupplierRefunds.Where(e => acceptedSupplierRefunds.Contains(e.EntityUuid)).Select(e => e.Seq));
        if (sentSeqs.Count > 0) _sync.MarkOutboxSent(sentSeqs);
        foreach (var entry in pendingSales.Where(e => !acceptedSales.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        foreach (var entry in pendingShifts.Where(e => !acceptedShifts.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        foreach (var entry in pendingProducts.Where(e => !acceptedProducts.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        foreach (var entry in pendingTransfers.Where(e => !acceptedTransfers.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        foreach (var entry in pendingMembers.Where(e => !acceptedMembers.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        foreach (var entry in pendingVouchers.Where(e => !acceptedVouchers.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        foreach (var entry in pendingGiftCards.Where(e => !acceptedGiftCards.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        foreach (var entry in pendingPurchaseOrders.Where(e => !acceptedPurchaseOrders.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        foreach (var entry in pendingSupplierInvoices.Where(e => !acceptedSupplierInvoices.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        foreach (var entry in pendingSupplierPayments.Where(e => !acceptedSupplierPayments.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        foreach (var entry in pendingSupplierReturns.Where(e => !acceptedSupplierReturns.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        foreach (var entry in pendingSupplierRefunds.Where(e => !acceptedSupplierRefunds.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        if (response.Catalog is not null) ApplyCatalog(response.Catalog);
        _settings.SyncLastHostSeq = response.LastSeq;
        _settings.SyncLastSyncAt = DateTime.Now.ToString("O", CultureInfo.InvariantCulture);
        var parts = new List<string>();
        if (sales.Count > 0) parts.Add($"{acceptedSales.Count}/{sales.Count} penjualan");
        if (shifts.Count > 0) parts.Add($"{acceptedShifts.Count}/{shifts.Count} shift kas");
        if (products.Count > 0) parts.Add($"{acceptedProducts.Count}/{products.Count} produk");
        if (transfers.Count > 0) parts.Add($"{acceptedTransfers.Count}/{transfers.Count} transfer stok");
        if (members.Count > 0) parts.Add($"{acceptedMembers.Count}/{members.Count} member");
        if (vouchers.Count > 0) parts.Add($"{acceptedVouchers.Count}/{vouchers.Count} voucher");
        if (giftCards.Count > 0) parts.Add($"{acceptedGiftCards.Count}/{giftCards.Count} gift card");
        if (purchaseOrders.Count > 0) parts.Add($"{acceptedPurchaseOrders.Count}/{purchaseOrders.Count} pembelian");
        if (supplierInvoices.Count > 0) parts.Add($"{acceptedSupplierInvoices.Count}/{supplierInvoices.Count} faktur pemasok");
        if (supplierPayments.Count > 0) parts.Add($"{acceptedSupplierPayments.Count}/{supplierPayments.Count} pembayaran pemasok");
        if (supplierReturns.Count > 0) parts.Add($"{acceptedSupplierReturns.Count}/{supplierReturns.Count} retur pemasok");
        if (supplierRefunds.Count > 0) parts.Add($"{acceptedSupplierRefunds.Count}/{supplierRefunds.Count} refund pemasok");
        _settings.SyncLastStatus = $"Tersinkron {DateTime.Now:HH:mm:ss}" +
            (parts.Count > 0 ? ", " + string.Join(", ", parts) + " terkirim" : ", katalog diperbarui") +
            (string.IsNullOrEmpty(response.Error) ? "" : $", catatan: {response.Error}");
        return response;
    }

    public LanResponse TestConnection()
    {
        var host = _settings.SyncHostAddress.Trim();
        if (host.Length == 0) throw new InvalidOperationException("Alamat host LAN belum diisi.");
        var response = SendRequest(host, _settings.SyncPairCode.Trim(),
            new LanRequest { Type = "ping", DeviceId = "", DeviceName = _settings.SyncDeviceName }, timeoutMs: 5000,
            useTls: _settings.SyncTls,
            pinnedFingerprint: string.IsNullOrWhiteSpace(_settings.SyncHostCert) ? null : _settings.SyncHostCert,
            learnFingerprint: fp =>
            {
                if (_settings.SyncTls && string.IsNullOrWhiteSpace(_settings.SyncHostCert))
                    _settings.SyncHostCert = fp;
            });
        if (!response.Ok) throw new InvalidOperationException(response.Error);
        return response;
    }

    public static LanResponse SendRequest(string hostAddress, string pairCode, LanRequest request, int timeoutMs = 10000,
        bool useTls = false, string? pinnedFingerprint = null, Action<string>? learnFingerprint = null)
    {
        var (host, port) = ParseHost(hostAddress, 47777);
        using var cts = new CancellationTokenSource(timeoutMs);
        SslStream? ssl = null;
        try
        {
            using var client = new TcpClient();
            client.ConnectAsync(host, port, cts.Token).AsTask().GetAwaiter().GetResult();
            using var raw = client.GetStream();
            Stream stream = raw;
            if (useTls)
            {
                string? observed = null;
                ssl = new SslStream(raw, false, (_, cert, _, _) =>
                {
                    if (cert is null) return false;
                    using var x509 = new X509Certificate2(cert);
                    observed = LanCertificate.Fingerprint(x509);
                    return string.IsNullOrWhiteSpace(pinnedFingerprint) ||
                           string.Equals(observed, pinnedFingerprint, StringComparison.OrdinalIgnoreCase);
                });
                ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "HeePOS LAN",
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
                }, cts.Token).GetAwaiter().GetResult();
                if (string.IsNullOrWhiteSpace(pinnedFingerprint) && observed is not null)
                    learnFingerprint?.Invoke(observed);
                stream = ssl;
            }
            var key = LanCrypto.DeriveKey(pairCode);
            var json = JsonSerializer.Serialize(request);
            LanCrypto.SendAsync(stream, json, key, cts.Token).GetAwaiter().GetResult();
            var reply = LanCrypto.ReceiveAsync(stream, key, cts.Token).GetAwaiter().GetResult();
            return JsonSerializer.Deserialize<LanResponse>(reply, JsonOptions)
                   ?? throw new InvalidOperationException("Balasan host kosong.");
        }
        catch (OperationCanceledException) { throw new InvalidOperationException("Host LAN tidak merespons (timeout). Periksa alamat, port, firewall, dan host aktif."); }
        catch (SocketException ex) { throw new InvalidOperationException("Tidak dapat terhubung ke host LAN: " + ex.Message); }
        catch (AuthenticationException ex) { throw new InvalidOperationException("TLS LAN gagal: " + ex.Message + ". Periksa pengaturan TLS host/terminal dan fingerprint sertifikat host."); }
        catch (InvalidDataException ex) { throw new InvalidOperationException(ex.Message); }
        catch (EndOfStreamException) { throw new InvalidOperationException("Host menolak pesan: kode pasangan/TLS salah atau koneksi ditutup."); }
        catch (IOException ex) { throw new InvalidOperationException("Komunikasi LAN gagal: " + ex.Message); }
        finally
        {
            ssl?.Dispose();
        }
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

    private static string OutletCode(long? outletId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = outletId.HasValue
            ? "SELECT code FROM outlets WHERE id=$id"
            : "SELECT code FROM outlets WHERE is_default=1 LIMIT 1";
        if (outletId.HasValue) cmd.AddParam("$id", outletId.Value);
        return cmd.ExecuteScalar() as string ?? "";
    }

    private static string ShiftSyncUuid(long? shiftId)
    {
        if (!shiftId.HasValue) return "";
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT sync_uuid FROM cash_shifts WHERE id=$id";
        cmd.AddParam("$id", shiftId.Value);
        return cmd.ExecuteScalar() as string ?? "";
    }

    private static LanShiftDto? LoadShiftDto(long shiftId)
    {
        using var conn = Db.Open();
        var dto = new LanShiftDto();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT sync_uuid,opened_at,opened_by,opening_cash,closed_at,closed_by,closing_cash,expected_cash,
                       difference,note,status,handover_from,handover_to,handover_at,handover_note
                FROM cash_shifts WHERE id=$id
                """;
            cmd.AddParam("$id", shiftId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            dto.SyncUuid = r.GetString(0);
            dto.OpenedAt = Db.ParseDate(r.GetString(1));
            dto.OpenedBy = r.GetString(2);
            dto.OpeningCash = r.GetInt64(3);
            dto.ClosedAt = r.IsDBNull(4) ? null : Db.ParseDate(r.GetString(4));
            dto.ClosedBy = r.GetString(5);
            dto.ClosingCash = r.IsDBNull(6) ? null : r.GetInt64(6);
            dto.ExpectedCash = r.IsDBNull(7) ? null : r.GetInt64(7);
            dto.Difference = r.IsDBNull(8) ? null : r.GetInt64(8);
            dto.Note = r.GetString(9);
            dto.Status = r.GetString(10);
            dto.HandoverFrom = r.GetString(11);
            dto.HandoverTo = r.GetString(12);
            dto.HandoverAt = r.IsDBNull(13) ? null : Db.ParseDate(r.GetString(13));
            dto.HandoverNote = r.GetString(14);
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT type,amount,note,created_at FROM cash_movements WHERE shift_id=$id ORDER BY id";
            cmd.AddParam("$id", shiftId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                dto.Movements.Add(new LanShiftMovementDto
                {
                    Type = r.GetString(0), Amount = r.GetInt64(1), Note = r.GetString(2),
                    CreatedAt = Db.ParseDate(r.GetString(3))
                });
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT kind,denominations_json,total,expected,difference,blind,counted_by,created_at FROM cash_counts WHERE shift_id=$id ORDER BY id";
            cmd.AddParam("$id", shiftId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                dto.Counts.Add(new LanShiftCountDto
                {
                    Kind = r.GetString(0), DenominationsJson = r.GetString(1), Total = r.GetInt64(2),
                    Expected = r.IsDBNull(3) ? null : r.GetInt64(3), Difference = r.IsDBNull(4) ? null : r.GetInt64(4),
                    Blind = r.GetInt64(5) != 0, CountedBy = r.GetString(6), CreatedAt = Db.ParseDate(r.GetString(7))
                });
        }
        return string.IsNullOrWhiteSpace(dto.SyncUuid) ? null : dto;
    }

    private static LanProductDto? LoadProductDto(long productId)
    {
        using var conn = Db.Open();
        LanProductDto? dto = null;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT barcode,name,category,unit,COALESCE(scale_plu,''),cost_price,sell_price,stock,min_stock,
                       track_expiry,is_active,is_favorite,is_stockless,updated_at,sync_uuid
                FROM products WHERE id=$id
                """;
            cmd.AddParam("$id", productId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            dto = new LanProductDto
            {
                Barcode = r.GetString(0), Name = r.GetString(1), Category = r.GetString(2), Unit = r.GetString(3),
                ScalePlu = r.GetString(4), CostPrice = r.GetInt64(5), SellPrice = r.GetInt64(6),
                Stock = r.GetInt64(7), MinStock = r.GetInt64(8), TrackExpiry = r.GetInt64(9) != 0,
                IsActive = r.GetInt64(10) != 0, IsFavorite = r.GetInt64(11) != 0, IsStockless = r.GetInt64(12) != 0,
                UpdatedAt = r.GetString(13), SyncUuid = r.GetString(14)
            };
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name,barcode,factor,sell_price,is_active FROM product_units WHERE product_id=$id";
            cmd.AddParam("$id", productId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                dto.Units.Add(new LanUnitDto
                {
                    Name = r.GetString(0), Barcode = r.GetString(1), Factor = r.GetInt64(2),
                    SellPrice = r.GetInt64(3), IsActive = r.GetInt64(4) != 0
                });
        }
        return dto;
    }

    private static LanTransferDto? LoadTransferDto(long transferId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT t.sync_uuid,t.number,p.barcode,lf.code,lt.code,t.qty,t.unit_cost,t.note,t.operator_name,t.created_at
            FROM stock_transfers t
            JOIN products p ON p.id=t.product_id
            JOIN stock_locations lf ON lf.id=t.from_location_id
            JOIN stock_locations lt ON lt.id=t.to_location_id
            WHERE t.id=$id
            """;
        cmd.AddParam("$id", transferId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanTransferDto
        {
            SyncUuid = r.GetString(0), Number = r.GetString(1), ProductBarcode = r.GetString(2),
            FromLocationCode = r.GetString(3), ToLocationCode = r.GetString(4), Qty = r.GetInt64(5),
            UnitCost = r.GetInt64(6), Note = r.GetString(7), OperatorName = r.GetString(8),
            CreatedAt = Db.ParseDate(r.GetString(9))
        };
    }

    private static LanMemberDto? LoadMemberDto(long memberId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT m.code,m.name,m.phone,m.email,m.address,m.note,m.points,m.total_spend,m.credit_limit,m.is_active,
                   m.updated_at,m.sync_uuid,
                   COALESCE((SELECT SUM(c.amount) FROM member_credit_entries c WHERE c.member_id=m.id),0)
            FROM members m WHERE m.id=$id
            """;
        cmd.AddParam("$id", memberId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanMemberDto
        {
            Code = r.GetString(0), Name = r.GetString(1), Phone = r.GetString(2), Email = r.GetString(3),
            Address = r.GetString(4), Note = r.GetString(5), Points = r.GetInt64(6), TotalSpend = r.GetInt64(7),
            CreditLimit = r.GetInt64(8), IsActive = r.GetInt64(9) != 0, UpdatedAt = r.GetString(10),
            SyncUuid = r.GetString(11), CreditBalance = r.GetInt64(12)
        };
    }

    private static LanVoucherDto? LoadVoucherDto(long voucherId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT code,name,kind,value,min_purchase,max_discount,starts_at,ends_at,active,usage_limit,used_count,member_only,updated_at,sync_uuid
            FROM vouchers WHERE id=$id
            """;
        cmd.AddParam("$id", voucherId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanVoucherDto
        {
            Code = r.GetString(0), Name = r.GetString(1), Kind = r.GetString(2), Value = r.GetInt64(3),
            MinPurchase = r.GetInt64(4), MaxDiscount = r.GetInt64(5), StartsAt = r.GetString(6), EndsAt = r.GetString(7),
            Active = r.GetInt64(8) != 0, UsageLimit = r.GetInt64(9), UsedCount = r.GetInt64(10),
            MemberOnly = r.GetInt64(11) != 0, UpdatedAt = r.GetString(12), SyncUuid = r.GetString(13)
        };
    }

    private static LanGiftCardDto? LoadGiftCardDto(long giftCardId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT code,balance,initial_balance,active,expires_at,updated_at,sync_uuid FROM gift_cards WHERE id=$id";
        cmd.AddParam("$id", giftCardId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanGiftCardDto
        {
            Code = r.GetString(0), Balance = r.GetInt64(1), InitialBalance = r.GetInt64(2),
            Active = r.GetInt64(3) != 0, ExpiresAt = r.IsDBNull(4) ? null : r.GetString(4),
            UpdatedAt = r.GetString(5), SyncUuid = r.GetString(6)
        };
    }

    private static LanPurchaseOrderDto? LoadPurchaseOrderDto(long poId)
    {
        using var conn = Db.Open();
        var dto = new LanPurchaseOrderDto();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT po.sync_uuid,po.number,s.name,COALESCE(s.phone,''),COALESCE(s.address,''),po.status,po.order_date,
                       po.expected_date,po.received_at,po.note,po.total,COALESCE(o.code,'')
                FROM purchase_orders po
                JOIN suppliers s ON s.id=po.supplier_id
                LEFT JOIN outlets o ON o.id=po.outlet_id
                WHERE po.id=$id
                """;
            cmd.AddParam("$id", poId);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            dto.SyncUuid = r.GetString(0);
            dto.Number = r.GetString(1);
            dto.SupplierName = r.GetString(2);
            dto.SupplierPhone = r.GetString(3);
            dto.SupplierAddress = r.GetString(4);
            dto.Status = r.GetString(5);
            dto.OrderDate = Db.ParseDate(r.GetString(6));
            dto.ExpectedDate = r.IsDBNull(7) ? null : Db.ParseDate(r.GetString(7));
            dto.ReceivedAt = r.IsDBNull(8) ? null : Db.ParseDate(r.GetString(8));
            dto.Note = r.GetString(9);
            dto.Total = r.GetInt64(10);
            dto.OutletCode = r.GetString(11);
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT barcode,name,qty,unit_cost,received_qty,line_total,unit_name,unit_factor
                FROM purchase_order_items WHERE purchase_order_id=$id ORDER BY id
                """;
            cmd.AddParam("$id", poId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                dto.Items.Add(new LanPurchaseOrderItemDto
                {
                    Barcode = r.GetString(0), Name = r.GetString(1), Qty = r.GetInt64(2),
                    UnitCost = r.GetInt64(3), ReceivedQty = r.GetInt64(4), LineTotal = r.GetInt64(5),
                    UnitName = r.GetString(6), UnitFactor = r.GetInt64(7)
                });
        }
        return string.IsNullOrWhiteSpace(dto.SyncUuid) ? null : dto;
    }

    private static LanSupplierInvoiceDto? LoadSupplierInvoiceDto(long invoiceId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT i.sync_uuid,i.number,s.name,COALESCE(s.phone,''),COALESCE(s.address,''),COALESCE(po.number,''),
                   i.supplier_reference,i.invoice_date,i.due_date,i.total,i.note,COALESCE(o.code,'')
            FROM supplier_invoices i
            JOIN suppliers s ON s.id=i.supplier_id
            LEFT JOIN purchase_orders po ON po.id=i.purchase_order_id
            LEFT JOIN outlets o ON o.id=(SELECT outlet_id FROM purchase_orders WHERE id=i.purchase_order_id)
            WHERE i.id=$id
            """;
        cmd.AddParam("$id", invoiceId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanSupplierInvoiceDto
        {
            SyncUuid = r.GetString(0), Number = r.GetString(1), SupplierName = r.GetString(2),
            SupplierPhone = r.GetString(3), SupplierAddress = r.GetString(4), PurchaseOrderNumber = r.GetString(5),
            SupplierReference = r.GetString(6), InvoiceDate = Db.ParseDate(r.GetString(7)),
            DueDate = Db.ParseDate(r.GetString(8)), Total = r.GetInt64(9), Note = r.GetString(10),
            OutletCode = r.GetString(11)
        };
    }

    private static LanSupplierPaymentDto? LoadSupplierPaymentDto(long paymentId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT p.sync_uuid,COALESCE(i.sync_uuid,''),COALESCE(i.number,''),p.amount,p.method,p.reference,p.created_at
            FROM supplier_payments p LEFT JOIN supplier_invoices i ON i.id=p.invoice_id
            WHERE p.id=$id
            """;
        cmd.AddParam("$id", paymentId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanSupplierPaymentDto
        {
            SyncUuid = r.GetString(0), InvoiceSyncUuid = r.GetString(1), InvoiceNumber = r.GetString(2),
            Amount = r.GetInt64(3), Method = r.GetString(4), Reference = r.GetString(5),
            CreatedAt = Db.ParseDate(r.GetString(6))
        };
    }

    private static LanSupplierReturnDto? LoadSupplierReturnDto(long returnId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.sync_uuid,r.number,COALESCE(i.sync_uuid,''),COALESCE(i.number,''),r.total,r.refund_amount,
                   r.refund_method,r.note,r.created_at
            FROM supplier_returns r LEFT JOIN supplier_invoices i ON i.id=r.invoice_id
            WHERE r.id=$id
            """;
        cmd.AddParam("$id", returnId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanSupplierReturnDto
        {
            SyncUuid = r.GetString(0), Number = r.GetString(1), InvoiceSyncUuid = r.GetString(2),
            InvoiceNumber = r.GetString(3), Total = r.GetInt64(4), RefundAmount = r.GetInt64(5),
            RefundMethod = r.GetString(6), Note = r.GetString(7), CreatedAt = Db.ParseDate(r.GetString(8))
        };
    }

    private static LanSupplierRefundDto? LoadSupplierRefundDto(long refundId)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.sync_uuid,COALESCE(i.sync_uuid,''),COALESCE(i.number,''),r.amount,r.method,r.reference,r.created_at
            FROM supplier_refund_receipts r LEFT JOIN supplier_invoices i ON i.id=r.invoice_id
            WHERE r.id=$id
            """;
        cmd.AddParam("$id", refundId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new LanSupplierRefundDto
        {
            SyncUuid = r.GetString(0), InvoiceSyncUuid = r.GetString(1), InvoiceNumber = r.GetString(2),
            Amount = r.GetInt64(3), Method = r.GetString(4), Reference = r.GetString(5),
            CreatedAt = Db.ParseDate(r.GetString(6))
        };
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
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO gift_cards(code,initial_balance,balance,active,expires_at,sync_uuid,created_at,updated_at)
                VALUES($c,$init,$b,$a,$exp,$uuid,$now,$updated)
                ON CONFLICT(code) DO UPDATE SET balance=excluded.balance, active=excluded.active,
                    expires_at=excluded.expires_at, updated_at=excluded.updated_at,
                    sync_uuid=CASE WHEN excluded.sync_uuid<>'' THEN excluded.sync_uuid ELSE gift_cards.sync_uuid END
                """;
            cmd.AddParam("$c", g.Code.Trim().ToUpperInvariant()); cmd.AddParam("$b", g.Balance);
            cmd.AddParam("$init", g.InitialBalance > 0 ? g.InitialBalance : g.Balance);
            cmd.AddParam("$a", g.Active ? 1 : 0); cmd.AddParam("$exp", g.ExpiresAt); cmd.AddParam("$now", now);
            cmd.AddParam("$updated", string.IsNullOrWhiteSpace(g.UpdatedAt) ? now : g.UpdatedAt);
            cmd.AddParam("$uuid", g.SyncUuid ?? "");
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
        long? shiftId = null;
        if (!string.IsNullOrWhiteSpace(dto.ShiftSyncUuid))
        {
            using var findShift = conn.CreateCommand();
            findShift.Transaction = tx;
            findShift.CommandText = "SELECT id FROM cash_shifts WHERE sync_uuid=$u LIMIT 1";
            findShift.AddParam("$u", dto.ShiftSyncUuid);
            if (findShift.ExecuteScalar() is long id) shiftId = id;
        }

        var outletId = OutletRepository.GetCurrentId(conn, tx);
        if (!string.IsNullOrWhiteSpace(dto.OutletCode))
        {
            using var findOutlet = conn.CreateCommand();
            findOutlet.Transaction = tx;
            findOutlet.CommandText = "SELECT id FROM outlets WHERE code=$c COLLATE NOCASE LIMIT 1";
            findOutlet.AddParam("$c", dto.OutletCode.Trim());
            if (findOutlet.ExecuteScalar() is long id) outletId = id;
        }

        using (var sale = conn.CreateCommand())
        {
            sale.Transaction = tx;
            sale.CommandText = """
                INSERT INTO sales(number,created_at,subtotal,item_discount_total,transaction_discount,member_discount,
                    discount_label,tax_rate,tax_included,tax_amount,total,paid_amount,change_amount,payment_method,
                    payment_detail,cost_total,status,note,member_id,member_name,points_earned,points_redeemed,
                    shift_id,operator_id,operator_name,rounding,voucher_code,voucher_discount,gift_card_amount,
                    gift_card_code,tier_discount,promo_discount,promo_label,sync_uuid,outlet_id)
                VALUES($number,$created,$subtotal,$itemDiscount,$trxDiscount,$memberDiscount,$discountLabel,$taxRate,
                    $taxIncluded,$taxAmount,$total,$paid,$change,$method,$detail,$cost,'Completed',$note,$member,
                    $memberName,$pointsEarned,$pointsRedeemed,$shift,NULL,$operatorName,$rounding,$voucherCode,
                    $voucherDiscount,$giftCardAmount,$giftCardCode,$tierDiscount,$promoDiscount,$promoLabel,$syncUuid,$outletId)
                """;
            sale.AddParam("$outletId", outletId);
            sale.AddParam("$shift", shiftId);
            sale.AddParam("$giftCardCode", dto.GiftCardAmount > 0 ? (dto.GiftCardCode ?? "").Trim().ToUpperInvariant() : "");
            sale.AddParam("$promoDiscount", dto.PromoDiscount);
            sale.AddParam("$promoLabel", dto.PromoLabel ?? "");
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
            var afterTier = Math.Max(0, dto.Subtotal - dto.TransactionDiscount - dto.MemberDiscount - dto.TierDiscount - dto.PromoDiscount);
            var quote = VoucherRepository.Quote(conn, tx, dto.VoucherCode, afterTier, memberId, created.Date)
                ?? throw new InvalidOperationException($"Voucher {dto.VoucherCode} tidak lagi berlaku di host.");
            if (quote.Discount != dto.VoucherDiscount)
                throw new InvalidOperationException($"Nilai voucher {dto.VoucherCode} berbeda di host.");
            VoucherRepository.Redeem(conn, tx, quote, saleId, memberId);
        }
        if (dto.GiftCardAmount > 0)
        {
            if (string.IsNullOrWhiteSpace(dto.GiftCardCode)) throw new InvalidOperationException("Gift card tanpa kode pada penjualan sinkronisasi.");
            var giftCode = dto.GiftCardCode.Trim().ToUpperInvariant();
            using (var exists = conn.CreateCommand())
            {
                exists.Transaction = tx;
                exists.CommandText = "SELECT COUNT(*) FROM gift_cards WHERE code=$c COLLATE NOCASE";
                exists.AddParam("$c", giftCode);
                if (Convert.ToInt64(exists.ExecuteScalar()) == 0)
                {
                    using var create = conn.CreateCommand();
                    create.Transaction = tx;
                    create.CommandText = """
                        INSERT INTO gift_cards(code,initial_balance,balance,active,expires_at,sync_uuid,created_at,updated_at)
                        VALUES($c,$b,$b,1,NULL,$uuid,$now,$now)
                        """;
                    create.AddParam("$c", giftCode); create.AddParam("$b", dto.GiftCardAmount);
                    create.AddParam("$uuid", SyncIds.NewUuid()); create.AddParam("$now", now);
                    create.ExecuteNonQuery();
                }
            }
            GiftCardRepository.Redeem(conn, tx, giftCode, saleId, dto.GiftCardAmount);
        }
        if (memberId.HasValue && (dto.PointsEarned != 0 || dto.PointsRedeemed != 0 || dto.Total > 0))
            MemberRepository.AddTransactionPoints(conn, tx, memberId.Value, dto.PointsEarned, dto.PointsRedeemed,
                dto.Total, now, validateRedemption: false, reference: number, kind: "Penjualan");
        var kasbonAmount = dto.Payments.Where(p => p.Method == "Kasbon").Sum(p => p.Amount);
        if (kasbonAmount > 0)
        {
            if (!memberId.HasValue) throw new InvalidOperationException("Pembayaran kasbon sinkronisasi tanpa member.");
            MemberCreditRepository.Charge(conn, tx, memberId.Value, saleId, kasbonAmount);
        }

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

    /// <summary>LWW master produk dari terminal: metadata diperbarui, stok host tetap otoritatif.</summary>
    public static bool ApplyRemoteProduct(SqliteConnection conn, SqliteTransaction tx, LanProductDto dto, string deviceId = "", bool force = false)
    {
        if (string.IsNullOrWhiteSpace(dto.Barcode) || string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidOperationException("Produk sinkronisasi tanpa barcode/nama.");
        var now = Db.Iso(DateTime.Now);
        long? existing = null;
        string hostUpdated = "";
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id,updated_at FROM products WHERE barcode=$b";
            find.AddParam("$b", dto.Barcode.Trim());
            using var r = find.ExecuteReader();
            if (r.Read()) { existing = r.GetInt64(0); hostUpdated = r.GetString(1); }
        }
        var incoming = Db.ParseDate(string.IsNullOrWhiteSpace(dto.UpdatedAt) ? now : dto.UpdatedAt);
        if (!force && existing is not null && incoming < Db.ParseDate(hostUpdated))
        {
            SyncRepository.RecordConflict(conn, tx, "product", dto.Barcode, deviceId,
                "host_wins_newer", $"Versi host {hostUpdated} lebih baru dari kiriman {dto.UpdatedAt}",
                JsonSerializer.Serialize(dto));
            return false;
        }
        var incomingUpdated = Db.Iso(incoming == DateTime.MinValue ? DateTime.Now : incoming);
        if (existing is null)
        {
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO products(barcode,scale_plu,name,category,unit,cost_price,sell_price,stock,min_stock,
                    track_expiry,is_active,created_at,updated_at,is_favorite,is_stockless,sync_uuid)
                VALUES($b,$plu,$n,$c,$u,$cost,$sell,$stock,$min,$track,$active,$now,$updated,$fav,$sl,$uuid)
                """;
            insert.AddParam("$b", dto.Barcode.Trim()); insert.AddParam("$plu", dto.ScalePlu.Trim());
            insert.AddParam("$n", dto.Name.Trim()); insert.AddParam("$c", dto.Category.Trim());
            insert.AddParam("$u", string.IsNullOrWhiteSpace(dto.Unit) ? "pcs" : dto.Unit.Trim());
            insert.AddParam("$cost", dto.CostPrice); insert.AddParam("$sell", dto.SellPrice);
            insert.AddParam("$stock", dto.IsStockless ? 0 : dto.Stock); insert.AddParam("$min", dto.MinStock);
            insert.AddParam("$track", dto.TrackExpiry ? 1 : 0); insert.AddParam("$active", dto.IsActive ? 1 : 0);
            insert.AddParam("$now", now); insert.AddParam("$updated", incomingUpdated);
            insert.AddParam("$fav", dto.IsFavorite ? 1 : 0); insert.AddParam("$sl", dto.IsStockless ? 1 : 0);
            insert.AddParam("$uuid", SyncIds.NewUuid());
            insert.ExecuteNonQuery();
            using var id = conn.CreateCommand();
            id.Transaction = tx; id.CommandText = "SELECT last_insert_rowid()";
            var newId = Convert.ToInt64(id.ExecuteScalar());
            if (!dto.IsStockless && dto.Stock > 0) StockBatchLedger.Add(conn, tx, newId, dto.Stock, dto.CostPrice);
        }
        else
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE products SET name=$n,category=$c,unit=$u,scale_plu=$plu,cost_price=$cost,sell_price=$sell,
                    min_stock=$min,track_expiry=$track,is_active=$active,is_favorite=$fav,updated_at=$updated,
                    is_stockless=CASE WHEN $sl=1 AND stock=0 THEN 1 ELSE is_stockless END
                WHERE id=$id
                """;
            update.AddParam("$id", existing.Value); update.AddParam("$n", dto.Name.Trim());
            update.AddParam("$c", dto.Category.Trim());
            update.AddParam("$u", string.IsNullOrWhiteSpace(dto.Unit) ? "pcs" : dto.Unit.Trim());
            update.AddParam("$plu", dto.ScalePlu.Trim()); update.AddParam("$cost", dto.CostPrice);
            update.AddParam("$sell", dto.SellPrice); update.AddParam("$min", dto.MinStock);
            update.AddParam("$track", dto.TrackExpiry ? 1 : 0); update.AddParam("$active", dto.IsActive ? 1 : 0);
            update.AddParam("$fav", dto.IsFavorite ? 1 : 0); update.AddParam("$updated", incomingUpdated);
            update.AddParam("$sl", dto.IsStockless ? 1 : 0);
            update.ExecuteNonQuery();
            foreach (var u in dto.Units)
            {
                if (string.IsNullOrWhiteSpace(u.Name)) continue;
                using var unit = conn.CreateCommand();
                unit.Transaction = tx;
                unit.CommandText = """
                    INSERT INTO product_units(product_id,name,barcode,factor,sell_price,is_active)
                    VALUES($p,$n,$b,$f,$s,$a)
                    ON CONFLICT(product_id,name) DO UPDATE SET barcode=excluded.barcode, factor=excluded.factor,
                        sell_price=excluded.sell_price, is_active=excluded.is_active
                    """;
                unit.AddParam("$p", existing.Value); unit.AddParam("$n", u.Name.Trim());
                unit.AddParam("$b", u.Barcode.Trim()); unit.AddParam("$f", u.Factor);
                unit.AddParam("$s", u.SellPrice); unit.AddParam("$a", u.IsActive ? 1 : 0);
                unit.ExecuteNonQuery();
            }
        }
        using (var inbox = conn.CreateCommand())
        {
            inbox.Transaction = tx;
            inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
            inbox.AddParam("$u", "product:" + dto.Barcode.Trim().ToUpperInvariant() + ":" + incomingUpdated);
            inbox.AddParam("$now", now);
            inbox.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "product", dto.Barcode.Trim(), "upsert", new { dto.Barcode, dto.Name });
        return true;
    }

    public static bool ApplyRemoteTransfer(SqliteConnection conn, SqliteTransaction tx, LanTransferDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Transfer sinkronisasi tanpa UUID.");
        using (var exists = conn.CreateCommand())
        {
            exists.Transaction = tx;
            exists.CommandText = "SELECT COUNT(*) FROM stock_transfers WHERE sync_uuid=$u";
            exists.AddParam("$u", dto.SyncUuid);
            if (Convert.ToInt64(exists.ExecuteScalar()) > 0) return false;
        }
        if (dto.Qty <= 0) throw new InvalidOperationException("Jumlah transfer sinkronisasi tidak valid.");
        Product? product = null;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT * FROM products WHERE barcode=$b";
            find.AddParam("$b", dto.ProductBarcode.Trim());
            using var r = find.ExecuteReader();
            if (r.Read()) product = ProductRepository.Map(r);
        }
        if (product is null) throw new InvalidOperationException($"Produk {dto.ProductBarcode} untuk transfer tidak ditemukan di host.");
        if (product.IsStockless) throw new InvalidOperationException("Produk jasa tidak dapat ditransfer.");
        long Location(string code)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id FROM stock_locations WHERE code=$c COLLATE NOCASE AND active=1";
            cmd.AddParam("$c", code);
            return cmd.ExecuteScalar() is long id ? id : throw new InvalidOperationException($"Lokasi {code} tidak ditemukan di host.");
        }
        var fromId = Location(dto.FromLocationCode);
        var toId = Location(dto.ToLocationCode);
        if (fromId == toId) throw new InvalidOperationException("Lokasi asal dan tujuan transfer sama.");
        long defaultId;
        using (var def = conn.CreateCommand())
        {
            def.Transaction = tx;
            def.CommandText = "SELECT id FROM stock_locations WHERE is_default=1 LIMIT 1";
            defaultId = Convert.ToInt64(def.ExecuteScalar());
        }
        long sourceStock;
        using (var read = conn.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = fromId == defaultId
                ? "SELECT stock FROM products WHERE id=$p"
                : "SELECT COALESCE((SELECT stock FROM product_stock WHERE product_id=$p AND location_id=$l),0)";
            read.AddParam("$p", product.Id);
            if (fromId != defaultId) read.AddParam("$l", fromId);
            sourceStock = Convert.ToInt64(read.ExecuteScalar());
        }
        if (sourceStock < dto.Qty)
            throw new InvalidOperationException($"Stok {product.Name} di lokasi asal host hanya {sourceStock:N0}.");
        var now = Db.Iso(DateTime.Now);
        void Exec(string sql, params (string Name, object Value)[] args)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx; cmd.CommandText = sql;
            foreach (var arg in args) cmd.AddParam(arg.Name, arg.Value);
            cmd.ExecuteNonQuery();
        }
        if (fromId == defaultId)
        {
            Exec("UPDATE products SET stock=stock-$q, updated_at=$now WHERE id=$p", ("$q", dto.Qty), ("$now", now), ("$p", product.Id));
            long batchTotal;
            using (var b = conn.CreateCommand())
            {
                b.Transaction = tx; b.CommandText = "SELECT COALESCE(SUM(qty_remaining),0) FROM product_batches WHERE product_id=$p";
                b.AddParam("$p", product.Id); batchTotal = Convert.ToInt64(b.ExecuteScalar());
            }
            if (batchTotal >= dto.Qty) StockBatchLedger.Take(conn, tx, product.Id, dto.Qty);
        }
        else
        {
            Exec("UPDATE product_stock SET stock=stock-$q, updated_at=$now WHERE product_id=$p AND location_id=$l",
                ("$q", dto.Qty), ("$now", now), ("$p", product.Id), ("$l", fromId));
        }
        if (toId == defaultId)
        {
            Exec("UPDATE products SET stock=stock+$q, updated_at=$now WHERE id=$p", ("$q", dto.Qty), ("$now", now), ("$p", product.Id));
            StockBatchLedger.Add(conn, tx, product.Id, dto.Qty, product.CostPrice);
        }
        else
        {
            Exec("""
                INSERT INTO product_stock(product_id,location_id,stock,min_stock,updated_at)
                VALUES($p,$l,$q,0,$now)
                ON CONFLICT(product_id,location_id) DO UPDATE SET stock=stock+excluded.stock, updated_at=excluded.updated_at
                """, ("$p", product.Id), ("$l", toId), ("$q", dto.Qty), ("$now", now));
        }
        var number = string.IsNullOrWhiteSpace(dto.Number) ? "TRF-SYNC-" + dto.SyncUuid[..8].ToUpperInvariant() : dto.Number;
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx; check.CommandText = "SELECT COUNT(*) FROM stock_transfers WHERE number=$n";
            check.AddParam("$n", number);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) number += "-" + dto.SyncUuid[..4].ToUpperInvariant();
        }
        using (var insert = conn.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO stock_transfers(number,product_id,from_location_id,to_location_id,qty,unit_cost,note,operator_name,sync_uuid,created_at)
                VALUES($n,$p,$f,$t,$q,$c,$note,$op,$uuid,$created)
                """;
            insert.AddParam("$n", number); insert.AddParam("$p", product.Id);
            insert.AddParam("$f", fromId); insert.AddParam("$t", toId); insert.AddParam("$q", dto.Qty);
            insert.AddParam("$c", dto.UnitCost); insert.AddParam("$note", dto.Note ?? "");
            insert.AddParam("$op", dto.OperatorName ?? ""); insert.AddParam("$uuid", dto.SyncUuid);
            insert.AddParam("$created", Db.Iso(dto.CreatedAt == default ? DateTime.Now : dto.CreatedAt));
            insert.ExecuteNonQuery();
        }
        ProductRepository.InsertMovement(conn, product.Id, -dto.Qty, "transfer-sync", number, product.CostPrice, "Transfer dari terminal", tx);
        ProductRepository.InsertMovement(conn, product.Id, dto.Qty, "transfer-sync", number, product.CostPrice, "Transfer dari terminal", tx);
        using (var inbox = conn.CreateCommand())
        {
            inbox.Transaction = tx;
            inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
            inbox.AddParam("$u", "transfer:" + dto.SyncUuid); inbox.AddParam("$now", now);
            inbox.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "stock_transfer", dto.SyncUuid, "upsert", new { dto.ProductBarcode, dto.Qty, dto.FromLocationCode, dto.ToLocationCode });
        return true;
    }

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
        inbox.AddParam("$u", "gift_card:" + dto.Code.Trim().ToUpperInvariant() + ":" + incomingUpdated); inbox.AddParam("$now", now);
        inbox.ExecuteNonQuery();
        SyncRepository.LogChange(conn, tx, "gift_card", dto.Code ?? "", "upsert", new { dto.Code, dto.Balance });
        return true;
    }

    public static void ApplyRemotePurchaseOrder(SqliteConnection conn, SqliteTransaction tx, LanPurchaseOrderDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("PO sinkronisasi tanpa UUID.");
        if (dto.Items.Count == 0) throw new InvalidOperationException("PO sinkronisasi tidak memiliki item.");
        var now = Db.Iso(DateTime.Now);
        if (string.IsNullOrWhiteSpace(dto.SupplierName)) throw new InvalidOperationException("PO sinkronisasi tanpa pemasok.");
        long supplierId;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id FROM suppliers WHERE name=$n COLLATE NOCASE LIMIT 1";
            find.AddParam("$n", dto.SupplierName.Trim());
            if (find.ExecuteScalar() is long sid) supplierId = sid;
            else
            {
                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO suppliers(name,phone,address,note,is_active,created_at,updated_at,sync_uuid)
                    VALUES($n,$p,$a,'Dari sinkronisasi terminal',1,$now,$now,$uuid)
                    """;
                insert.AddParam("$n", dto.SupplierName.Trim()); insert.AddParam("$p", dto.SupplierPhone ?? "");
                insert.AddParam("$a", dto.SupplierAddress ?? ""); insert.AddParam("$now", now);
                insert.AddParam("$uuid", SyncIds.NewUuid());
                insert.ExecuteNonQuery();
                using var newId = conn.CreateCommand();
                newId.Transaction = tx; newId.CommandText = "SELECT last_insert_rowid()";
                supplierId = Convert.ToInt64(newId.ExecuteScalar());
            }
        }
        long outletId = OutletRepository.GetCurrentId(conn, tx);
        if (!string.IsNullOrWhiteSpace(dto.OutletCode))
        {
            using var findOutlet = conn.CreateCommand();
            findOutlet.Transaction = tx;
            findOutlet.CommandText = "SELECT id FROM outlets WHERE code=$c COLLATE NOCASE LIMIT 1";
            findOutlet.AddParam("$c", dto.OutletCode.Trim());
            if (findOutlet.ExecuteScalar() is long oid) outletId = oid;
        }
        long? existingPo = null;
        string existingNumber = "";
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id,number FROM purchase_orders WHERE sync_uuid=$u LIMIT 1";
            find.AddParam("$u", dto.SyncUuid);
            using var r = find.ExecuteReader();
            if (r.Read()) { existingPo = r.GetInt64(0); existingNumber = r.GetString(1); }
        }
        var number = string.IsNullOrWhiteSpace(dto.Number) ? "PO-SYNC-" + dto.SyncUuid[..8].ToUpperInvariant() : dto.Number.Trim();
        if (existingPo is not null) number = existingNumber;
        else
        {
            using var check = conn.CreateCommand();
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM purchase_orders WHERE number=$n";
            check.AddParam("$n", number);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) number += "-" + dto.SyncUuid[..4].ToUpperInvariant();
        }
        long poId;
        if (existingPo is null)
        {
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO purchase_orders(number,supplier_id,status,order_date,expected_date,received_at,note,total,
                    created_at,updated_at,sync_uuid,outlet_id)
                VALUES($number,$supplier,$status,$order,$expected,$received,$note,$total,$now,$now,$uuid,$outlet)
                RETURNING id
                """;
            insert.AddParam("$number", number); insert.AddParam("$supplier", supplierId);
            insert.AddParam("$status", dto.Status is "Draft" or "Ordered" or "Cancelled" or "PartiallyReceived" or "Received" ? dto.Status : "Draft");
            insert.AddParam("$order", Db.Iso(dto.OrderDate == default ? DateTime.Now : dto.OrderDate));
            insert.AddParam("$expected", dto.ExpectedDate.HasValue ? Db.Iso(dto.ExpectedDate.Value) : null);
            insert.AddParam("$received", dto.ReceivedAt.HasValue ? Db.Iso(dto.ReceivedAt.Value) : null);
            insert.AddParam("$note", dto.Note ?? ""); insert.AddParam("$total", dto.Total);
            insert.AddParam("$now", now); insert.AddParam("$uuid", dto.SyncUuid); insert.AddParam("$outlet", outletId);
            poId = Convert.ToInt64(insert.ExecuteScalar());
        }
        else
        {
            poId = existingPo.Value;
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE purchase_orders SET supplier_id=$supplier, status=$status, order_date=$order,
                    expected_date=$expected, received_at=$received, note=$note, total=$total, updated_at=$now,
                    outlet_id=$outlet WHERE id=$id
                """;
            update.AddParam("$supplier", supplierId);
            update.AddParam("$status", dto.Status is "Draft" or "Ordered" or "Cancelled" or "PartiallyReceived" or "Received" ? dto.Status : "Draft");
            update.AddParam("$order", Db.Iso(dto.OrderDate == default ? DateTime.Now : dto.OrderDate));
            update.AddParam("$expected", dto.ExpectedDate.HasValue ? Db.Iso(dto.ExpectedDate.Value) : null);
            update.AddParam("$received", dto.ReceivedAt.HasValue ? Db.Iso(dto.ReceivedAt.Value) : null);
            update.AddParam("$note", dto.Note ?? ""); update.AddParam("$total", dto.Total);
            update.AddParam("$now", now); update.AddParam("$outlet", outletId); update.AddParam("$id", poId);
            update.ExecuteNonQuery();
        }
        var existingReceived = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        using (var read = conn.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = """
                SELECT barcode || '|' || COALESCE(unit_name,''), received_qty
                FROM purchase_order_items WHERE purchase_order_id=$id
                """;
            read.AddParam("$id", poId);
            using var r = read.ExecuteReader();
            while (r.Read()) existingReceived[r.GetString(0)] = r.GetInt64(1);
        }
        using (var clear = conn.CreateCommand())
        {
            clear.Transaction = tx;
            clear.CommandText = "DELETE FROM purchase_order_items WHERE purchase_order_id=$id";
            clear.AddParam("$id", poId);
            clear.ExecuteNonQuery();
        }
        long computedTotal = 0;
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
            if (product is null) throw new InvalidOperationException($"Produk \"{item.Name}\" ({item.Barcode}) untuk PO tidak ditemukan di host.");
            long? unitId = null;
            var factor = item.UnitFactor < 1 ? 1 : item.UnitFactor;
            if (!string.IsNullOrWhiteSpace(item.UnitName) && !item.UnitName.Equals(product.Unit, StringComparison.OrdinalIgnoreCase))
            {
                using var unit = conn.CreateCommand();
                unit.Transaction = tx;
                unit.CommandText = "SELECT id FROM product_units WHERE product_id=$p AND name=$n COLLATE NOCASE LIMIT 1";
                unit.AddParam("$p", product.Id); unit.AddParam("$n", item.UnitName.Trim());
                if (unit.ExecuteScalar() is long uid) unitId = uid;
            }
            var received = Math.Clamp(item.ReceivedQty, 0, item.Qty);
            var key = item.Barcode.Trim() + "|" + (string.IsNullOrWhiteSpace(item.UnitName) ? product.Unit : item.UnitName.Trim());
            var previous = existingReceived.TryGetValue(key, out var old) ? old : 0L;
            var delta = received - previous;
            if (delta > 0 && !product.IsStockless)
            {
                var qtyBase = checked(delta * factor);
                var oldStock = product.Stock;
                var newStock = checked(oldStock + qtyBase);
                var baseCost = Money.Round((decimal)item.UnitCost / factor);
                var newCost = oldStock <= 0 ? baseCost : Money.Round(((decimal)oldStock * product.CostPrice + (decimal)qtyBase * baseCost) / newStock);
                using (var updateStock = conn.CreateCommand())
                {
                    updateStock.Transaction = tx;
                    updateStock.CommandText = "UPDATE products SET stock=$stock, cost_price=$cost, updated_at=$now WHERE id=$id";
                    updateStock.AddParam("$stock", newStock); updateStock.AddParam("$cost", newCost);
                    updateStock.AddParam("$now", now); updateStock.AddParam("$id", product.Id);
                    updateStock.ExecuteNonQuery();
                }
                StockBatchLedger.Add(conn, tx, product.Id, qtyBase, baseCost);
                ProductRepository.InsertMovement(conn, product.Id, qtyBase, "po-sync", number, baseCost, "Penerimaan PO dari terminal", tx);
                SupplierProductRepository.RecordPurchasePrice(conn, tx, product.Id, supplierId, baseCost, item.Barcode);
            }
            var lineTotal = checked(item.Qty * item.UnitCost);
            computedTotal = checked(computedTotal + lineTotal);
            using var insertItem = conn.CreateCommand();
            insertItem.Transaction = tx;
            insertItem.CommandText = """
                INSERT INTO purchase_order_items(purchase_order_id,product_id,barcode,name,qty,unit_cost,received_qty,line_total,unit_id,unit_name,unit_factor)
                VALUES($po,$product,$barcode,$name,$qty,$cost,$received,$total,$unitId,$unitName,$factor)
                """;
            insertItem.AddParam("$po", poId); insertItem.AddParam("$product", product.Id);
            insertItem.AddParam("$barcode", item.Barcode.Trim()); insertItem.AddParam("$name", item.Name ?? product.Name);
            insertItem.AddParam("$qty", item.Qty); insertItem.AddParam("$cost", item.UnitCost);
            insertItem.AddParam("$received", received); insertItem.AddParam("$total", lineTotal);
            insertItem.AddParam("$unitId", unitId);
            insertItem.AddParam("$unitName", string.IsNullOrWhiteSpace(item.UnitName) ? product.Unit : item.UnitName.Trim());
            insertItem.AddParam("$factor", factor);
            insertItem.ExecuteNonQuery();
        }
        using (var fixTotal = conn.CreateCommand())
        {
            fixTotal.Transaction = tx;
            fixTotal.CommandText = "UPDATE purchase_orders SET total=$total WHERE id=$id";
            fixTotal.AddParam("$total", computedTotal); fixTotal.AddParam("$id", poId);
            fixTotal.ExecuteNonQuery();
        }
        using (var inbox = conn.CreateCommand())
        {
            inbox.Transaction = tx;
            inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
            inbox.AddParam("$u", "po:" + dto.SyncUuid); inbox.AddParam("$now", now);
            inbox.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "purchase_order", dto.SyncUuid, "upsert", new { number, total = computedTotal });
    }

    public static bool ApplyRemoteSupplierInvoice(SqliteConnection conn, SqliteTransaction tx, LanSupplierInvoiceDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Faktur pemasok sinkronisasi tanpa UUID.");
        if (string.IsNullOrWhiteSpace(dto.SupplierName)) throw new InvalidOperationException("Faktur pemasok tanpa nama pemasok.");
        var now = Db.Iso(DateTime.Now);
        long supplierId;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT id FROM suppliers WHERE name=$n COLLATE NOCASE LIMIT 1";
            find.AddParam("$n", dto.SupplierName.Trim());
            if (find.ExecuteScalar() is long sid) supplierId = sid;
            else
            {
                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO suppliers(name,phone,address,note,is_active,created_at,updated_at,sync_uuid)
                    VALUES($n,$p,$a,'Dari sinkronisasi terminal',1,$now,$now,$uuid)
                    """;
                insert.AddParam("$n", dto.SupplierName.Trim()); insert.AddParam("$p", dto.SupplierPhone ?? "");
                insert.AddParam("$a", dto.SupplierAddress ?? ""); insert.AddParam("$now", now);
                insert.AddParam("$uuid", SyncIds.NewUuid());
                insert.ExecuteNonQuery();
                using var idCmd = conn.CreateCommand();
                idCmd.Transaction = tx; idCmd.CommandText = "SELECT last_insert_rowid()";
                supplierId = Convert.ToInt64(idCmd.ExecuteScalar());
            }
        }
        long? poId = null;
        if (!string.IsNullOrWhiteSpace(dto.PurchaseOrderNumber))
        {
            using var findPo = conn.CreateCommand();
            findPo.Transaction = tx;
            findPo.CommandText = "SELECT id FROM purchase_orders WHERE number=$n LIMIT 1";
            findPo.AddParam("$n", dto.PurchaseOrderNumber.Trim());
            if (findPo.ExecuteScalar() is long pid) poId = pid;
        }
        long outletId = OutletRepository.GetCurrentId(conn, tx);
        if (!string.IsNullOrWhiteSpace(dto.OutletCode))
        {
            using var findOutlet = conn.CreateCommand();
            findOutlet.Transaction = tx;
            findOutlet.CommandText = "SELECT id FROM outlets WHERE code=$c COLLATE NOCASE LIMIT 1";
            findOutlet.AddParam("$c", dto.OutletCode.Trim());
            if (findOutlet.ExecuteScalar() is long oid) outletId = oid;
        }
        long? existing = null;
        string existingNumber = "";
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT id,number FROM supplier_invoices
                WHERE sync_uuid=$u OR ($ref<>'' AND supplier_id=$s AND supplier_reference=$ref)
                ORDER BY CASE WHEN sync_uuid=$u THEN 0 ELSE 1 END LIMIT 1
                """;
            find.AddParam("$u", dto.SyncUuid); find.AddParam("$s", supplierId);
            find.AddParam("$ref", (dto.SupplierReference ?? "").Trim());
            using var r = find.ExecuteReader();
            if (r.Read()) { existing = r.GetInt64(0); existingNumber = r.GetString(1); }
        }
        if (existing is null)
        {
            var number = string.IsNullOrWhiteSpace(dto.Number) ? "BILL-SYNC-" + dto.SyncUuid[..8].ToUpperInvariant() : dto.Number.Trim();
            using (var check = conn.CreateCommand())
            {
                check.Transaction = tx;
                check.CommandText = "SELECT COUNT(*) FROM supplier_invoices WHERE number=$n";
                check.AddParam("$n", number);
                if (Convert.ToInt64(check.ExecuteScalar()) > 0) number += "-" + dto.SyncUuid[..4].ToUpperInvariant();
            }
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO supplier_invoices(number,supplier_id,purchase_order_id,supplier_reference,invoice_date,due_date,total,note,sync_uuid)
                VALUES($number,$supplier,$po,$ref,$date,$due,$total,$note,$uuid)
                """;
            insert.AddParam("$number", number); insert.AddParam("$supplier", supplierId);
            insert.AddParam("$po", poId); insert.AddParam("$ref", (dto.SupplierReference ?? "").Trim());
            insert.AddParam("$date", Db.Iso(dto.InvoiceDate == default ? DateTime.Today : dto.InvoiceDate.Date));
            insert.AddParam("$due", Db.Iso(dto.DueDate == default ? DateTime.Today : dto.DueDate.Date));
            insert.AddParam("$total", dto.Total); insert.AddParam("$note", dto.Note ?? "");
            insert.AddParam("$uuid", dto.SyncUuid);
            insert.ExecuteNonQuery();
        }
        else
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE supplier_invoices SET supplier_id=$supplier, purchase_order_id=$po, supplier_reference=$ref,
                    invoice_date=$date, due_date=$due, total=$total, note=$note, sync_uuid=CASE WHEN sync_uuid='' THEN $uuid ELSE sync_uuid END
                WHERE id=$id
                """;
            update.AddParam("$id", existing.Value); update.AddParam("$supplier", supplierId);
            update.AddParam("$po", poId); update.AddParam("$ref", (dto.SupplierReference ?? "").Trim());
            update.AddParam("$date", Db.Iso(dto.InvoiceDate == default ? DateTime.Today : dto.InvoiceDate.Date));
            update.AddParam("$due", Db.Iso(dto.DueDate == default ? DateTime.Today : dto.DueDate.Date));
            update.AddParam("$total", dto.Total); update.AddParam("$note", dto.Note ?? "");
            update.AddParam("$uuid", dto.SyncUuid);
            update.ExecuteNonQuery();
        }
        using (var inbox = conn.CreateCommand())
        {
            inbox.Transaction = tx;
            inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
            inbox.AddParam("$u", "supplier_invoice:" + dto.SyncUuid); inbox.AddParam("$now", now);
            inbox.ExecuteNonQuery();
        }
        SyncRepository.LogChange(conn, tx, "supplier_invoice", dto.SyncUuid, "upsert", new { dto.Number, dto.Total });
        return true;
    }

    public static bool ApplyRemoteSupplierPayment(SqliteConnection conn, SqliteTransaction tx, LanSupplierPaymentDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Pembayaran pemasok sinkronisasi tanpa UUID.");
        if (dto.Amount <= 0) throw new InvalidOperationException("Nominal pembayaran pemasok sinkronisasi tidak valid.");
        var now = Db.Iso(DateTime.Now);
        using (var exists = conn.CreateCommand())
        {
            exists.Transaction = tx;
            exists.CommandText = "SELECT COUNT(*) FROM supplier_payments WHERE sync_uuid=$u";
            exists.AddParam("$u", dto.SyncUuid);
            if (Convert.ToInt64(exists.ExecuteScalar()) > 0) return false;
        }
        long invoiceId;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT id FROM supplier_invoices
                WHERE ($uuid<>'' AND sync_uuid=$uuid) OR ($num<>'' AND number=$num)
                ORDER BY CASE WHEN $uuid<>'' AND sync_uuid=$uuid THEN 0 ELSE 1 END LIMIT 1
                """;
            find.AddParam("$uuid", dto.InvoiceSyncUuid ?? ""); find.AddParam("$num", dto.InvoiceNumber ?? "");
            var value = find.ExecuteScalar() ?? throw new InvalidOperationException($"Faktur pemasok {dto.InvoiceNumber} untuk pembayaran tidak ditemukan di host.");
            invoiceId = Convert.ToInt64(value);
        }
        using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO supplier_payments(invoice_id,amount,method,reference,created_at,shift_id,sync_uuid)
            VALUES($id,$amount,$method,$ref,$created,NULL,$uuid)
            """;
        insert.AddParam("$id", invoiceId); insert.AddParam("$amount", dto.Amount);
        insert.AddParam("$method", dto.Method is "Tunai" or "Transfer" ? dto.Method : "Transfer");
        insert.AddParam("$ref", dto.Reference ?? "");
        insert.AddParam("$created", Db.Iso(dto.CreatedAt == default ? DateTime.Now : dto.CreatedAt));
        insert.AddParam("$uuid", dto.SyncUuid);
        insert.ExecuteNonQuery();
        using var inbox = conn.CreateCommand();
        inbox.Transaction = tx;
        inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
        inbox.AddParam("$u", "supplier_payment:" + dto.SyncUuid); inbox.AddParam("$now", now);
        inbox.ExecuteNonQuery();
        SyncRepository.LogChange(conn, tx, "supplier_payment", dto.SyncUuid, "upsert", new { dto.InvoiceNumber, dto.Amount, dto.Method });
        return true;
    }

    public static bool ApplyRemoteSupplierReturn(SqliteConnection conn, SqliteTransaction tx, LanSupplierReturnDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Retur pemasok sinkronisasi tanpa UUID.");
        var now = Db.Iso(DateTime.Now);
        using (var exists = conn.CreateCommand())
        {
            exists.Transaction = tx;
            exists.CommandText = "SELECT COUNT(*) FROM supplier_returns WHERE sync_uuid=$u";
            exists.AddParam("$u", dto.SyncUuid);
            if (Convert.ToInt64(exists.ExecuteScalar()) > 0) return false;
        }
        long invoiceId;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT id FROM supplier_invoices
                WHERE ($uuid<>'' AND sync_uuid=$uuid) OR ($num<>'' AND number=$num)
                ORDER BY CASE WHEN $uuid<>'' AND sync_uuid=$uuid THEN 0 ELSE 1 END LIMIT 1
                """;
            find.AddParam("$uuid", dto.InvoiceSyncUuid ?? ""); find.AddParam("$num", dto.InvoiceNumber ?? "");
            var value = find.ExecuteScalar() ?? throw new InvalidOperationException($"Faktur pemasok {dto.InvoiceNumber} untuk retur tidak ditemukan di host.");
            invoiceId = Convert.ToInt64(value);
        }
        var number = string.IsNullOrWhiteSpace(dto.Number) ? "PR-SYNC-" + dto.SyncUuid[..8].ToUpperInvariant() : dto.Number.Trim();
        using (var check = conn.CreateCommand())
        {
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM supplier_returns WHERE number=$n";
            check.AddParam("$n", number);
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) number += "-" + dto.SyncUuid[..4].ToUpperInvariant();
        }
        using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO supplier_returns(number,invoice_id,total,refund_amount,refund_method,note,created_at,shift_id,sync_uuid)
            VALUES($number,$invoice,$total,$refund,$method,$note,$created,NULL,$uuid)
            """;
        insert.AddParam("$number", number); insert.AddParam("$invoice", invoiceId);
        insert.AddParam("$total", dto.Total); insert.AddParam("$refund", dto.RefundAmount);
        insert.AddParam("$method", dto.RefundAmount > 0 ? dto.RefundMethod ?? "" : "");
        insert.AddParam("$note", dto.Note ?? "");
        insert.AddParam("$created", Db.Iso(dto.CreatedAt == default ? DateTime.Now : dto.CreatedAt));
        insert.AddParam("$uuid", dto.SyncUuid);
        insert.ExecuteNonQuery();
        using var inbox = conn.CreateCommand();
        inbox.Transaction = tx;
        inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
        inbox.AddParam("$u", "supplier_return:" + dto.SyncUuid); inbox.AddParam("$now", now);
        inbox.ExecuteNonQuery();
        SyncRepository.LogChange(conn, tx, "supplier_return", dto.SyncUuid, "upsert", new { dto.Number, dto.Total, dto.RefundAmount });
        return true;
    }

    public static bool ApplyRemoteSupplierRefund(SqliteConnection conn, SqliteTransaction tx, LanSupplierRefundDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SyncUuid)) throw new InvalidOperationException("Refund pemasok sinkronisasi tanpa UUID.");
        if (dto.Amount <= 0) throw new InvalidOperationException("Nominal refund pemasok tidak valid.");
        var now = Db.Iso(DateTime.Now);
        using (var exists = conn.CreateCommand())
        {
            exists.Transaction = tx;
            exists.CommandText = "SELECT COUNT(*) FROM supplier_refund_receipts WHERE sync_uuid=$u";
            exists.AddParam("$u", dto.SyncUuid);
            if (Convert.ToInt64(exists.ExecuteScalar()) > 0) return false;
        }
        long invoiceId;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = """
                SELECT id FROM supplier_invoices
                WHERE ($uuid<>'' AND sync_uuid=$uuid) OR ($num<>'' AND number=$num)
                ORDER BY CASE WHEN $uuid<>'' AND sync_uuid=$uuid THEN 0 ELSE 1 END LIMIT 1
                """;
            find.AddParam("$uuid", dto.InvoiceSyncUuid ?? ""); find.AddParam("$num", dto.InvoiceNumber ?? "");
            var value = find.ExecuteScalar() ?? throw new InvalidOperationException($"Faktur pemasok {dto.InvoiceNumber} untuk refund tidak ditemukan di host.");
            invoiceId = Convert.ToInt64(value);
        }
        using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO supplier_refund_receipts(invoice_id,amount,method,reference,created_at,shift_id,sync_uuid)
            VALUES($id,$amount,$method,$ref,$created,NULL,$uuid)
            """;
        insert.AddParam("$id", invoiceId); insert.AddParam("$amount", dto.Amount);
        insert.AddParam("$method", dto.Method is "Tunai" or "Transfer" ? dto.Method : "Transfer");
        insert.AddParam("$ref", dto.Reference ?? "");
        insert.AddParam("$created", Db.Iso(dto.CreatedAt == default ? DateTime.Now : dto.CreatedAt));
        insert.AddParam("$uuid", dto.SyncUuid);
        insert.ExecuteNonQuery();
        using var inbox = conn.CreateCommand();
        inbox.Transaction = tx;
        inbox.CommandText = "INSERT OR IGNORE INTO sync_inbox(operation_uuid,device_id,applied_at) VALUES($u,'terminal',$now)";
        inbox.AddParam("$u", "supplier_refund:" + dto.SyncUuid); inbox.AddParam("$now", now);
        inbox.ExecuteNonQuery();
        SyncRepository.LogChange(conn, tx, "supplier_refund", dto.SyncUuid, "upsert", new { dto.InvoiceNumber, dto.Amount, dto.Method });
        return true;
    }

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

    public static long CurrentChangeSeq(SqliteConnection conn, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COALESCE(MAX(seq),0) FROM sync_change_log";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }
}
