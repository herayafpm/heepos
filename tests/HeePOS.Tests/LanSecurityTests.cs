using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using HeePOS.Data;
using HeePOS.Models;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class LanSecurityUnitTests
{
    private sealed class FakeClock : TimeProvider
    {
        private DateTimeOffset _now;
        public FakeClock(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    [Fact]
    public void Rate_limiter_blocks_after_threshold_with_exponential_backoff_and_reset()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 8, 0, 0, TimeSpan.Zero));
        var limiter = new LanRateLimiter(clock, maxFailures: 3, window: TimeSpan.FromMinutes(5),
            baseDelay: TimeSpan.FromSeconds(10), maxDelay: TimeSpan.FromSeconds(25));

        Assert.Equal(TimeSpan.Zero, limiter.RecordFailure("1.2.3.4"));
        Assert.Equal(TimeSpan.Zero, limiter.RecordFailure("1.2.3.4"));
        Assert.False(limiter.IsBlocked("1.2.3.4", out _));
        Assert.Equal(TimeSpan.FromSeconds(10), limiter.RecordFailure("1.2.3.4"));
        Assert.True(limiter.IsBlocked("1.2.3.4", out var retry));
        Assert.Equal(TimeSpan.FromSeconds(10), retry);

        clock.Advance(TimeSpan.FromSeconds(9));
        Assert.True(limiter.IsBlocked("1.2.3.4", out _));
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.False(limiter.IsBlocked("1.2.3.4", out _));

        Assert.Equal(TimeSpan.FromSeconds(20), limiter.RecordFailure("1.2.3.4"));
        clock.Advance(TimeSpan.FromSeconds(21));
        Assert.Equal(TimeSpan.FromSeconds(25), limiter.RecordFailure("1.2.3.4"));
        limiter.Reset("1.2.3.4");
        Assert.False(limiter.IsBlocked("1.2.3.4", out _));
        Assert.Equal(TimeSpan.Zero, limiter.RecordFailure("1.2.3.4"));
    }

    [Fact]
    public void Rate_limiter_starts_new_window_after_quiet_period()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 8, 0, 0, TimeSpan.Zero));
        var limiter = new LanRateLimiter(clock, maxFailures: 3, window: TimeSpan.FromMinutes(5),
            baseDelay: TimeSpan.FromSeconds(10), maxDelay: TimeSpan.FromSeconds(25));
        limiter.RecordFailure("auth");
        limiter.RecordFailure("auth");
        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(TimeSpan.Zero, limiter.RecordFailure("auth"));
        Assert.False(limiter.IsBlocked("auth", out _));
    }

    [Fact]
    public void Replay_cache_returns_cached_response_until_expiry()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 8, 0, 0, TimeSpan.Zero));
        var cache = new LanReplayCache(clock, TimeSpan.FromMinutes(10), maxEntries: 16);
        var response = new LanResponse { Ok = true, Token = "token-1" };
        cache.Put("Device|PUSAT|req-1|hash", response);
        Assert.True(cache.TryGet("device|pusat|REQ-1|hash", out var cached));
        Assert.Same(response, cached);
        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.False(cache.TryGet("Device|PUSAT|req-1|hash", out _));
    }

    [Fact]
    public void Replay_cache_skips_oversized_responses_and_enforces_byte_budget()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 28, 8, 0, 0, TimeSpan.Zero));
        var cache = new LanReplayCache(clock, TimeSpan.FromMinutes(10), maxEntries: 16, maxBytes: 4096);
        var large = new LanResponse
        {
            Ok = true,
            Catalog = new LanCatalogDto
            {
                Products = Enumerable.Range(0, 200).Select(i => new LanProductDto
                {
                    Barcode = "BIG-" + i, Name = new string('x', 100)
                }).ToList()
            }
        };
        cache.Put("besar", large);
        Assert.False(cache.TryGet("besar", out _));

        for (var i = 0; i < 20; i++)
        {
            var response = new LanResponse { Ok = true, Token = new string('a', 400) };
            cache.Put("kecil-" + i, response);
        }
        Assert.False(cache.TryGet("kecil-0", out _));
        Assert.True(cache.TryGet("kecil-19", out var last) && last is not null);
    }

    [Fact]
    public void Dashboard_token_is_random_persisted_and_never_the_sync_pair_code()
    {
        var settings = new SettingsRepository();
        var oldCode = settings.SyncPairCode;
        var oldToken = settings.DashboardToken;
        try
        {
            settings.SetMany([("sync.pair_code", "PASANGAN1234"), ("dashboard.token", "")], "uji token dasbor");
            var first = LanSyncService.EnsureDashboardToken(settings);
            Assert.True(first.Length >= 16);
            Assert.NotEqual("PASANGAN1234", first);
            Assert.Equal(first, LanSyncService.EnsureDashboardToken(settings));

            settings.Set("dashboard.token", "PASANGAN1234");
            var rotated = LanSyncService.EnsureDashboardToken(settings);
            Assert.NotEqual("PASANGAN1234", rotated);
            Assert.Equal(rotated, settings.DashboardToken);
        }
        finally
        {
            settings.SetMany([("sync.pair_code", oldCode), ("dashboard.token", oldToken)], "selesai uji token dasbor");
        }
    }

    [Fact]
    public void Ensure_pair_code_generates_long_random_code_and_keeps_existing_settings()
    {
        var settings = new SettingsRepository();
        var oldCode = settings.SyncPairCode;
        try
        {
            settings.Set("sync.pair_code", "");
            var first = LanSyncService.EnsurePairCode(settings);
            Assert.Equal(LanSyncService.GeneratedPairCodeLength, first.Length);
            Assert.True(first.Length >= LanSyncService.MinPairCodeLength);
            Assert.All(first, ch => Assert.Contains(ch, "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"));
            Assert.Equal(first, settings.SyncPairCode);

            settings.Set("sync.pair_code", "");
            var second = LanSyncService.EnsurePairCode(settings);
            Assert.NotEqual(first, second);

            settings.Set("sync.pair_code", "LAMA1234");
            Assert.Equal("LAMA1234", LanSyncService.EnsurePairCode(settings));
            Assert.False(LanSyncService.IsLegacyPairCode("LAMA1234"));
            Assert.True(LanSyncService.IsLegacyPairCode("LAMA12"));
            Assert.False(LanSyncService.IsLegacyPairCode("ABC"));
        }
        finally
        {
            settings.Set("sync.pair_code", oldCode);
        }
    }

    [Fact]
    public void Per_outlet_session_key_differs_by_outlet_and_secret_from_legacy_key()
    {
        var legacy = LanCrypto.DeriveKey("PASANGAN-LAN-1");
        var a = LanCrypto.DeriveKey("PASANGAN-LAN-1", "PUSAT", "RAHASIA-OUTLET-1");
        var b = LanCrypto.DeriveKey("PASANGAN-LAN-1", "CBG", "RAHASIA-OUTLET-1");
        var c = LanCrypto.DeriveKey("PASANGAN-LAN-1", "PUSAT", "RAHASIA-OUTLET-2");
        Assert.Equal(32, a.Length);
        Assert.NotEqual(legacy, a);
        Assert.NotEqual(a, b);
        Assert.NotEqual(a, c);
        Assert.Equal(a, LanCrypto.DeriveKey("PASANGAN-LAN-1", " pusat ", "RAHASIA-OUTLET-1"));
        Assert.Throws<InvalidOperationException>(() => LanCrypto.DeriveKey("PASANGAN-LAN-1", "PUSAT", ""));
    }

    [Fact]
    public void Outlet_secret_helpers_validate_and_roundtrip_editor_format()
    {
        var json = LanSyncService.ParseOutletSecretsEditor("pusat=RAHASIA-OUTLET-1; CBG=RAHASIA-OUTLET-2");
        var map = LanSyncService.ParseOutletSecrets(json);
        Assert.Equal("RAHASIA-OUTLET-1", map["PUSAT"]);
        Assert.Equal("RAHASIA-OUTLET-2", map["CBG"]);
        Assert.Equal("CBG=RAHASIA-OUTLET-2; PUSAT=RAHASIA-OUTLET-1", LanSyncService.FormatOutletSecretsEditor(json));
        Assert.Equal(json, LanSyncService.ParseOutletSecretsEditor(LanSyncService.FormatOutletSecretsEditor(json)));
        Assert.Equal("", LanSyncService.ParseOutletSecretsEditor("  "));
        Assert.Throws<InvalidOperationException>(() => LanSyncService.ParseOutletSecretsEditor("PUSAT"));
        Assert.Throws<InvalidOperationException>(() => LanSyncService.ParseOutletSecretsEditor("PUSAT=pendek"));
        Assert.Throws<InvalidOperationException>(() => LanSyncService.ParseOutletSecretsEditor("PUSAT=RAHASIA-OUTLET-1; PUSAT=RAHASIA-OUTLET-2"));
        Assert.Throws<InvalidOperationException>(() => LanSyncService.ParseOutletSecrets("{bukan json"));
        Assert.Equal("", LanSyncService.NormalizeTerminalOutletSecret(" "));
        Assert.Equal("RAHASIA-123", LanSyncService.NormalizeTerminalOutletSecret(" RAHASIA-123 "));
        Assert.Throws<InvalidOperationException>(() => LanSyncService.NormalizeTerminalOutletSecret("pendek"));
    }

    [Fact]
    public void Strict_default_migrates_legacy_host_pair_code_to_generated_code()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldCode = settings.SyncPairCode;
        var oldStrictRaw = settings.Get("sync.require_strong_pair_code");
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.pair_code", "LAMA12"), ("sync.require_strong_pair_code", "")], "uji migrasi kode host");
            Assert.True(settings.SyncRequireStrongPairCode);
            var migrated = LanSyncService.EnsurePairCode(settings);
            Assert.NotEqual("LAMA12", migrated);
            Assert.Equal(LanSyncService.GeneratedPairCodeLength, migrated.Length);
            Assert.Equal(migrated, settings.SyncPairCode);

            settings.SetMany([("sync.pair_code", "LAMA12"), ("sync.require_strong_pair_code", false)], "uji nonaktif ketat");
            Assert.Equal("LAMA12", LanSyncService.EnsurePairCode(settings));
        }
        finally
        {
            settings.SetMany([("sync.mode", oldMode), ("sync.pair_code", oldCode),
                ("sync.require_strong_pair_code", oldStrictRaw)], "selesai uji migrasi kode host");
        }
    }

    [Fact]
    public void Strict_pair_code_policy_rejects_legacy_codes_only_when_enabled()
    {
        LanSyncService.ValidatePairCode("LAMA12", rejectLegacy: false);
        LanSyncService.ValidatePairCode("LAMA1234", rejectLegacy: true);
        Assert.Throws<InvalidOperationException>(() => LanSyncService.ValidatePairCode("LAMA12", rejectLegacy: true));
        Assert.Throws<InvalidOperationException>(() => LanSyncService.ValidatePairCode("ABC", rejectLegacy: false));
        Assert.Throws<InvalidOperationException>(() => LanSyncService.ValidatePairCode("", rejectLegacy: true));
    }

    [Fact]
    public void Certificate_factory_creates_distinct_self_signed_identities()
    {
        using var first = LanCertificate.CreateSelfSigned();
        using var second = LanCertificate.CreateSelfSigned();
        Assert.True(first.HasPrivateKey);
        Assert.Contains("CN=HeePOS LAN", first.Subject);
        Assert.NotEqual(LanCertificate.Fingerprint(first), LanCertificate.Fingerprint(second));
        Assert.True(first.NotAfter > DateTime.Now.AddYears(4));
    }
}

[Collection(DatabaseCollection.Name)]
public sealed class LanSecurityIntegrationTests
{
    private static string Unique(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    [Fact]
    public void Lan_host_dedupes_replayed_request_and_throttles_wrong_tokens()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var port = FreePort();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Keamanan")], "uji keamanan LAN");
            host.Start(settings, port);

            var deviceId = Guid.NewGuid().ToString("D");
            var requestId = Guid.NewGuid().ToString("N");
            var firstUuid = Guid.NewGuid().ToString("D");
            var firstCode = "M" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            var secondUuid = Guid.NewGuid().ToString("D");
            var secondCode = "M" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
            var future = Db.Iso(DateTime.Now.AddMinutes(5));
            var request = new LanRequest
            {
                Type = "sync", RequestId = requestId, DeviceId = deviceId, DeviceName = "Terminal Keamanan",
                Members = [new LanMemberDto
                {
                    SyncUuid = firstUuid, Code = firstCode, Name = "Member Pertama",
                    Phone = "0812" + Random.Shared.Next(1000000, 9999999), UpdatedAt = future, IsActive = true
                }]
            };
            var first = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(first.Ok, first.Error);
            Assert.Equal(request.RequestId, first.RequestId);
            Assert.Contains(firstUuid, first.AcceptedMemberUuids);
            Assert.False(string.IsNullOrWhiteSpace(first.Token));

            // Payload identik dengan RequestId sama: jawaban cache, efek samping tidak diulang.
            request.Token = first.Token;
            var replay = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(replay.Ok, replay.Error);
            Assert.Contains(firstUuid, replay.AcceptedMemberUuids);

            // Klien lama dapat memakai ulang RequestId untuk payload berbeda.
            request.Members = [new LanMemberDto
            {
                SyncUuid = secondUuid, Code = secondCode, Name = "Member Kedua",
                Phone = "0813" + Random.Shared.Next(1000000, 9999999), UpdatedAt = future, IsActive = true
            }];
            var second = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.True(second.Ok, second.Error);
            Assert.Contains(secondUuid, second.AcceptedMemberUuids);
            Assert.Contains(new MemberRepository().GetAll(), m => m.Code == secondCode);

            // Percobaan token salah berulang dibatasi dengan jeda.
            var authDevice = Guid.NewGuid().ToString("D");
            var initial = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode,
                new LanRequest { Type = "sync", DeviceId = authDevice, DeviceName = "Terminal Token" });
            Assert.True(initial.Ok, initial.Error);
            for (var i = 0; i < 5; i++)
            {
                var wrong = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode,
                    new LanRequest { Type = "sync", DeviceId = authDevice, DeviceName = "Terminal Token", Token = "salah-" + i });
                Assert.False(wrong.Ok);
                Assert.Contains("Token perangkat tidak cocok", wrong.Error);
            }
            var blocked = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode,
                new LanRequest { Type = "sync", DeviceId = authDevice, DeviceName = "Terminal Token", Token = "salah-lagi" });
            Assert.False(blocked.Ok);
            Assert.Contains("Terlalu banyak percobaan token", blocked.Error);
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji keamanan LAN");
        }
    }

    [Fact]
    public void Lan_host_rejects_stale_issued_at_timestamp()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var port = FreePort();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Waktu")], "uji waktu LAN");
            host.Start(settings, port);
            var stale = new LanRequest
            {
                Type = "sync", DeviceId = Guid.NewGuid().ToString("D"), DeviceName = "Terminal Lama",
                IssuedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-10).ToString("O")
            };
            var response = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, stale);
            Assert.False(response.Ok);
            Assert.Contains("kedaluwarsa", response.Error);
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji waktu LAN");
        }
    }

    [Fact]
    public async Task Client_rejects_response_for_a_different_request_id()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var pairCode = Unique("PAIR");
        try
        {
            var server = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                var key = LanCrypto.DeriveKey(pairCode);
                var json = await LanCrypto.ReceiveAsync(stream, key);
                var request = JsonSerializer.Deserialize<LanRequest>(json)!;
                Assert.Equal("ping", request.Type);
                var forged = new LanResponse { Ok = true, RequestId = "request-lain", HostName = "Host Palsu" };
                await LanCrypto.SendAsync(stream, JsonSerializer.Serialize(forged), key);
            });
            var error = Assert.Throws<InvalidOperationException>(() =>
                LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, new LanRequest { Type = "ping" }));
            Assert.Contains("tidak cocok", error.Message);
            await server.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Client_times_out_promptly_when_server_accepts_without_replying()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            var server = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                var buffer = new byte[256];
                while (await stream.ReadAsync(buffer) > 0) { }
            });
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var error = Assert.Throws<InvalidOperationException>(() =>
                LanSyncService.SendRequest($"127.0.0.1:{port}", "PASANGAN1234",
                    new LanRequest { Type = "ping" }, timeoutMs: 500));
            sw.Stop();
            Assert.Contains("tidak merespons", error.Message);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"elapsed={sw.Elapsed}");
            await server.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            listener.Stop();
        }
    }

    private sealed class QueueOnlySyncContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }

    [Fact]
    public void Lan_request_completes_when_called_synchronously_from_a_synchronization_context()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var port = FreePort();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        var previous = SynchronizationContext.Current;
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host SyncContext")], "uji sync context LAN");
            host.Start(settings, port);
            SynchronizationContext.SetSynchronizationContext(new QueueOnlySyncContext());
            var response = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode,
                new LanRequest { Type = "ping", DeviceName = "Terminal UI" });
            Assert.True(response.Ok, response.Error);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji sync context LAN");
        }
    }

    [Fact]
    public async Task Tls_pin_is_not_learned_when_host_response_is_rejected()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var pairCode = Unique("PAIR");
        using var certificate = LanCertificate.GetOrCreate();
        try
        {
            var serverTask = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var ssl = new SslStream(client.GetStream(), false);
                await ssl.AuthenticateAsServerAsync(certificate, false,
                    SslProtocols.Tls12 | SslProtocols.Tls13, false);
                var key = LanCrypto.DeriveKey(pairCode);
                var json = await LanCrypto.ReceiveAsync(ssl, key);
                var request = JsonSerializer.Deserialize<LanRequest>(json)!;
                var reply = new LanResponse { Ok = false, Error = "ditolak", RequestId = request.RequestId };
                await LanCrypto.SendAsync(ssl, JsonSerializer.Serialize(reply), key);
                await Task.Delay(300);
            });
            string? learned = null;
            Exception? clientError = null;
            LanResponse? response = null;
            try
            {
                response = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode,
                    new LanRequest { Type = "ping" }, useTls: true, learnFingerprint: fp => learned = fp);
            }
            catch (Exception ex) { clientError = ex; }
            await serverTask.WaitAsync(TimeSpan.FromSeconds(10));
            if (clientError is not null) throw clientError;
            Assert.NotNull(response);
            Assert.False(response!.Ok);
            Assert.Null(learned);
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task Lan_host_rejects_sync_without_issued_at_timestamp()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var port = FreePort();
        var pairCode = Unique("PAIR");
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Waktu")], "uji waktu wajib LAN");
            host.Start(settings, port);
            using var client = new TcpClient();
            client.Connect(IPAddress.Loopback, port);
            using var stream = client.GetStream();
            var key = LanCrypto.DeriveKey(pairCode);
            var request = new LanRequest
            {
                Type = "sync", DeviceId = Guid.NewGuid().ToString("D"), DeviceName = "Terminal Lama",
                IssuedAtUtc = ""
            };
            await LanCrypto.SendAsync(stream, JsonSerializer.Serialize(request), key);
            var reply = JsonSerializer.Deserialize<LanResponse>(await LanCrypto.ReceiveAsync(stream, key))!;
            Assert.False(reply.Ok);
            Assert.Contains("waktu", reply.Error, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji waktu wajib LAN");
        }
    }

    [Fact]
    public void Lan_host_rejects_forged_sale_values_without_changing_stock()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var port = FreePort();
        var pairCode = Unique("PAIR");
        var product = new Product
        {
            Barcode = Unique("BAR"), Name = "Produk Validasi LAN", Unit = "pcs",
            CostPrice = 4_000, SellPrice = 10_000, Stock = 5
        };
        new ProductRepository().Save(product);
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Validasi")], "uji validasi penjualan LAN");
            host.Start(settings, port);
            LanSaleDto Sale(string suffix, long qty, long lineTotal, long paid, string method, string giftCode = "") => new()
            {
                SyncUuid = Guid.NewGuid().ToString("D"), Number = "INV-BAD-" + suffix + "-" + Unique("1")[..6],
                CreatedAt = DateTime.Now, Subtotal = lineTotal, Total = lineTotal, PaidAmount = paid,
                PaymentMethod = method, CostTotal = checked(4_000 * qty),
                GiftCardCode = giftCode, GiftCardAmount = giftCode.Length > 0 ? paid : 0,
                Items = [new LanSaleItemDto
                {
                    Barcode = product.Barcode, Name = product.Name, Qty = qty, UnitPrice = 10_000,
                    UnitCost = 4_000, LineTotal = lineTotal, UnitName = "pcs", UnitFactor = 1
                }],
                Payments = [new LanPaymentDto { Method = method, Amount = paid }]
            };
            var request = new LanRequest
            {
                Type = "sync", DeviceId = Guid.NewGuid().ToString("D"), DeviceName = "Terminal Jahat",
                Sales =
                [
                    Sale("neg", -5, -50_000, -50_000, "Tunai"),
                    Sale("kurang", 1, 10_000, 9_000, "QRIS"),
                    Sale("gift", 1, 10_000, 10_000, "Gift Card", "GC-TIDAK-ADA")
                ]
            };
            var response = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
            Assert.Empty(response.AcceptedSaleUuids);
            Assert.Contains("tidak valid", response.Error, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Gift card", response.Error, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(5, new ProductRepository().GetById(product.Id)!.Stock);
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji validasi penjualan LAN");
        }
    }

    [Fact]
    public void Lan_host_keeps_received_po_quantity_monotonic()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var port = FreePort();
        var pairCode = Unique("PAIR");
        var product = new Product
        {
            Barcode = Unique("PO"), Name = "Produk PO Monoton", Unit = "pcs",
            CostPrice = 1_000, SellPrice = 2_000, Stock = 5
        };
        new ProductRepository().Save(product);
        using var host = new LanHostServer();
        try
        {
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host PO Monoton")], "uji PO monoton");
            host.Start(settings, port);
            var poUuid = Guid.NewGuid().ToString("D");
            var deviceId = Guid.NewGuid().ToString("D");
            string? token = null;
            foreach (var receivedQty in new[] { 10L, 5L, 10L })
            {
                var request = new LanRequest
                {
                    Type = "sync", DeviceId = deviceId, DeviceName = "Terminal PO", Token = token ?? "",
                    PurchaseOrders = [new LanPurchaseOrderDto
                    {
                        SyncUuid = poUuid, Number = "PO-MONO-" + Unique("1")[..5], SupplierName = Unique("SUP"),
                        Status = "Received", OrderDate = DateTime.Now, ReceivedAt = DateTime.Now, Total = 10_000,
                        Items = [new LanPurchaseOrderItemDto
                        {
                            Barcode = product.Barcode, Name = product.Name, Qty = 10, UnitCost = 1_000,
                            ReceivedQty = receivedQty, LineTotal = 10_000, UnitName = "pcs", UnitFactor = 1
                        }]
                    }]
                };
                var response = LanSyncService.SendRequest($"127.0.0.1:{port}", pairCode, request);
                Assert.True(response.AcceptedPurchaseOrderUuids.Contains(poUuid), $"qty={receivedQty} token='{response.Token}' err={response.Error}");
                if (!string.IsNullOrWhiteSpace(response.Token)) token = response.Token;
            }
            Assert.Equal(15, new ProductRepository().GetById(product.Id)!.Stock);
            using var conn = Db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT received_qty FROM purchase_order_items WHERE purchase_order_id=(SELECT id FROM purchase_orders WHERE sync_uuid=$u)";
            cmd.AddParam("$u", poUuid);
            Assert.Equal(10L, Convert.ToInt64(cmd.ExecuteScalar()));
        }
        finally
        {
            host.Stop();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji PO monoton");
        }
    }

    [Fact]
    public void Lan_host_temporarily_blocks_wrong_pair_code_attempts()
    {
        var settings = new SettingsRepository();
        var oldMode = settings.SyncMode;
        var oldPort = settings.SyncHostPort;
        var oldCode = settings.SyncPairCode;
        var oldName = settings.SyncDeviceName;
        var pairCode = Unique("PAIR");
        LanHostServer? host = null;
        LanHostServer? fresh = null;
        try
        {
            var port = FreePort();
            settings.SetMany([("sync.mode", "host"), ("sync.host_port", (long)port),
                ("sync.pair_code", pairCode), ("sync.device_name", "Host Batas")], "uji batas LAN");
            host = new LanHostServer();
            host.Start(settings, port);
            for (var i = 0; i < 5; i++)
            {
                Assert.Throws<InvalidOperationException>(() => LanSyncService.SendRequest(
                    $"127.0.0.1:{port}", "KODESALAH12", new LanRequest { Type = "ping", DeviceName = "Uji" }));
            }
            Assert.Throws<InvalidOperationException>(() => LanSyncService.SendRequest(
                $"127.0.0.1:{port}", pairCode, new LanRequest { Type = "ping", DeviceName = "Uji" }));
            host.Dispose();
            host = null;

            var freshPort = FreePort();
            fresh = new LanHostServer();
            fresh.Start(settings, freshPort);
            var ok = LanSyncService.SendRequest($"127.0.0.1:{freshPort}", pairCode,
                new LanRequest { Type = "ping", DeviceName = "Uji" });
            Assert.True(ok.Ok);
        }
        finally
        {
            host?.Dispose();
            fresh?.Dispose();
            settings.SetMany([("sync.mode", oldMode), ("sync.host_port", (long)oldPort),
                ("sync.pair_code", oldCode), ("sync.device_name", oldName)], "selesai uji batas LAN");
        }
    }
}
