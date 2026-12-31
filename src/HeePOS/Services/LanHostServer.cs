using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

/// <summary>
/// Server LAN lokal (TCP + AES-256-GCM) untuk mode Host. Menerima penjualan terminal,
/// mengembalikan katalog terbaru dan perubahan sejak urutan terakhir.
/// </summary>
public sealed class LanHostServer : IDisposable
{
    private const int MaxConcurrentConnections = 32;
    private readonly SemaphoreSlim _connections = new(MaxConcurrentConnections, MaxConcurrentConnections);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private string _pairCode = "";
    private Dictionary<string, string> _outletSecrets = new(StringComparer.OrdinalIgnoreCase);
    private List<byte[]> _candidateKeys = new();
    private string _hostDeviceId = "";
    private string _hostName = "";
    private bool _useTls;
    private X509Certificate2? _certificate;
    private LanRateLimiter _rateLimiter = new();
    private LanRateLimiter _authLimiter = new();
    private LanReplayCache _replayCache = new();

    public int Port { get; private set; }
    public bool IsRunning => _listener is not null;
    public bool IsTls => _useTls;
    public string CertificateFingerprint { get; private set; } = "";
    public string LastError { get; private set; } = "";
    public event Action<string>? StatusChanged;

    public void Start(SettingsRepository settings, int? port = null)
    {
        if (IsRunning) Stop();
        var listenPort = port ?? settings.SyncHostPort;
        _pairCode = LanSyncService.EnsurePairCode(settings).Trim();
        LanSyncService.ValidatePairCode(_pairCode);
        _outletSecrets = LanSyncService.ParseOutletSecrets(settings.SyncOutletSecrets);
        _candidateKeys = new List<byte[]> { LanCrypto.DeriveKey(_pairCode) };
        foreach (var entry in _outletSecrets)
            _candidateKeys.Add(LanCrypto.DeriveKey(_pairCode, entry.Key, entry.Value));
        _rateLimiter = new LanRateLimiter();
        _authLimiter = new LanRateLimiter();
        _replayCache = new LanReplayCache();
        _hostName = string.IsNullOrWhiteSpace(settings.SyncDeviceName) ? Environment.MachineName : settings.SyncDeviceName;
        _hostDeviceId = new SyncRepository().EnsureDevice("host", _hostName).Id;
        _useTls = settings.SyncTls;
        if (_useTls)
        {
            _certificate = LanCertificate.GetOrCreate();
            CertificateFingerprint = LanCertificate.Fingerprint(_certificate);
        }
        else CertificateFingerprint = "";
        try
        {
            _cts = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Any, listenPort);
            _listener.Start();
            Port = listenPort;
            LastError = "";
            _loop = Task.Run(() => AcceptLoopAsync(_listener, _cts.Token));
            StatusChanged?.Invoke($"Host LAN aktif di port {listenPort}.");
            AppLog.Info("lan", $"Host LAN aktif port={listenPort}");
        }
        catch (SocketException ex)
        {
            LastError = $"Port {listenPort} tidak dapat dibuka: {ex.Message}. Periksa port atau firewall.";
            _listener = null;
            _cts?.Dispose();
            _cts = null;
            throw new InvalidOperationException(LastError, ex);
        }
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
        try { _listener?.Stop(); } catch (SocketException) { }
        _listener = null;
        _cts?.Dispose();
        _cts = null;
        _loop = null;
        StatusChanged?.Invoke("Host LAN berhenti.");
        AppLog.Info("lan", "Host LAN berhenti");
    }

    public void Dispose() => Stop();

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(cancellation);
                if (!_connections.Wait(0)) { client.Dispose(); continue; }
                _ = Task.Run(async () =>
                {
                    try { await HandleClientAsync(client, cancellation); }
                    finally { _connections.Release(); }
                });
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException ex)
            {
                if (cancellation.IsCancellationRequested) break;
                LastError = ex.Message;
                AppLog.Warning("lan", "Accept LAN gagal: " + ex.Message);
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellation)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                var remote = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
                var remoteKey = LanRateLimiter.RemoteKey(remote);
                if (_rateLimiter.IsBlocked(remoteKey, out var retryAfter))
                {
                    AppLog.Warning("lan", $"Koneksi LAN dari {remoteKey} ditahan sementara " +
                        $"({Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))} detik).");
                    return;
                }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                Stream stream = client.GetStream();
                SslStream? ssl = null;
                if (_useTls && _certificate is not null)
                {
                    ssl = new SslStream(stream, false);
                    await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _certificate,
                        ClientCertificateRequired = false,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        CertificateRevocationCheckMode = X509RevocationMode.NoCheck
                    }, timeout.Token);
                    stream = ssl;
                }
                try
                {
                    byte[]? sessionKey = null;
                    while (!timeout.IsCancellationRequested)
                    {
                        string json;
                        try
                        {
                            if (sessionKey is null)
                                (json, sessionKey) = await LanCrypto.ReceiveAnyAsync(stream, _candidateKeys, timeout.Token);
                            else
                                json = await LanCrypto.ReceiveAsync(stream, sessionKey, timeout.Token);
                        }
                        catch (EndOfStreamException) { break; }
                        catch (InvalidDataException ex)
                        {
                            var delay = _rateLimiter.RecordFailure(remoteKey);
                            AppLog.Warning("lan", $"Pesan LAN ditolak dari {remoteKey}: {ex.Message}" +
                                (delay > TimeSpan.Zero
                                    ? $" Backoff {Math.Max(1, (int)Math.Ceiling(delay.TotalSeconds))} detik."
                                    : ""));
                            break;
                        }
                        _rateLimiter.Reset(remoteKey);
                        var request = JsonSerializer.Deserialize<LanRequest>(json, JsonOptions);
                        if (request is null) break;
                        var response = Process(request, remoteKey);
                        var reply = JsonSerializer.Serialize(response);
                        await LanCrypto.SendAsync(stream, reply, sessionKey, timeout.Token);
                    }
                }
                finally
                {
                    if (ssl is not null)
                    {
                        try { ssl.Dispose(); }
                        catch (Exception ex) { AppLog.Warning("lan", "Gagal menutup koneksi TLS LAN: " + ex.Message); }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (InvalidDataException ex)
            {
                AppLog.Warning("lan", "Pesan LAN ditolak: " + ex.Message);
            }
            catch (Exception ex)
            {
                AppLog.Error("lan", "Permintaan LAN gagal diproses", ex);
            }
        }
    }

    private LanResponse Process(LanRequest request, string remoteKey)
    {
        var response = new LanResponse
        {
            RequestId = request.RequestId ?? "",
            HostDeviceId = _hostDeviceId,
            HostName = _hostName
        };
        IDisposable? outletScope = null;
        try
        {
            if (request.Type == "ping")
            {
                response.Ok = true;
                response.LastSeq = SyncRepositorySnapshotSeq();
                return response;
            }
            var isReserve = string.Equals(request.Type, "gift_card_reserve", StringComparison.OrdinalIgnoreCase);
            var isRelease = string.Equals(request.Type, "gift_card_release", StringComparison.OrdinalIgnoreCase);
            if (!isReserve && !isRelease && !string.Equals(request.Type, "sync", StringComparison.OrdinalIgnoreCase))
            {
                response.Error = "Jenis permintaan LAN tidak dikenal.";
                return response;
            }
            if (string.IsNullOrWhiteSpace(request.DeviceId))
            {
                response.Error = "Identitas perangkat terminal kosong.";
                return response;
            }
            if (string.IsNullOrWhiteSpace(request.IssuedAtUtc))
            {
                response.Error = "Waktu permintaan LAN wajib diisi. Perbarui aplikasi terminal lalu coba lagi.";
                return response;
            }
            if (!DateTimeOffset.TryParse(request.IssuedAtUtc, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var issuedAt))
            {
                response.Error = "Waktu permintaan LAN tidak valid.";
                return response;
            }
            var age = DateTimeOffset.UtcNow - issuedAt;
            if (age > TimeSpan.FromMinutes(5) || age < TimeSpan.FromMinutes(-1))
            {
                response.Error = "Permintaan LAN kedaluwarsa. Periksa jam komputer lalu coba lagi.";
                return response;
            }
            var outletCode = string.IsNullOrWhiteSpace(request.OutletCode)
                ? OutletDatabaseService.GetDefaultCode()
                : request.OutletCode.Trim().ToUpperInvariant();
            var outletDatabasePath = OutletDatabaseService.ResolveDatabasePath(request.OutletCode);
            if (outletDatabasePath is not null) outletScope = Db.UseOutletDatabase(outletDatabasePath);
            var requestId = (request.RequestId ?? "").Trim();
            var authKey = $"{remoteKey}|{request.DeviceId.Trim()}";
            if (_authLimiter.IsBlocked(authKey, out var retryAfter))
            {
                response.Ok = false;
                response.Error = $"Terlalu banyak percobaan token. Coba lagi dalam " +
                                 $"{Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))} detik.";
                return response;
            }
            if (!ValidateOutletSecret(request, outletCode, response) || !Authorize(request, response))
            {
                var delay = _authLimiter.RecordFailure(authKey);
                if (delay > TimeSpan.Zero)
                    response.Error += $" Coba lagi dalam {Math.Max(1, (int)Math.Ceiling(delay.TotalSeconds))} detik.";
                return response;
            }
            _authLimiter.Reset(authKey);
            var replayKey = $"{request.DeviceId.Trim().ToLowerInvariant()}|" +
                            $"{(request.OutletCode ?? "").Trim().ToUpperInvariant()}|{requestId}|" +
                            RequestFingerprint(request);
            if (requestId.Length > 0 && _replayCache.TryGet(replayKey, out var cached) && cached is not null)
            {
                AppLog.Info("lan", $"Permintaan LAN duplikat {requestId} dari {remoteKey} dikembalikan dari cache.");
                return cached;
            }

            if (isReserve)
            {
                try
                {
                    var reservationId = (request.ReservationId ?? "").Trim();
                    if (reservationId.Length is < 8 or > 64)
                        throw new InvalidOperationException("ID reservasi gift card tidak valid.");
                    if (string.IsNullOrWhiteSpace(request.GiftCardCode) || request.GiftCardAmount <= 0)
                        throw new InvalidOperationException("Kode dan nominal reservasi gift card wajib valid.");
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    var now = Db.Iso(DateTime.Now);
                    GiftCardRepository.ReleaseExpiredReservations(conn, tx, Db.Iso(DateTime.Now.AddMinutes(-15)), now);
                    response.GiftCardBalance = GiftCardRepository.Reserve(conn, tx,
                        request.GiftCardCode.Trim().ToUpperInvariant(), request.GiftCardAmount, reservationId, now);
                    tx.Commit();
                    response.Ok = true;
                }
                catch (Exception ex)
                {
                    response.Ok = false;
                    response.Error = ex.Message;
                }
                if (requestId.Length > 0) _replayCache.Put(replayKey, response);
                return response;
            }
            if (isRelease)
            {
                try
                {
                    var reservationId = (request.ReservationId ?? "").Trim();
                    if (reservationId.Length is < 8 or > 64)
                        throw new InvalidOperationException("ID reservasi gift card tidak valid.");
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    var now = Db.Iso(DateTime.Now);
                    GiftCardRepository.ReleaseReservation(conn, tx, reservationId, "dibatalkan", now);
                    tx.Commit();
                    response.Ok = true;
                }
                catch (Exception ex)
                {
                    response.Ok = false;
                    response.Error = ex.Message;
                }
                if (requestId.Length > 0) _replayCache.Put(replayKey, response);
                return response;
            }
            using (var cleanupConn = Db.Open())
            using (var cleanupTx = cleanupConn.BeginTransaction())
            {
                var now = Db.Iso(DateTime.Now);
                GiftCardRepository.ReleaseExpiredReservations(cleanupConn, cleanupTx,
                    Db.Iso(DateTime.Now.AddMinutes(-15)), now);
                cleanupTx.Commit();
            }

            var errors = new List<string>();
            var acceptedSales = new List<string>();
            var acceptedSaleAdjustments = new List<string>();
            var acceptedShifts = new List<string>();
            var acceptedProducts = new List<string>();
            var acceptedTransfers = new List<string>();
            var acceptedMembers = new List<string>();
            var acceptedVouchers = new List<string>();
            var acceptedGiftCards = new List<string>();
            var acceptedGiftCardOperations = new List<string>();
            var acceptedPurchaseOrders = new List<string>();
            var acceptedSupplierInvoices = new List<string>();
            var acceptedSupplierPayments = new List<string>();
            var acceptedSupplierReturns = new List<string>();
            var acceptedSupplierRefunds = new List<string>();
            foreach (var shift in request.Shifts)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    LanSyncService.ApplyRemoteShift(conn, tx, shift, request.DeviceId);
                    tx.Commit();
                    acceptedShifts.Add(shift.SyncUuid);
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"Shift {shift.SyncUuid} gagal diterapkan: {ex.Message}");
                    errors.Add($"Shift kas: {ex.Message}");
                }
            }
            foreach (var product in request.Products)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    var applied = LanSyncService.ApplyRemoteProduct(conn, tx, product, request.DeviceId);
                    tx.Commit();
                    acceptedProducts.Add(string.IsNullOrWhiteSpace(product.SyncUuid) ? product.Barcode : product.SyncUuid);
                    if (!applied) errors.Add($"Produk {product.Name}: versi host lebih baru, perubahan terminal dilewati.");
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"Produk {product.Barcode} gagal diterapkan: {ex.Message}");
                    errors.Add($"Produk {product.Name}: {ex.Message}");
                }
            }
            foreach (var member in request.Members)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    var applied = LanSyncService.ApplyRemoteMember(conn, tx, member, request.DeviceId);
                    tx.Commit();
                    acceptedMembers.Add(member.SyncUuid);
                    if (!applied) errors.Add($"Member {member.Name}: versi host lebih baru, perubahan terminal dilewati.");
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"Member {member.Code} gagal diterapkan: {ex.Message}");
                    errors.Add($"Member {member.Name}: {ex.Message}");
                }
            }
            foreach (var voucher in request.Vouchers)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    var applied = LanSyncService.ApplyRemoteVoucher(conn, tx, voucher, request.DeviceId);
                    tx.Commit();
                    acceptedVouchers.Add(voucher.SyncUuid);
                    if (!applied) errors.Add($"Voucher {voucher.Code}: versi host lebih baru, perubahan terminal dilewati.");
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"Voucher {voucher.Code} gagal diterapkan: {ex.Message}");
                    errors.Add($"Voucher {voucher.Name}: {ex.Message}");
                }
            }
            foreach (var po in request.PurchaseOrders)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    LanSyncService.ApplyRemotePurchaseOrder(conn, tx, po);
                    tx.Commit();
                    acceptedPurchaseOrders.Add(po.SyncUuid);
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"PO {po.Number} gagal diterapkan: {ex.Message}");
                    errors.Add($"Pembelian {po.Number}: {ex.Message}");
                }
            }
            foreach (var invoice in request.SupplierInvoices)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    LanSyncService.ApplyRemoteSupplierInvoice(conn, tx, invoice);
                    tx.Commit();
                    acceptedSupplierInvoices.Add(invoice.SyncUuid);
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"Faktur pemasok {invoice.Number} gagal diterapkan: {ex.Message}");
                    errors.Add($"Faktur pemasok {invoice.Number}: {ex.Message}");
                }
            }
            foreach (var payment in request.SupplierPayments)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    LanSyncService.ApplyRemoteSupplierPayment(conn, tx, payment);
                    tx.Commit();
                    acceptedSupplierPayments.Add(payment.SyncUuid);
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"Pembayaran pemasok {payment.InvoiceNumber} gagal diterapkan: {ex.Message}");
                    errors.Add($"Pembayaran pemasok {payment.InvoiceNumber}: {ex.Message}");
                }
            }
            foreach (var ret in request.SupplierReturns)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    LanSyncService.ApplyRemoteSupplierReturn(conn, tx, ret);
                    tx.Commit();
                    acceptedSupplierReturns.Add(ret.SyncUuid);
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"Retur pemasok {ret.Number} gagal diterapkan: {ex.Message}");
                    errors.Add($"Retur pemasok {ret.Number}: {ex.Message}");
                }
            }
            foreach (var refund in request.SupplierRefunds)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    LanSyncService.ApplyRemoteSupplierRefund(conn, tx, refund);
                    tx.Commit();
                    acceptedSupplierRefunds.Add(refund.SyncUuid);
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"Refund pemasok {refund.InvoiceNumber} gagal diterapkan: {ex.Message}");
                    errors.Add($"Refund pemasok {refund.InvoiceNumber}: {ex.Message}");
                }
            }
            foreach (var transfer in request.Transfers)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    LanSyncService.ApplyRemoteTransfer(conn, tx, transfer);
                    tx.Commit();
                    acceptedTransfers.Add(transfer.SyncUuid);
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"Transfer {transfer.Number} gagal diterapkan: {ex.Message}");
                    errors.Add($"Transfer stok {transfer.Number}: {ex.Message}");
                }
            }
            foreach (var gift in request.GiftCards)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    var applied = LanSyncService.ApplyRemoteGiftCard(conn, tx, gift, request.DeviceId);
                    tx.Commit();
                    if (LanSyncService.IsGiftCardOperation(gift))
                    {
                        acceptedGiftCardOperations.Add(gift.OperationId);
                        if (!applied) errors.Add($"Gift card {gift.Code}: operasi {gift.OperationKind} ditolak, periksa konflik sinkronisasi.");
                    }
                    else
                    {
                        acceptedGiftCards.Add(gift.SyncUuid);
                        if (!applied) errors.Add($"Gift card {gift.Code}: versi host lebih baru, saldo terminal dilewati.");
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"Gift card {gift.Code} gagal diterapkan: {ex.Message}");
                    errors.Add($"Gift card {gift.Code}: {ex.Message}");
                }
            }
            foreach (var sale in request.Sales)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    var inserted = LanSyncService.ApplyRemoteSale(conn, tx, sale);
                    tx.Commit();
                    acceptedSales.Add(sale.SyncUuid);
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"Penjualan {sale.Number} gagal diterapkan: {ex.Message}");
                    errors.Add($"Penjualan {sale.Number}: {ex.Message}");
                }
            }
            foreach (var adjustment in request.SaleAdjustments)
            {
                try
                {
                    using var conn = Db.Open();
                    using var tx = conn.BeginTransaction();
                    LanSyncService.ApplyRemoteSaleAdjustment(conn, tx, adjustment);
                    tx.Commit();
                    acceptedSaleAdjustments.Add(adjustment.OperationId);
                }
                catch (Exception ex)
                {
                    AppLog.Warning("lan", $"Retur/batal penjualan {adjustment.SaleSyncUuid} gagal diterapkan: {ex.Message}");
                    errors.Add($"Retur/batal penjualan: {ex.Message}");
                }
            }
            response.AcceptedSaleUuids = acceptedSales;
            response.AcceptedSaleAdjustmentUuids = acceptedSaleAdjustments;
            response.AcceptedShiftUuids = acceptedShifts;
            response.AcceptedProductUuids = acceptedProducts;
            response.AcceptedTransferUuids = acceptedTransfers;
            response.AcceptedMemberUuids = acceptedMembers;
            response.AcceptedVoucherUuids = acceptedVouchers;
            response.AcceptedGiftCardUuids = acceptedGiftCards;
            response.AcceptedGiftCardOperationIds = acceptedGiftCardOperations;
            response.AcceptedPurchaseOrderUuids = acceptedPurchaseOrders;
            response.AcceptedSupplierInvoiceUuids = acceptedSupplierInvoices;
            response.AcceptedSupplierPaymentUuids = acceptedSupplierPayments;
            response.AcceptedSupplierReturnUuids = acceptedSupplierReturns;
            response.AcceptedSupplierRefundUuids = acceptedSupplierRefunds;
            if (errors.Count > 0) response.Error = string.Join(" | ", errors);
            response.Catalog = LanSyncService.BuildCatalog();
            using (var conn = Db.Open())
            {
                response.LastSeq = LanSyncService.CurrentChangeSeq(conn);
            }
            var sync = new SyncRepository();
            response.Changes = sync.GetChangesSince(request.SinceSeq, 500, request.DeviceId)
                .Select(c => new LanChangeDto
                {
                    Seq = c.Seq, Entity = c.Entity, EntityUuid = c.EntityUuid, Operation = c.Operation,
                    Payload = c.Payload, DeviceId = c.DeviceId, CreatedAt = c.CreatedAt
                }).ToList();
            response.Ok = true;
            if (requestId.Length > 0) _replayCache.Put(replayKey, response);
            return response;
        }
        catch (Exception ex)
        {
            AppLog.Error("lan", "Proses sinkronisasi LAN gagal", ex);
            response.Ok = false;
            response.Error = ex.Message;
            return response;
        }
        finally
        {
            outletScope?.Dispose();
        }
    }

    private bool ValidateOutletSecret(LanRequest request, string outletCode, LanResponse response)
    {
        if (!_outletSecrets.TryGetValue(outletCode, out var expected) || string.IsNullOrWhiteSpace(expected)) return true;
        var supplied = (request.OutletSecret ?? "").Trim();
        if (supplied.Length > 0 && ConstantTimeEquals(supplied, expected)) return true;
        response.Error = $"Rahasia outlet tidak cocok untuk outlet {outletCode}.";
        return false;
    }

    private bool Authorize(LanRequest request, LanResponse response)
    {
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction();
        var now = Db.Iso(DateTime.Now);
        string? storedHash = null;
        bool active = true;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT token_hash, active FROM sync_paired_devices WHERE id=$id";
            find.AddParam("$id", request.DeviceId);
            using var reader = find.ExecuteReader();
            if (reader.Read()) { storedHash = reader.GetString(0); active = reader.GetInt64(1) != 0; }
        }
        string? tokenToReturn = null;
        if (storedHash is null)
        {
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
            tokenToReturn = token;
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO sync_paired_devices(id,name,token_hash,paired_at,last_seen_at,active)
                VALUES($id,$name,$hash,$now,$now,1)
                """;
            insert.AddParam("$id", request.DeviceId); insert.AddParam("$name", request.DeviceName ?? "");
            insert.AddParam("$hash", Hash(token)); insert.AddParam("$now", now);
            insert.ExecuteNonQuery();
        }
        else
        {
            if (!active) { response.Error = "Perangkat terminal dinonaktifkan di host."; return false; }
            if (string.IsNullOrWhiteSpace(request.Token) || !ConstantTimeEquals(Hash(request.Token), storedHash))
            {
                response.Error = "Token perangkat tidak cocok. Hapus pasangan lama atau masukkan ulang kode host.";
                return false;
            }
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = "UPDATE sync_paired_devices SET name=$name, last_seen_at=$now WHERE id=$id";
            update.AddParam("$name", request.DeviceName ?? ""); update.AddParam("$now", now); update.AddParam("$id", request.DeviceId);
            update.ExecuteNonQuery();
        }
        using (var device = conn.CreateCommand())
        {
            device.Transaction = tx;
            device.CommandText = """
                INSERT INTO sync_devices(id,name,role,last_seen_at,created_at)
                VALUES($id,$name,'terminal',$now,$now)
                ON CONFLICT(id) DO UPDATE SET name=excluded.name, role='terminal', last_seen_at=excluded.last_seen_at
                """;
            device.AddParam("$id", request.DeviceId); device.AddParam("$name", request.DeviceName ?? "");
            device.AddParam("$now", now);
            device.ExecuteNonQuery();
        }
        tx.Commit();
        response.Token = tokenToReturn ?? "";
        return true;
    }

    private static string Hash(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static string RequestFingerprint(LanRequest request)
    {
        // Token dan RequestId tidak ikut sidik jari agar pengiriman ulang oleh klien
        // lama (yang memperbarui Token) tetap dikenali sebagai permintaan yang sama.
        var token = request.Token;
        var id = request.RequestId;
        var issued = request.IssuedAtUtc;
        request.Token = "";
        request.RequestId = "";
        request.IssuedAtUtc = "";
        try
        {
            var json = JsonSerializer.Serialize(request);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
        }
        finally
        {
            request.Token = token;
            request.RequestId = id;
            request.IssuedAtUtc = issued;
        }
    }

    private static bool ConstantTimeEquals(string left, string right)
        => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));

    private static long SyncRepositorySnapshotSeq()
    {
        using var conn = Db.Open();
        return LanSyncService.CurrentChangeSeq(conn);
    }
}
