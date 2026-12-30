using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Models;
using HeePOS.Services;

namespace HeePOS.Views;

internal static partial class LocalFeaturePages
{
    // ---------------- SINKRONISASI LAN ----------------
    internal static FormPanel SyncPage(SettingsRepository settings, ViewModels.DialogService dialogs)
    {
        var page = new FormPanel("Sinkronisasi LAN");
        page.Hint("Mode Host: komputer ini menjadi pusat data lokal dan menerima penjualan terminal. Mode Terminal: database tetap lokal (local-first); penjualan disimpan saat offline lalu dikirim otomatis ke host saat terhubung. Komunikasi terenkripsi AES-256-GCM dengan kode pasangan.");
        var mode = new ComboBox { ItemsSource = new[] { "Mandiri (offline lokal)", "Host LAN", "Terminal LAN" } };
        var device = new HintBox { Hint = "Nama komputer ini", MaxLength = 60 };
        var port = new HintBox { Hint = "Contoh: 47777", MaxLength = 5 };
        var pairCode = new HintBox { Hint = "Kode pasangan host / terminal (kode baru minimal 8 karakter)", MaxLength = 20 };
        var address = new HintBox { Hint = "Contoh: 192.168.1.10:47777", MaxLength = 120 };
        var auto = new CheckBox { Content = "Sinkronkan otomatis setiap 3 detik (mode terminal)" };
        var syncOutletCode = new HintBox { Hint = "Contoh: PUSAT atau CABANG2 (kosong = outlet aktif perangkat)", MaxLength = 20 };
        var outletSecret = new HintBox { Hint = "Rahasia outlet (khusus terminal; kosong = pakai kode pasangan)", MaxLength = 128 };
        var outletSecretsEditor = new HintBox { Hint = "Khusus host: KODE=RAHASIA; KODE2=RAHASIA2 (kosong = tanpa rahasia outlet)", MaxLength = 512 };
        var syncTls = new CheckBox { Content = "Gunakan TLS bersertifikat (self-signed, dipin terminal) untuk koneksi LAN" };
        var requireStrongPairCode = new CheckBox { Content = "Mode ketat: tolak kode pasangan lama (<8 karakter; wajib kode 8-20 karakter)" };
        var giftCardOnline = new CheckBox { Content = "Mode terminal: tolak pembayaran gift card saat host LAN tidak terhubung (cegah saldo ganda offline)" };
        var dashboardEnabled = new CheckBox { Content = "Aktifkan dasbor web pemilik di host (read-only, dilindungi token dasbor)" };
        var dashboardPort = new HintBox { Hint = "Contoh: 47778", MaxLength = 5 };
        var dashboardTls = new CheckBox { Content = "Gunakan HTTPS/TLS untuk dasbor web" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 10, 0, 0) };
        var hostInfo = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        void Load()
        {
            mode.SelectedIndex = settings.SyncMode switch { "host" => 1, "terminal" => 2, _ => 0 };
            device.Text = settings.SyncDeviceName;
            port.Text = settings.SyncHostPort.ToString();
            pairCode.Text = settings.SyncPairCode;
            address.Text = settings.SyncHostAddress;
            auto.IsChecked = settings.SyncAuto;
            dashboardEnabled.IsChecked = settings.DashboardEnabled;
            dashboardPort.Text = settings.DashboardPort.ToString();
            syncTls.IsChecked = settings.SyncTls;
            requireStrongPairCode.IsChecked = settings.SyncRequireStrongPairCode;
            giftCardOnline.IsChecked = settings.SyncGiftCardRequireOnline;
            dashboardTls.IsChecked = settings.DashboardTls;
            syncOutletCode.Text = settings.SyncOutletCode;
            outletSecret.Text = settings.SyncOutletSecret;
            outletSecretsEditor.Text = LanSyncService.FormatOutletSecretsEditor(settings.SyncOutletSecrets);
            status.Text = string.IsNullOrWhiteSpace(settings.SyncLastStatus) ? "Belum ada sinkronisasi." : "Status: " + settings.SyncLastStatus;
            UpdateHostInfo();
        }
        void UpdateHostInfo()
        {
            if (settings.SyncMode != "host")
            {
                hostInfo.Text = SyncRuntime.HostRunning
                    ? $"Host LAN masih berjalan di port {SyncRuntime.HostPort}."
                    : "Host LAN tidak aktif.";
                return;
            }
            var addresses = SyncRuntime.LocalAddresses();
            var dashboardText = "";
            if (settings.DashboardEnabled)
            {
                var dport = SyncRuntime.DashboardRunning ? SyncRuntime.DashboardPort : settings.DashboardPort;
                var ip = addresses.FirstOrDefault() ?? "127.0.0.1";
                var scheme = SyncRuntime.DashboardRunning ? (SyncRuntime.DashboardTls ? "https" : "http") : (settings.DashboardTls ? "https" : "http");
                var dashboardToken = LanSyncService.EnsureDashboardToken(settings);
                dashboardText = SyncRuntime.DashboardRunning
                    ? $" Dasbor web AKTIF: {scheme}://{ip}:{dport}/?code={dashboardToken} (buka dari ponsel di Wi-Fi yang sama; token dasbor terpisah dari kode pasangan)."
                    : " Dasbor web belum aktif.";
            }
            var tlsText = SyncRuntime.HostRunning && SyncRuntime.HostTls
                ? $" TLS aktif; fingerprint sertifikat host: {SyncRuntime.HostCertificateFingerprint}. "
                : "";
            var configuredOutletSecrets = "";
            try { configuredOutletSecrets = string.Join(", ", LanSyncService.ParseOutletSecrets(settings.SyncOutletSecrets).Keys); }
            catch (InvalidOperationException) { configuredOutletSecrets = "(format tidak valid)"; }
            hostInfo.Text = (SyncRuntime.HostRunning ? $"Host AKTIF di port {SyncRuntime.HostPort}. " : "Host belum aktif. ") +
                $"Kode pasangan: {settings.SyncPairCode}. Alamat LAN: {string.Join(", ", addresses.DefaultIfEmpty("127.0.0.1"))}. " + tlsText +
                (LanSyncService.IsLegacyPairCode(settings.SyncPairCode)
                    ? " PERHATIAN: kode pasangan lama (<8 karakter) masih didukung; buat kode baru 8-20 karakter saat semua terminal siap diperbarui. "
                    : "") +
                (configuredOutletSecrets.Length > 0 ? $" Rahasia outlet terkonfigurasi: {configuredOutletSecrets}. " : "") +
                "Izinkan port ini (dan port dasbor) di Windows Firewall jaringan privat." + dashboardText;
        }
        page.Field("Mode perangkat", mode);
        page.Field("Nama perangkat", device);
        page.Field("Port host LAN", port);
        page.Field("Kode pasangan", pairCode);
        page.Field("Alamat host (khusus terminal)", address);
        page.Field("Kode outlet di host (khusus terminal; kosong = outlet aktif perangkat)", syncOutletCode);
        page.Field("Rahasia outlet (khusus terminal)", outletSecret);
        page.Field("Rahasia per outlet (khusus host)", outletSecretsEditor);
        page.Body.Children.Add(auto);
        page.Body.Children.Add(syncTls);
        page.Body.Children.Add(requireStrongPairCode);
        page.Body.Children.Add(giftCardOnline);
        page.Field("Port dasbor web pemilik", dashboardPort);
        page.Body.Children.Add(dashboardEnabled);
        page.Body.Children.Add(dashboardTls);
        page.Body.Children.Add(hostInfo);
        page.Body.Children.Add(status);
        void Save()
        {
            if (!RequireOwner(dialogs)) return;
            if (!int.TryParse(port.Text.Trim(), out var p) || p is < 1024 or > 65535)
                throw new InvalidOperationException("Port host harus 1024-65535.");
            if (!int.TryParse(dashboardPort.Text.Trim(), out var dp) || dp is < 1024 or > 65535)
                throw new InvalidOperationException("Port dasbor web harus 1024-65535.");
            if (dp == p) throw new InvalidOperationException("Port dasbor web harus berbeda dari port host LAN.");
            var selectedMode = mode.SelectedIndex switch { 1 => "host", 2 => "terminal", _ => "standalone" };
            var storedCode = settings.SyncPairCode.Trim().ToUpperInvariant();
            var code = pairCode.Text.Trim().ToUpperInvariant();
            if (selectedMode == "host" && code.Length == 0)
            {
                code = LanSyncService.GeneratePairCode();
                pairCode.Text = code;
            }
            if (selectedMode == "host" && LanSyncService.IsLegacyPairCode(code) &&
                code.Equals(storedCode, StringComparison.OrdinalIgnoreCase))
            {
                code = LanSyncService.GeneratePairCode();
                pairCode.Text = code;
            }
            var strictPairCode = requireStrongPairCode.IsChecked == true;
            if (selectedMode != "standalone")
                LanSyncService.ValidatePairCode(code, strictPairCode);
            if (selectedMode == "host" && code.Length < LanSyncService.MinPairCodeLength &&
                !code.Equals(storedCode, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Kode pasangan host baru minimal 8 karakter. Kosongkan agar dibuat otomatis (12 karakter).");
            if (!strictPairCode && selectedMode == "terminal" && LanSyncService.IsLegacyPairCode(code) &&
                !code.Equals(storedCode, StringComparison.OrdinalIgnoreCase))
                page.Hint("Kode pasangan lama (<8 karakter) masih didukung untuk kompatibilitas. Minta host memakai kode 8-20 karakter bila memungkinkan.");
            if (selectedMode == "terminal" && address.Text.Trim().Length == 0)
                throw new InvalidOperationException("Alamat host LAN wajib diisi untuk mode Terminal.");
            var normalizedOutletSecret = LanSyncService.NormalizeTerminalOutletSecret(outletSecret.Text);
            var outletSecretsJson = LanSyncService.ParseOutletSecretsEditor(outletSecretsEditor.Text);
            if (dashboardEnabled.IsChecked == true)
            {
                var currentToken = settings.DashboardToken.Trim();
                if (currentToken.Length < 16 || currentToken.Equals(code, StringComparison.OrdinalIgnoreCase))
                    settings.DashboardToken = LanSyncService.GenerateDashboardToken();
            }
            settings.SetMany([
                ("sync.mode", selectedMode), ("sync.device_name", device.Text.Trim()), ("sync.host_port", (long)p),
                ("sync.pair_code", code), ("sync.host_address", address.Text.Trim()), ("sync.auto_sync", auto.IsChecked == true),
                ("sync.tls", syncTls.IsChecked == true), ("sync.require_strong_pair_code", strictPairCode),
                ("sync.gift_card_require_online", giftCardOnline.IsChecked == true),
                ("sync.outlet_code", syncOutletCode.Text.Trim().ToUpperInvariant()),
                ("sync.outlet_secret", normalizedOutletSecret), ("sync.outlet_secrets", outletSecretsJson),
                ("dashboard.enabled", dashboardEnabled.IsChecked == true), ("dashboard.port", (long)dp),
                ("dashboard.tls", dashboardTls.IsChecked == true)
            ], "Pengaturan sinkronisasi LAN diperbarui");
            SyncRuntime.Restart(settings);
            page.Hint("Pengaturan sinkronisasi disimpan dan diterapkan.");
            Load();
        }
        page.Action("Simpan & Terapkan", Save);
        page.Action("Mulai / Ulangi Host", () =>
        {
            if (!RequireOwner(dialogs)) return;
            settings.SyncMode = "host";
            if (string.IsNullOrWhiteSpace(settings.SyncPairCode)) LanSyncService.EnsurePairCode(settings);
            if (!int.TryParse(port.Text.Trim(), out var p) || p is < 1024 or > 65535) throw new InvalidOperationException("Port host tidak valid.");
            if (!int.TryParse(dashboardPort.Text.Trim(), out var dp) || dp is < 1024 or > 65535) throw new InvalidOperationException("Port dasbor web tidak valid.");
            if (dp == p) throw new InvalidOperationException("Port dasbor web harus berbeda dari port host LAN.");
            settings.SyncHostPort = p;
            settings.SyncDeviceName = device.Text.Trim();
            settings.SyncTls = syncTls.IsChecked == true;
            settings.DashboardEnabled = dashboardEnabled.IsChecked == true;
            settings.DashboardPort = dp;
            settings.DashboardTls = dashboardTls.IsChecked == true;
            if (settings.DashboardEnabled) LanSyncService.EnsureDashboardToken(settings);
            SyncRuntime.Restart(settings);
            Load();
        });
        page.Action("Sinkronkan Sekarang", () =>
        {
            var result = SyncRuntime.SyncNowManual(settings);
            if (result is null) throw new InvalidOperationException("Mode perangkat bukan Terminal atau sinkronisasi otomatis dimatikan.");
            status.Text = "Sinkron selesai. Katalog diperbarui.";
            Load();
        });
        page.Action("Tes Koneksi Host", () =>
        {
            var host = address.Text.Trim();
            var code = pairCode.Text.Trim().ToUpperInvariant();
            if (host.Length == 0 || code.Length == 0) throw new InvalidOperationException("Isi alamat dan kode pasangan host.");
            var useTls = syncTls.IsChecked == true;
            var response = LanSyncService.SendRequest(host, code, new LanRequest
            {
                Type = "ping", DeviceName = device.Text.Trim(), OutletCode = syncOutletCode.Text.Trim().ToUpperInvariant(),
                OutletSecret = outletSecret.Text.Trim()
            },
                useTls: useTls,
                pinnedFingerprint: string.IsNullOrWhiteSpace(settings.SyncHostCert) ? null : settings.SyncHostCert,
                learnFingerprint: fp =>
                {
                    if (useTls && string.IsNullOrWhiteSpace(settings.SyncHostCert)) settings.SyncHostCert = fp;
                });
            if (!response.Ok) throw new InvalidOperationException(response.Error);
            page.Hint($"Host terhubung: {response.HostName} (perangkat {response.HostDeviceId}).");
        });
        page.Action("Rotasi Sertifikat TLS Host", () =>
        {
            if (!RequireOwner(dialogs)) return;
            if (AppMessageBox.Show(Owner,
                    "Buat sertifikat TLS host baru?\n\nSemua terminal yang mem-pin fingerprint lama harus menekan Hapus Pin Sertifikat Host sebelum dapat terhubung kembali.",
                    "Rotasi Sertifikat TLS", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            var rotated = LanCertificate.Rotate();
            var fingerprint = LanCertificate.Fingerprint(rotated);
            SyncRuntime.Restart(settings);
            page.Hint("Sertifikat TLS host dirotasi. Fingerprint baru: " + fingerprint + ". Hapus pin sertifikat host di terminal lalu sambungkan ulang.");
            Load();
        });
        page.Action("Hapus Pin Sertifikat Host", () =>
        {
            if (!RequireOwner(dialogs)) return;
            settings.SyncHostCert = "";
            page.Hint("Pin sertifikat host dihapus. Terminal akan mempelajari fingerprint host pada koneksi TLS berikutnya.");
            Load();
        });
        page.Action("Hentikan Host / Sync", () =>
        {
            if (!RequireOwner(dialogs)) return;
            SyncRuntime.Stop();
            Load();
        });
        page.Action("Riwayat Konflik Sinkronisasi", () => ShowSyncConflicts(dialogs));
        page.Action("Muat Ulang", Load);
        page.Reload = Load;
        Load();
        return page;
    }

    private static void ShowSyncConflicts(ViewModels.DialogService dialogs)
    {
        var repo = new SyncRepository();
        var d = new TradingDialog("Antrean Konflik Sinkronisasi", 920, 620) { Owner = Owner };
        d.Hint("Konflik terjadi bila perubahan master dari terminal lebih lama daripada data host. Pilih konflik lalu terapkan data terminal secara paksa atau pertahankan data host. Konflik yang selesai hilang dari daftar.");
        var list = d.Field("Konflik belum selesai", new ListBox { Height = 360, DisplayMemberPath = "Label" });
        void Load() => list.ItemsSource = repo.GetConflicts(300);
        d.Action("Terapkan Data Terminal", () =>
        {
            if (!RequireOwner(dialogs)) return;
            if (list.SelectedItem is not SyncConflict c) throw new InvalidOperationException("Pilih konflik terlebih dahulu.");
            if (AppMessageBox.Show(d, $"Terapkan paksa data terminal untuk {c.Entity} {c.EntityUuid}?\nData host saat ini akan ditimpa.", "Terapkan Data Terminal", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            LanSyncService.AcceptConflictPayload(c);
            Load();
        });
        d.Action("Pertahankan Data Host", () =>
        {
            if (!RequireOwner(dialogs)) return;
            if (list.SelectedItem is not SyncConflict c) throw new InvalidOperationException("Pilih konflik terlebih dahulu.");
            repo.DismissConflict(c.Id);
            Load();
        });
        d.Action("Muat Ulang", Load);
        d.Action("Tutup", () => d.Close());
        Load(); d.ShowDialog();
    }
}
