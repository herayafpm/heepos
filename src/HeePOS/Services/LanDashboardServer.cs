using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Services;

namespace HeePOS.Services;

/// <summary>
/// Dasbor pemilik ringan berbasis HTTP di host LAN (tanpa cloud). Hanya membaca data
/// ringkas dan dilindungi kode pasangan host (?code=...). Tidak memakai HttpListener
/// agar tidak memerlukan URL ACL/admin; cukup TcpListener dan parser HTTP minimal.
/// </summary>
public sealed class LanDashboardServer : IDisposable
{
    private const int MaxConcurrentConnections = 32;
    private readonly SemaphoreSlim _connections = new(MaxConcurrentConnections, MaxConcurrentConnections);
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private string _accessToken = "";
    private bool _useTls;
    private X509Certificate2? _certificate;
    private LanRateLimiter _rateLimiter = new();

    public int Port { get; private set; }
    public bool IsRunning => _listener is not null;
    public bool IsTls => _useTls;
    public string LastError { get; private set; } = "";

    public void Start(SettingsRepository settings, int? port = null)
    {
        if (IsRunning) Stop();
        var listenPort = port ?? settings.DashboardPort;
        _accessToken = LanSyncService.EnsureDashboardToken(settings);
        _rateLimiter = new LanRateLimiter();
        _useTls = settings.DashboardTls;
        _certificate = _useTls ? LanCertificate.GetOrCreate() : null;
        try
        {
            _cts = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Any, listenPort);
            _listener.Start();
            Port = listenPort;
            LastError = "";
            _loop = Task.Run(() => AcceptLoopAsync(_listener, _cts.Token));
            AppLog.Info("lan", $"Dasbor web LAN aktif port={listenPort}");
        }
        catch (SocketException ex)
        {
            LastError = $"Port dasbor {listenPort} tidak dapat dibuka: {ex.Message}";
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
                AppLog.Warning("dashboard", "Accept dasbor gagal: " + ex.Message);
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
                var remoteKey = LanRateLimiter.RemoteKey((client.Client.RemoteEndPoint as IPEndPoint)?.Address);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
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
                    var request = await ReadRequestAsync(stream, timeout.Token);
                    if (request is null) return;
                    var (status, contentType, body, retryAfter) = Route(request, remoteKey);
                    var bytes = Encoding.UTF8.GetBytes(body);
                    var headers = new StringBuilder();
                    headers.Append($"HTTP/1.1 {status}\r\nContent-Type: {contentType}\r\nContent-Length: {bytes.Length}\r\n");
                    headers.Append("Cache-Control: no-store\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\n");
                    headers.Append("X-Frame-Options: DENY\r\nReferrer-Policy: no-referrer\r\n");
                    headers.Append("Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'\r\n");
                    if (_useTls) headers.Append("Strict-Transport-Security: max-age=31536000\r\n");
                    if (retryAfter > 0) headers.Append($"Retry-After: {retryAfter}\r\n");
                    headers.Append("\r\n");
                    var headBytes = Encoding.ASCII.GetBytes(headers.ToString());
                    await stream.WriteAsync(headBytes, timeout.Token);
                    await stream.WriteAsync(bytes, timeout.Token);
                    await stream.FlushAsync(timeout.Token);
                }
                finally
                {
                    if (ssl is not null) await ssl.DisposeAsync();
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (Exception ex) { AppLog.Warning("dashboard", "Permintaan dasbor gagal: " + ex.Message); }
        }
    }

    private static async Task<string?> ReadRequestAsync(Stream stream, CancellationToken cancellation)
    {
        var buffer = new byte[8192];
        var sb = new StringBuilder();
        while (sb.Length < 16384)
        {
            var read = await stream.ReadAsync(buffer, cancellation);
            if (read <= 0) break;
            sb.Append(Encoding.ASCII.GetString(buffer, 0, read));
            if (sb.ToString().Contains("\r\n\r\n", StringComparison.Ordinal)) break;
        }
        var text = sb.ToString();
        var lineEnd = text.IndexOf("\r\n", StringComparison.Ordinal);
        if (lineEnd <= 0) return null;
        var first = text[..lineEnd].Split(' ');
        return first.Length >= 2 && first[0].StartsWith("GET", StringComparison.OrdinalIgnoreCase) ? first[1] : null;
    }

    private (string Status, string ContentType, string Body, int RetryAfterSeconds) Route(string target, string remoteKey)
    {
        if (_rateLimiter.IsBlocked(remoteKey, out var retryAfter))
            return ("429 Too Many Requests", "text/html; charset=utf-8",
                "<!doctype html><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>HeePOS</title><body style=\"font-family:sans-serif;padding:24px\"><h2>Terlalu banyak percobaan</h2><p>Coba lagi beberapa saat lagi.</p></body>",
                Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)));
        string path = target;
        string query = "";
        var q = target.IndexOf('?');
        if (q >= 0) { path = target[..q]; query = target[(q + 1)..]; }
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            parameters[Uri.UnescapeDataString(part[..eq])] = Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
        }
        if (!parameters.TryGetValue("code", out var code) || !FixedTimeEquals(code, _accessToken))
        {
            _rateLimiter.RecordFailure(remoteKey);
            return ("401 Unauthorized", "text/html; charset=utf-8",
                "<!doctype html><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>HeePOS</title><body style=\"font-family:sans-serif;padding:24px\"><h2>Akses ditolak</h2><p>Token dasbor tidak sesuai.</p></body>", 0);
        }
        _rateLimiter.Reset(remoteKey);
        IDisposable? outletScope = null;
        try
        {
            if (parameters.TryGetValue("outlet", out var outletCode) && !string.IsNullOrWhiteSpace(outletCode))
            {
                var outletDb = OutletDatabaseService.ResolveDatabasePath(outletCode, initializeDatabase: false);
                if (outletDb is not null) outletScope = Db.UseOutletDatabase(outletDb);
            }
            if (path == "/api/summary")
                return ("200 OK", "application/json; charset=utf-8", BuildJson(), 0);
            return ("200 OK", "text/html; charset=utf-8", BuildHtml(), 0);
        }
        catch (Exception ex)
        {
            return ("404 Not Found", "text/html; charset=utf-8",
                $"<!doctype html><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><body style=\"font-family:sans-serif;padding:24px\"><h2>Outlet tidak ditemukan</h2><p>{WebUtility.HtmlEncode(ex.Message)}</p></body>", 0);
        }
        finally
        {
            outletScope?.Dispose();
        }
    }

    private string BuildHtml()
    {
        var today = DateTime.Today;
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction(deferred: true);
        var storeName = ScalarString(conn, tx, "SELECT COALESCE((SELECT value FROM settings WHERE key='store.name'),'Toko')");
        var summary = ReportRepository.ReadSummary(conn, tx, today, today);
        var low = Scalar(conn, tx, "SELECT COUNT(*) FROM products WHERE is_active=1 AND is_stockless=0 AND stock<=min_stock");
        var expiring = Scalar(conn, tx, $"""
            SELECT COUNT(*) FROM product_batches b JOIN products p ON p.id=b.product_id
            WHERE b.qty_remaining>0 AND b.expiry_date IS NOT NULL AND p.is_active=1
              AND date(b.expiry_date) <= date('{Db.Iso(today.AddDays(30))}')
            """);
        var html = new StringBuilder();
        html.Append("<!doctype html><html lang=\"id\"><head><meta charset=\"utf-8\">");
        html.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><meta http-equiv=\"refresh\" content=\"30\">");
        html.Append($"<title>HeePOS - {WebUtility.HtmlEncode(storeName)}</title>");
        html.Append("<style>body{font-family:Segoe UI,Arial,sans-serif;margin:0;background:#f5f4fb;color:#1f2937}main{max-width:760px;margin:0 auto;padding:16px}.card{background:#fff;border:1px solid #e5e7eb;border-radius:12px;padding:14px;margin:12px 0}.big{font-size:26px;font-weight:700;color:#7c3aed}table{width:100%;border-collapse:collapse;font-size:13px}td,th{padding:6px 4px;border-bottom:1px solid #eee;text-align:left}</style></head><body><main>");
        html.Append($"<h1 style=\"font-size:20px;margin:8px 0\">{WebUtility.HtmlEncode(storeName)}</h1>");
        html.Append($"<div style=\"color:#6b7280;font-size:12px\">Dasbor pemilik LAN - {DateTime.Now:dd/MM/yyyy HH:mm:ss}</div>");
        html.Append("<div class=\"card\"><div style=\"color:#6b7280;font-size:12px\">Penjualan hari ini</div>");
        html.Append($"<div class=\"big\">{Money.Format(summary.NetSales)}</div>");
        html.Append($"<div>{summary.Transactions:N0} transaksi | diskon {Money.Format(summary.Discounts)} | laba kotor {Money.Format(summary.Profit)}</div></div>");
        html.Append("<div class=\"card\">");
        html.Append($"<div>Stok menipis: <b>{low:N0}</b> produk</div>");
        html.Append($"<div>Batch kedaluwarsa <= 30 hari: <b>{expiring:N0}</b></div>");
        html.Append("</div>");
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT name, stock, unit FROM products WHERE is_active=1 AND is_stockless=0 AND stock<=min_stock ORDER BY stock, name LIMIT 10";
            using var r = cmd.ExecuteReader();
            if (r.HasRows)
            {
                html.Append("<div class=\"card\"><b>Stok menipis</b><table><tr><th>Produk</th><th>Sisa</th></tr>");
                while (r.Read())
                    html.Append($"<tr><td>{WebUtility.HtmlEncode(r.GetString(0))}</td><td>{r.GetInt64(1):N0} {WebUtility.HtmlEncode(r.GetString(2))}</td></tr>");
                html.Append("</table></div>");
            }
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT opened_by, opening_cash, origin_device_id, status FROM cash_shifts WHERE status='Open' ORDER BY id DESC LIMIT 10";
            using var r = cmd.ExecuteReader();
            html.Append("<div class=\"card\"><b>Shift kas terbuka</b>");
            var any = false;
            while (r.Read())
            {
                any = true;
                var source = string.IsNullOrWhiteSpace(r.GetString(2)) ? "Lokal" : "Terminal";
                html.Append($"<div>{WebUtility.HtmlEncode(r.GetString(0))} ({source}) - kas awal {Money.Format(r.GetInt64(1))}</div>");
            }
            if (!any) html.Append("<div style=\"color:#6b7280\">Tidak ada shift terbuka.</div>");
            html.Append("</div>");
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT number, total, payment_method, operator_name, created_at FROM sales WHERE status='Completed' ORDER BY id DESC LIMIT 10";
            using var r = cmd.ExecuteReader();
            html.Append("<div class=\"card\"><b>Transaksi terbaru</b><table><tr><th>Nomor</th><th>Total</th><th>Metode</th><th>Kasir</th></tr>");
            while (r.Read())
                html.Append($"<tr><td>{WebUtility.HtmlEncode(r.GetString(0))}</td><td>{Money.Format(r.GetInt64(1))}</td><td>{WebUtility.HtmlEncode(r.GetString(2))}</td><td>{WebUtility.HtmlEncode(r.GetString(3))}</td></tr>");
            html.Append("</table></div>");
        }
        tx.Commit();
        html.Append("</main></body></html>");
        return html.ToString();
    }

    private string BuildJson()
    {
        var today = DateTime.Today;
        using var conn = Db.Open();
        using var tx = conn.BeginTransaction(deferred: true);
        var storeName = ScalarString(conn, tx, "SELECT COALESCE((SELECT value FROM settings WHERE key='store.name'),'Toko')");
        var summary = ReportRepository.ReadSummary(conn, tx, today, today);
        var low = Scalar(conn, tx, "SELECT COUNT(*) FROM products WHERE is_active=1 AND is_stockless=0 AND stock<=min_stock");
        tx.Commit();
        return System.Text.Json.JsonSerializer.Serialize(new
        {
            store = storeName,
            generated_at = DateTime.Now,
            today = new { transactions = summary.Transactions, net_sales = summary.NetSales, profit = summary.Profit, discounts = summary.Discounts },
            low_stock = low
        });
    }

    private static string ScalarString(Microsoft.Data.Sqlite.SqliteConnection conn, Microsoft.Data.Sqlite.SqliteTransaction tx, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return cmd.ExecuteScalar()?.ToString() ?? "";
    }

    private static long Scalar(Microsoft.Data.Sqlite.SqliteConnection conn, Microsoft.Data.Sqlite.SqliteTransaction tx, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    private static bool FixedTimeEquals(string left, string right)
        => System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));
}
