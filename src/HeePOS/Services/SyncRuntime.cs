using System.Net;
using System.Net.Sockets;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

/// <summary>
/// Menjalankan host LAN dan sinkronisasi berkala terminal sesuai pengaturan.
/// Dipanggil dari siklus hidup aplikasi; aman dipanggil ulang saat pengaturan berubah.
/// </summary>
public static class SyncRuntime
{
    private static readonly object Gate = new();
    private static LanHostServer? _host;
    private static LanDashboardServer? _dashboard;
    private static Timer? _timer;
    private static int _syncing;
    private static SettingsRepository? _settings;

    public static bool HostRunning => _host?.IsRunning == true;
    public static int HostPort => _host?.Port ?? 0;
    public static bool HostTls => _host?.IsTls == true;
    public static string HostCertificateFingerprint => _host?.CertificateFingerprint ?? "";
    public static bool DashboardRunning => _dashboard?.IsRunning == true;
    public static int DashboardPort => _dashboard?.Port ?? 0;
    public static bool DashboardTls => _dashboard?.IsTls == true;
    public static string LastError { get; private set; } = "";
    public static event Action<string>? StatusChanged;

    public static void Start(SettingsRepository settings)
    {
        lock (Gate)
        {
            _settings = settings;
            StopInternal();
            LastError = "";
            if (settings.SyncMode == "host")
            {
                var server = new LanHostServer();
                try
                {
                    server.Start(settings);
                    _host = server;
                    var dashboardNote = "";
                    if (settings.DashboardEnabled)
                    {
                        try
                        {
                            var dashboard = new LanDashboardServer();
                            dashboard.Start(settings);
                            _dashboard = dashboard;
                            dashboardNote = $", dasbor web {(dashboard.IsTls ? "https" : "http")} port {dashboard.Port}";
                        }
                        catch (Exception ex)
                        {
                            LastError = ex.Message;
                            AppLog.Warning("dashboard", "Dasbor web gagal dimulai: " + ex.Message);
                            dashboardNote = ", dasbor web gagal: " + ex.Message;
                        }
                    }
                    settings.SyncLastStatus = $"Host aktif {(server.IsTls ? "TLS " : "")}port {server.Port}{dashboardNote}";
                    StatusChanged?.Invoke(settings.SyncLastStatus);
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    server.Dispose();
                    settings.SyncLastStatus = "Host gagal: " + ex.Message;
                    AppLog.Error("lan", "Gagal memulai host LAN", ex);
                    StatusChanged?.Invoke(settings.SyncLastStatus);
                }
            }
            else if (settings.SyncMode == "terminal" && settings.SyncAuto)
            {
                _timer = new Timer(_ => SyncOnce(settings), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3));
                settings.SyncLastStatus = "Sinkronisasi otomatis aktif.";
            }
            else if (settings.SyncMode == "standalone")
            {
                settings.SyncLastStatus = "Mode mandiri (tanpa LAN).";
            }
        }
    }

    public static void Restart(SettingsRepository settings) => Start(settings);

    public static void Stop()
    {
        lock (Gate)
        {
            StopInternal();
        }
    }

    private static void StopInternal()
    {
        _timer?.Dispose();
        _timer = null;
        if (_dashboard is not null)
        {
            try { _dashboard.Stop(); } catch (Exception ex) { AppLog.Warning("dashboard", "Gagal menghentikan dasbor web: " + ex.Message); }
            _dashboard.Dispose();
            _dashboard = null;
        }
        if (_host is not null)
        {
            try { _host.Stop(); } catch (Exception ex) { AppLog.Warning("lan", "Gagal menghentikan host LAN: " + ex.Message); }
            _host.Dispose();
            _host = null;
        }
    }

    public static void SyncOnce(SettingsRepository settings)
    {
        if (Interlocked.Exchange(ref _syncing, 1) == 1) return;
        try
        {
            if (settings.SyncMode != "terminal") return;
            new LanSyncService(settings).SyncNow();
            LastError = "";
            StatusChanged?.Invoke(settings.SyncLastStatus);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            try { settings.SyncLastStatus = "Gagal: " + ex.Message; } catch { }
            AppLog.Warning("lan", "Sinkronisasi LAN gagal: " + ex.Message);
            StatusChanged?.Invoke(settings.SyncLastStatus);
        }
        finally
        {
            Interlocked.Exchange(ref _syncing, 0);
        }
    }

    public static LanResponse? SyncNowManual(SettingsRepository settings)
    {
        if (settings.SyncMode != "terminal") return null;
        try
        {
            var response = new LanSyncService(settings).SyncNow();
            LastError = "";
            StatusChanged?.Invoke(settings.SyncLastStatus);
            return response;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            try { settings.SyncLastStatus = "Gagal: " + ex.Message; } catch { }
            throw;
        }
    }

    public static IReadOnlyList<string> LocalAddresses()
    {
        var list = new List<string>();
        try
        {
            foreach (var ip in Dns.GetHostAddresses(Dns.GetHostName()))
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    list.Add(ip.ToString());
        }
        catch (SocketException) { }
        return list.Distinct().OrderBy(x => x).ToList();
    }
}
