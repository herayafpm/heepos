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
public sealed partial class LanSyncService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly SettingsRepository _settings;
    private readonly SyncRepository _sync = new();

    public LanSyncService(SettingsRepository settings) => _settings = settings;

    public static string EnsurePairCode(SettingsRepository settings)
    {
        var existing = settings.SyncPairCode.Trim();
        if (!string.IsNullOrWhiteSpace(existing))
        {
            // Kode lama 4-7 karakter dimigrasikan otomatis ke kode acak 12 karakter.
            if (!IsLegacyPairCode(existing))
                return existing;
            AppLog.Warning("lan", "Kode pasangan lama (<8 karakter) dimigrasikan otomatis ke kode 12 karakter.");
        }
        var code = GeneratePairCode();
        settings.SyncPairCode = code;
        return code;
    }

    public const int MinPairCodeLength = 8;
    public const int LegacyMinPairCodeLength = 4;
    public const int GeneratedPairCodeLength = 12;
    public const int GeneratedDashboardTokenLength = 20;
    public const int GeneratedOutletSecretLength = 20;
    public const int MinOutletSecretLength = 8;
    private const string PairCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>Membuat kode pasangan acak 12 karakter (sekitar 60 bit) tanpa karakter ambigu.</summary>
    public static string GeneratePairCode() => GenerateCode(GeneratedPairCodeLength);

    /// <summary>Token dasbor acak terpisah dari kode pasangan sinkronisasi tulis.</summary>
    public static string GenerateDashboardToken() => GenerateCode(GeneratedDashboardTokenLength);

    /// <summary>Rahasia acak per outlet untuk otorisasi sinkronisasi tambahan.</summary>
    public static string GenerateOutletSecret() => GenerateCode(GeneratedOutletSecretLength);

    /// <summary>Membaca peta rahasia outlet (JSON objek kode->rahasia) dari pengaturan host.</summary>
    public static Dictionary<string, string> ParseOutletSecrets(string? json)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return result;
        Dictionary<string, string>? parsed;
        try { parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json); }
        catch (JsonException ex) { throw new InvalidOperationException("Format rahasia outlet host tidak valid.", ex); }
        if (parsed is null) return result;
        foreach (var pair in parsed)
        {
            var code = (pair.Key ?? "").Trim().ToUpperInvariant();
            var secret = (pair.Value ?? "").Trim();
            if (code.Length is < 2 or > 20 || secret.Length < MinOutletSecretLength)
                throw new InvalidOperationException($"Rahasia outlet untuk kode '{pair.Key}' tidak valid (rahasia minimal {MinOutletSecretLength} karakter).");
            result[code] = secret;
        }
        return result;
    }

    public static string SerializeOutletSecrets(IReadOnlyDictionary<string, string> secrets)
    {
        var ordered = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in secrets) ordered[pair.Key.Trim().ToUpperInvariant()] = pair.Value.Trim();
        return JsonSerializer.Serialize(ordered);
    }

    /// <summary>Format editor host: "KODE=RAHASIA; KODE2=RAHASIA2" atau dipisah baris.</summary>
    public static string FormatOutletSecretsEditor(string? json)
        => string.Join("; ", ParseOutletSecrets(json).Select(p => p.Key + "=" + p.Value));

    /// <summary>Mengubah teks editor host menjadi JSON peta rahasia outlet yang tervalidasi.</summary>
    public static string ParseOutletSecretsEditor(string? text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) return "";
        foreach (var raw in text.Split([';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var item = raw.Trim();
            if (item.Length == 0) continue;
            var separator = item.IndexOf('=');
            if (separator <= 0) throw new InvalidOperationException("Format rahasia outlet harus KODE=RAHASIA, dipisahkan ';'.");
            var code = item[..separator].Trim().ToUpperInvariant();
            var secret = item[(separator + 1)..].Trim();
            if (code.Length is < 2 or > 20)
                throw new InvalidOperationException($"Kode outlet '{code}' harus 2-20 karakter.");
            if (secret.Length < MinOutletSecretLength)
                throw new InvalidOperationException($"Rahasia outlet untuk {code} minimal {MinOutletSecretLength} karakter.");
            if (!result.TryAdd(code, secret))
                throw new InvalidOperationException($"Kode outlet {code} duplikat pada rahasia outlet.");
        }
        return result.Count == 0 ? "" : SerializeOutletSecrets(result);
    }

    /// <summary>Validasi rahasia outlet terminal (kosong berarti tidak memakai rahasia tambahan).</summary>
    public static string NormalizeTerminalOutletSecret(string? secret)
    {
        var value = (secret ?? "").Trim();
        if (value.Length == 0) return "";
        if (value.Length < MinOutletSecretLength)
            throw new InvalidOperationException($"Rahasia outlet minimal {MinOutletSecretLength} karakter (atau kosongkan).");
        if (value.Length > 128) throw new InvalidOperationException("Rahasia outlet terlalu panjang (maksimal 128 karakter).");
        return value;
    }

    private static string GenerateCode(int length)
    {
        var chars = new char[length];
        Span<byte> bytes = stackalloc byte[length];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        for (var i = 0; i < chars.Length; i++) chars[i] = PairCodeAlphabet[bytes[i] % PairCodeAlphabet.Length];
        return new string(chars);
    }

    public static string EnsureDashboardToken(SettingsRepository settings)
    {
        var existing = settings.DashboardToken.Trim();
        if (existing.Length >= 16 && !string.Equals(existing, settings.SyncPairCode.Trim(), StringComparison.OrdinalIgnoreCase))
            return existing;
        var token = GenerateDashboardToken();
        settings.DashboardToken = token;
        return token;
    }

    /// <summary>
    /// Mengenali kode pasangan lama 4-7 karakter hanya untuk migrasi otomatis;
    /// kode itu tidak lagi diterima untuk host, terminal, maupun validasi.
    /// </summary>
    public static bool IsLegacyPairCode(string? code)
    {
        var length = (code ?? "").Trim().Length;
        return length >= LegacyMinPairCodeLength && length < MinPairCodeLength;
    }

    /// <summary>Validasi kode pasangan; kode legacy 4-7 karakter sudah tidak didukung.</summary>
    public static void ValidatePairCode(string? code)
    {
        var length = (code ?? "").Trim().Length;
        if (length < MinPairCodeLength)
            throw new InvalidOperationException(
                "Kode pasangan minimal 8 karakter. Kode pasangan lama (<8 karakter) sudah tidak didukung; perbarui kode host dan terminal.");
    }

    public LanResponse SyncNow()
    {
        if (_settings.SyncMode != "terminal")
            throw new InvalidOperationException("Mode perangkat bukan Terminal. Atur mode di Pengaturan → Sinkronisasi.");
        var host = _settings.SyncHostAddress.Trim();
        if (host.Length == 0) throw new InvalidOperationException("Alamat host LAN belum diisi.");
        var pairCode = _settings.SyncPairCode.Trim();
        if (pairCode.Length == 0) throw new InvalidOperationException("Kode pasangan LAN belum diisi.");
        ValidatePairCode(pairCode);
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
            dto.GiftCardReservationId = sale.GiftCardAmount > 0
                ? GiftCardRepository.GetSaleReservationId(sale.Id)
                : "";
            dto.ShiftSyncUuid = ShiftSyncUuid(sale.ShiftId);
            dto.OutletCode = string.IsNullOrWhiteSpace(_settings.SyncOutletCode) ? OutletCode(sale.OutletId) : _settings.SyncOutletCode.Trim();
            sales.Add(dto);
            pendingSales.Add(entry);
        }
        var saleAdjustments = new List<LanSaleAdjustmentDto>();
        var pendingSaleAdjustments = new List<SyncOutboxEntry>();
        foreach (var entry in pending.Where(e => e.Entity == "sale_adjustment"))
        {
            try
            {
                var adjustment = JsonSerializer.Deserialize<LanSaleAdjustmentDto>(entry.Payload, JsonOptions);
                if (adjustment is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
                adjustment.OperationId = entry.OperationUuid;
                saleAdjustments.Add(adjustment);
                pendingSaleAdjustments.Add(entry);
            }
            catch (JsonException)
            {
                continue;
            }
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
            var operation = ParseGiftCardOperation(entry.Payload);
            if (operation is not null)
            {
                // Operasi delta dikirim satu per satu agar top up/penyesuaian tidak saling menimpa.
                var opGift = LoadGiftCardDto(operation.GiftCardId);
                if (opGift is null) { _sync.MarkOutboxSent([entry.Seq]); continue; }
                opGift.OperationId = entry.OperationUuid;
                opGift.OperationKind = operation.Kind;
                opGift.OperationDelta = operation.Delta;
                giftCards.Add(opGift); pendingGiftCards.Add(entry);
                continue;
            }
            // Payload lama berisi id numerik: kirim sebagai snapshot seperti versi sebelumnya.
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
            OutletSecret = _settings.SyncOutletSecret.Trim(),
            Token = _settings.SyncToken, SinceSeq = _settings.SyncLastHostSeq,
            Sales = sales, SaleAdjustments = saleAdjustments, Shifts = shifts, Products = products, Transfers = transfers,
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
        var acceptedSaleAdjustments = new HashSet<string>(response.AcceptedSaleAdjustmentUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedShifts = new HashSet<string>(response.AcceptedShiftUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedProducts = new HashSet<string>(response.AcceptedProductUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedTransfers = new HashSet<string>(response.AcceptedTransferUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedMembers = new HashSet<string>(response.AcceptedMemberUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedVouchers = new HashSet<string>(response.AcceptedVoucherUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedGiftCards = new HashSet<string>(response.AcceptedGiftCardUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedGiftOperations = new HashSet<string>(response.AcceptedGiftCardOperationIds, StringComparer.OrdinalIgnoreCase);
        var acceptedPurchaseOrders = new HashSet<string>(response.AcceptedPurchaseOrderUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedSupplierInvoices = new HashSet<string>(response.AcceptedSupplierInvoiceUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedSupplierPayments = new HashSet<string>(response.AcceptedSupplierPaymentUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedSupplierReturns = new HashSet<string>(response.AcceptedSupplierReturnUuids, StringComparer.OrdinalIgnoreCase);
        var acceptedSupplierRefunds = new HashSet<string>(response.AcceptedSupplierRefundUuids, StringComparer.OrdinalIgnoreCase);
        var sentSeqs = new List<long>();
        sentSeqs.AddRange(pendingSales.Where(e => acceptedSales.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingSaleAdjustments.Where(e => acceptedSaleAdjustments.Contains(e.OperationUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingShifts.Where(e => acceptedShifts.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingProducts.Where(e => acceptedProducts.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingTransfers.Where(e => acceptedTransfers.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingMembers.Where(e => acceptedMembers.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingVouchers.Where(e => acceptedVouchers.Contains(e.EntityUuid)).Select(e => e.Seq));
        var acceptedGiftCount = 0;
        foreach (var entry in pendingGiftCards)
        {
            var isOperation = ParseGiftCardOperation(entry.Payload) is not null;
            var accepted = isOperation
                ? (acceptedGiftOperations.Count > 0
                    ? acceptedGiftOperations.Contains(entry.OperationUuid)
                    : acceptedGiftCards.Contains(entry.EntityUuid))
                : acceptedGiftCards.Contains(entry.EntityUuid);
            if (accepted) { sentSeqs.Add(entry.Seq); acceptedGiftCount++; }
        }
        sentSeqs.AddRange(pendingPurchaseOrders.Where(e => acceptedPurchaseOrders.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingSupplierInvoices.Where(e => acceptedSupplierInvoices.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingSupplierPayments.Where(e => acceptedSupplierPayments.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingSupplierReturns.Where(e => acceptedSupplierReturns.Contains(e.EntityUuid)).Select(e => e.Seq));
        sentSeqs.AddRange(pendingSupplierRefunds.Where(e => acceptedSupplierRefunds.Contains(e.EntityUuid)).Select(e => e.Seq));
        if (sentSeqs.Count > 0) _sync.MarkOutboxSent(sentSeqs);
        foreach (var entry in pendingSales.Where(e => !acceptedSales.Contains(e.EntityUuid)))
            _sync.MarkOutboxFailed(entry.Seq, response.Error);
        foreach (var entry in pendingSaleAdjustments.Where(e => !acceptedSaleAdjustments.Contains(e.OperationUuid)))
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
        foreach (var entry in pendingGiftCards)
        {
            var isOperation = ParseGiftCardOperation(entry.Payload) is not null;
            var accepted = isOperation
                ? (acceptedGiftOperations.Count > 0
                    ? acceptedGiftOperations.Contains(entry.OperationUuid)
                    : acceptedGiftCards.Contains(entry.EntityUuid))
                : acceptedGiftCards.Contains(entry.EntityUuid);
            if (!accepted) _sync.MarkOutboxFailed(entry.Seq, response.Error);
        }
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
        if (saleAdjustments.Count > 0) parts.Add($"{acceptedSaleAdjustments.Count}/{saleAdjustments.Count} retur/batal penjualan");
        if (shifts.Count > 0) parts.Add($"{acceptedShifts.Count}/{shifts.Count} shift kas");
        if (products.Count > 0) parts.Add($"{acceptedProducts.Count}/{products.Count} produk");
        if (transfers.Count > 0) parts.Add($"{acceptedTransfers.Count}/{transfers.Count} transfer stok");
        if (members.Count > 0) parts.Add($"{acceptedMembers.Count}/{members.Count} member");
        if (vouchers.Count > 0) parts.Add($"{acceptedVouchers.Count}/{vouchers.Count} voucher");
        if (giftCards.Count > 0) parts.Add($"{acceptedGiftCount}/{giftCards.Count} gift card");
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

    /// <summary>True bila DTO membawa operasi delta idempoten (bukan snapshot lama).</summary>
    internal static bool IsGiftCardOperation(LanGiftCardDto dto)
        => !string.IsNullOrWhiteSpace(dto.OperationId) &&
           dto.OperationKind is "create" or "topup" or "adjust" or "refund" or "set_active";

    /// <summary>Format payload outbox gift card delta; null untuk payload lama (id numerik).</summary>
    internal static LanGiftCardOperation? ParseGiftCardOperation(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload) || !payload.TrimStart().StartsWith('{')) return null;
        try
        {
            var op = JsonSerializer.Deserialize<LanGiftCardOperation>(payload, JsonOptions);
            if (op is null || op.GiftCardId <= 0 || op.Kind is not ("create" or "topup" or "adjust" or "refund" or "set_active"))
                return null;
            return op;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Di mode Terminal, pembayaran gift card memerlukan host LAN terhubung (default)
    /// dan menahan saldo di host (reservasi) agar saldo kartu bersama tidak dipakai
    /// ganda. Bila fitur online dinonaktifkan, reservasi dicoba saat host tersedia
    /// tetapi kegagalan koneksi diabaikan.
    /// </summary>
    public static string? ReserveGiftCardForPayment(string code, long amount, SettingsRepository? settings = null)
    {
        settings ??= new SettingsRepository();
        if (settings.SyncMode != "terminal") return null;
        var required = settings.SyncGiftCardRequireOnline;
        var host = settings.SyncHostAddress.Trim();
        var pairCode = settings.SyncPairCode.Trim();
        if (host.Length == 0 || pairCode.Length == 0)
        {
            if (!required) return null;
            throw new InvalidOperationException(
                "Pembayaran Gift Card di mode Terminal memerlukan alamat host dan kode pasangan LAN agar saldo kartu tidak terpakai ganda.");
        }
        ValidatePairCode(pairCode);
        var reservationId = Guid.NewGuid().ToString("N");
        var device = new SyncRepository().EnsureDevice("terminal", settings.SyncDeviceName);
        var request = new LanRequest
        {
            Type = "gift_card_reserve",
            DeviceId = device.Id, DeviceName = settings.SyncDeviceName,
            OutletCode = settings.SyncOutletCode.Trim(), OutletSecret = settings.SyncOutletSecret.Trim(),
            Token = settings.SyncToken, ReservationId = reservationId,
            GiftCardCode = (code ?? "").Trim().ToUpperInvariant(), GiftCardAmount = amount
        };
        LanResponse response;
        try
        {
            response = SendRequest(host, pairCode, request, timeoutMs: 10000,
                useTls: settings.SyncTls,
                pinnedFingerprint: string.IsNullOrWhiteSpace(settings.SyncHostCert) ? null : settings.SyncHostCert,
                learnFingerprint: fp =>
                {
                    if (settings.SyncTls && string.IsNullOrWhiteSpace(settings.SyncHostCert))
                        settings.SyncHostCert = fp;
                });
        }
        catch (InvalidOperationException ex) when (!required)
        {
            AppLog.Warning("lan", "Reservasi gift card dilewati (host tidak terjangkau, mode offline diizinkan): " + ex.Message);
            return null;
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException(
                "Pembayaran Gift Card di mode Terminal memerlukan koneksi ke host LAN agar saldo kartu tidak terpakai ganda. " +
                "Sambungkan host lalu coba lagi, atau nonaktifkan 'Tolak pembayaran gift card saat host tidak terhubung' di Pengaturan → Sinkronisasi.",
                ex);
        }
        if (!string.IsNullOrWhiteSpace(response.Token) && response.Token != settings.SyncToken)
            settings.SyncToken = response.Token;
        if (!response.Ok) throw new InvalidOperationException("Reservasi gift card ditolak host: " + response.Error);
        return reservationId;
    }

    /// <summary>
    /// Melepas reservasi gift card di host secara best-effort ketika checkout gagal
    /// setelah reservasi berhasil dibuat. Kegagalan koneksi hanya dicatat; reservasi
    /// tetap akan kedaluwarsa otomatis dalam 15 menit.
    /// </summary>
    public static bool ReleaseGiftCardReservation(string? reservationId, SettingsRepository? settings = null)
    {
        if (string.IsNullOrWhiteSpace(reservationId)) return false;
        settings ??= new SettingsRepository();
        if (settings.SyncMode != "terminal") return false;
        var host = settings.SyncHostAddress.Trim();
        var pairCode = settings.SyncPairCode.Trim();
        if (host.Length == 0 || pairCode.Length == 0) return false;
        try
        {
            ValidatePairCode(pairCode);
            var device = new SyncRepository().EnsureDevice("terminal", settings.SyncDeviceName);
            var request = new LanRequest
            {
                Type = "gift_card_release",
                DeviceId = device.Id, DeviceName = settings.SyncDeviceName,
                OutletCode = settings.SyncOutletCode.Trim(), OutletSecret = settings.SyncOutletSecret.Trim(),
                Token = settings.SyncToken, ReservationId = reservationId.Trim()
            };
            var response = SendRequest(host, pairCode, request, timeoutMs: 10000,
                useTls: settings.SyncTls,
                pinnedFingerprint: string.IsNullOrWhiteSpace(settings.SyncHostCert) ? null : settings.SyncHostCert,
                learnFingerprint: fp =>
                {
                    if (settings.SyncTls && string.IsNullOrWhiteSpace(settings.SyncHostCert))
                        settings.SyncHostCert = fp;
                });
            if (!string.IsNullOrWhiteSpace(response.Token) && response.Token != settings.SyncToken)
                settings.SyncToken = response.Token;
            if (!response.Ok)
            {
                AppLog.Warning("lan", "Host menolak pelepasan reservasi gift card: " + response.Error);
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            AppLog.Warning("lan", "Pelepasan reservasi gift card gagal (akan kedaluwarsa otomatis): " + ex.Message);
            return false;
        }
    }

    public LanResponse TestConnection()
    {
        var host = _settings.SyncHostAddress.Trim();
        if (host.Length == 0) throw new InvalidOperationException("Alamat host LAN belum diisi.");
        ValidatePairCode(_settings.SyncPairCode);
        var response = SendRequest(host, _settings.SyncPairCode.Trim(),
            new LanRequest
            {
                Type = "ping", DeviceId = "", DeviceName = _settings.SyncDeviceName,
                OutletCode = _settings.SyncOutletCode.Trim(), OutletSecret = _settings.SyncOutletSecret.Trim()
            }, timeoutMs: 5000,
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
        using var client = new TcpClient();
        using var cancelClose = cts.Token.Register(() =>
        {
            try { client.Close(); } catch { }
        });
        SslStream? ssl = null;
        try
        {
            client.ConnectAsync(host, port, cts.Token).AsTask().GetAwaiter().GetResult();
            using var raw = client.GetStream();
            Stream stream = raw;
            string? observed = null;
            if (useTls)
            {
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
                stream = ssl;
            }
            var keyOutlet = (request.OutletCode ?? "").Trim().ToUpperInvariant();
            if (keyOutlet.Length == 0) keyOutlet = "PUSAT";
            var key = string.IsNullOrWhiteSpace(request.OutletSecret)
                ? LanCrypto.DeriveKey(pairCode)
                : LanCrypto.DeriveKey(pairCode, keyOutlet, request.OutletSecret);
            if (string.IsNullOrWhiteSpace(request.IssuedAtUtc))
                request.IssuedAtUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            var json = JsonSerializer.Serialize(request);
            LanCrypto.SendAsync(stream, json, key, cts.Token).GetAwaiter().GetResult();
            var reply = LanCrypto.ReceiveAsync(stream, key, cts.Token).GetAwaiter().GetResult();
            var response = JsonSerializer.Deserialize<LanResponse>(reply, JsonOptions)
                           ?? throw new InvalidOperationException("Balasan host kosong.");
            if (!string.Equals(response.RequestId, request.RequestId, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Balasan host tidak cocok dengan permintaan (kemungkinan replay). Perbarui host dan terminal ke versi yang sama.");
            // Pin hanya dipelajari setelah host membuktikan dirinya dengan balasan
            // berautentikasi AES-GCM dan RequestId yang cocok.
            if (useTls && response.Ok && string.IsNullOrWhiteSpace(pinnedFingerprint) && observed is not null)
                learnFingerprint?.Invoke(observed);
            return response;
        }
        catch (OperationCanceledException) { throw new InvalidOperationException("Host LAN tidak merespons (timeout). Periksa alamat, port, firewall, dan host aktif."); }
        catch (SocketException) when (cts.IsCancellationRequested) { throw new InvalidOperationException("Host LAN tidak merespons (timeout). Periksa alamat, port, firewall, dan host aktif."); }
        catch (IOException) when (cts.IsCancellationRequested) { throw new InvalidOperationException("Host LAN tidak merespons (timeout). Periksa alamat, port, firewall, dan host aktif."); }
        catch (ObjectDisposedException) when (cts.IsCancellationRequested) { throw new InvalidOperationException("Host LAN tidak merespons (timeout). Periksa alamat, port, firewall, dan host aktif."); }
        catch (SocketException ex) { throw new InvalidOperationException("Tidak dapat terhubung ke host LAN: " + ex.Message); }
        catch (AuthenticationException ex) { throw new InvalidOperationException("TLS LAN gagal: " + ex.Message + ". Periksa pengaturan TLS host/terminal dan fingerprint sertifikat host."); }
        catch (InvalidDataException ex) { throw new InvalidOperationException(ex.Message); }
        catch (EndOfStreamException) { throw new InvalidOperationException("Host menolak pesan: kode pasangan, rahasia outlet, atau TLS salah/koneksi ditutup."); }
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
}
