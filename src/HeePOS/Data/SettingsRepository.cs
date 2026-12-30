using System.Text.Json;
using HeePOS.Models;

namespace HeePOS.Data;

public sealed class SettingsRepository
{
    private readonly Dictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private static readonly HashSet<string> AuditedConfigurationKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "store.name", "store.address", "store.phone", "tax.enabled", "tax.rate", "tax.included",
        "receipt.profile", "receipt.custom_width_mm", "receipt.footer", "receipt.auto_print", "receipt.logo_path",
        "backup.folder", "backup.quota_gb", "backup.retention_enabled", "backup.retention_days",
        "backup.interval_minutes", "backup.encrypt", "backup.offsite_days", "backup.auto_encrypt_legacy",
        "member.earn_every", "member.redeem_value",
        "shortcut.focus_scan", "shortcut.price_check", "shortcut.focus_cart", "shortcut.discount", "shortcut.payment", "shortcut.remove_item",
        "drawer.enabled", "drawer.printer", "drawer.pin",
        "scale.enabled", "scale.prefix", "scale.mode", "scale.value_digits", "scale.price_per",
        "update.source", "update.auto_check", "update.mode", "update.github_repo", "qris.payload", "qris.merchant", "payment.cash", "payment.qris",
        "payment.transfer", "transfer.accounts", "cash.rounding_step", "display.customer",
        "security.idle_lock_minutes", "backup.destinations", "backup.auto_copy",
        "report.export_enabled", "report.export_folder", "report.export_interval_minutes", "report.export_days",
        "report.export_pdf", "report.export_keep_days",
        "sync.mode", "sync.device_name", "sync.host_port", "sync.pair_code", "sync.host_address", "sync.auto_sync",
        "sync.require_strong_pair_code", "sync.outlet_secret", "sync.outlet_secrets",
        "sync.gift_card_require_online", "sync.tls", "sync.outlet_code",
        "dashboard.enabled", "dashboard.port", "dashboard.tls"
    };

    public SettingsRepository()
    {
        using (var conn = Db.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT key, value FROM settings";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) _cache[reader.GetString(0)] = reader.GetString(1);
        }

        if (!_cache.ContainsKey("install.id"))
            SeedDefault("install.id", Guid.NewGuid().ToString("N"));
        if (!_cache.ContainsKey("backup.folder"))
            SeedDefault("backup.folder", AppPaths.DefaultBackupFolder);
        if (!_cache.ContainsKey("sync.device_id"))
            SeedDefault("sync.device_id", Guid.NewGuid().ToString("D"));
        if (!_cache.ContainsKey("sync.device_name"))
            SeedDefault("sync.device_name", Environment.MachineName);
    }

    // Defaults are created before any operator can log in and must not pass the
    // owner-only guard used for operator-initiated configuration changes.
    private void SeedDefault(string key, string value)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO settings(key, value) VALUES($k, $v) ON CONFLICT(key) DO NOTHING";
        cmd.AddParam("$k", key);
        cmd.AddParam("$v", value);
        cmd.ExecuteNonQuery();
        lock (_lock) _cache[key] = value;
    }

    private static string SafeAuditSettingValue(string key, string? value)
    {
        if (value is null) return "(tidak ada)";
        if (key.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("hash", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("token", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("password", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("pair_code", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("nonce", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("recovery", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("qris.payload", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("install.id", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("logo_path", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("update.source", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("backup.folder", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("backup.destinations", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("report.export_folder", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("host_address", StringComparison.OrdinalIgnoreCase))
            return "(disembunyikan)";
        var clean = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (clean.Length == 0) return "(kosong)";
        return clean.Length > 80 ? clean[..77] + "..." : clean;
    }

    public string Get(string key, string fallback = "")
    {
        lock (_lock) return _cache.TryGetValue(key, out var value) ? value : fallback;
    }

    public IReadOnlyDictionary<string, string> GetSnapshot(bool refresh = false)
    {
        lock (_lock)
        {
            if (refresh)
            {
                var fresh = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                using var conn = Db.Open(); using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT key,value FROM settings";
                using var reader = cmd.ExecuteReader();
                while (reader.Read()) fresh[reader.GetString(0)] = reader.GetString(1);
                _cache.Clear(); foreach (var entry in fresh) _cache[entry.Key] = entry.Value;
            }
            return new Dictionary<string, string>(_cache, StringComparer.OrdinalIgnoreCase);
        }
    }

    public bool GetBool(string key, bool fallback = false)
        => bool.TryParse(Get(key), out var value) ? value : fallback;

    public long GetLong(string key, long fallback = 0)
        => long.TryParse(Get(key), out var value) ? value : fallback;

    public decimal GetDecimal(string key, decimal fallback = 0)
        => decimal.TryParse(Get(key), System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : fallback;

    public void Set(string key, string value) => SetMany([(key, value)]);

    // Persist the entire group (and optional audit) before publishing any cache changes.
    public void SetMany((string Key, object Value)[] values, string? auditDetail = null,
        string auditAction = "settings.saved")
    {
        UpdateMany(_ => values, auditDetail, auditAction);
    }

    // Read/modify/write under SQLite's write transaction, including calls from other instances.
    public void UpdateMany(Func<IReadOnlyDictionary<string, string>, (string Key, object Value)[]> update,
        string? auditDetail = null, string auditAction = "settings.saved")
    {
        lock (_lock)
        {
            using var conn = Db.Open();
            using var tx = conn.BeginTransaction();
            var snapshot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var read = conn.CreateCommand())
            {
                read.Transaction = tx;
                read.CommandText = "SELECT key, value FROM settings";
                using var reader = read.ExecuteReader();
                while (reader.Read()) snapshot[reader.GetString(0)] = reader.GetString(1);
            }
            var values = update(snapshot);
            var entries = values.Select(v => (v.Key, Value: v.Value switch
            {
                bool flag => flag ? "true" : "false",
                IFormattable number => number.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                string text => text,
                _ => throw new ArgumentException("Nilai pengaturan tidak didukung.")
            })).ToList();
            foreach (var entry in entries.Where(e => e.Key.Equals("backup.interval_minutes", StringComparison.OrdinalIgnoreCase)))
                Services.BackupSchedule.ParseInterval(entry.Value);
            foreach (var entry in entries.Where(e => e.Key.Equals(Services.IdleLockPolicy.SettingKey, StringComparison.OrdinalIgnoreCase)))
                if (!Services.IdleLockPolicy.TryParse(entry.Value, out _))
                    throw new ArgumentException($"Batas kunci otomatis harus 0–{Services.IdleLockPolicy.MaximumMinutes} menit.");
            var changedKeys = entries.Where(e => AuditedConfigurationKeys.Contains(e.Key) &&
                (!snapshot.TryGetValue(e.Key, out var previous) || previous != e.Value))
                .Select(e => e.Key).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.Ordinal).ToArray();
            if (changedKeys.Length > 0)
                Services.OperatorSession.ValidateOwner(conn, tx);
            if (changedKeys.Contains("backup.folder", StringComparer.OrdinalIgnoreCase))
            {
                // A schedule for the old destination must not suppress a snapshot at the new one.
                entries.RemoveAll(e => e.Key is "backup.last_date" or "backup.last_snapshot_utc" or "backup.last_folder");
                entries.AddRange(new[] { ("backup.last_date", ""), ("backup.last_snapshot_utc", ""), ("backup.last_folder", "") });
            }

            foreach (var entry in entries)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO settings(key, value) VALUES($k, $v)
                    ON CONFLICT(key) DO UPDATE SET value = excluded.value
                    """;
                cmd.AddParam("$k", entry.Key);
                cmd.AddParam("$v", entry.Value);
                cmd.ExecuteNonQuery();
            }
            if (auditDetail is not null)
                AuditLog.Write(conn, tx, auditAction, auditDetail);
            else if (changedKeys.Length > 0)
            {
                var descriptions = entries
                    .Where(e => changedKeys.Contains(e.Key, StringComparer.OrdinalIgnoreCase))
                    .Select(e =>
                    {
                        var oldValue = snapshot.TryGetValue(e.Key, out var previous) ? previous : "(tidak ada)";
                        return $"{e.Key}: '{SafeAuditSettingValue(e.Key, oldValue)}' -> '{SafeAuditSettingValue(e.Key, e.Value)}'";
                    });
                AuditLog.Write(conn, tx, "settings.saved", "Pengaturan diperbarui: " + string.Join("; ", descriptions));
            }
            tx.Commit();
            foreach (var entry in entries) snapshot[entry.Key] = entry.Value;
            _cache.Clear();
            foreach (var entry in snapshot) _cache[entry.Key] = entry.Value;
        }
    }

    public void Set(string key, bool value) => Set(key, value ? "true" : "false");
    public void Set(string key, long value) => Set(key, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    public void Set(string key, decimal value) => Set(key, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public string StoreName { get => Get("store.name", "Toko Saya"); set => Set("store.name", value); }
    public string StoreAddress { get => Get("store.address"); set => Set("store.address", value); }
    public string StorePhone { get => Get("store.phone"); set => Set("store.phone", value); }

    public bool TaxEnabled { get => GetBool("tax.enabled"); set => Set("tax.enabled", value); }
    public decimal TaxRate { get => GetDecimal("tax.rate", 11); set => Set("tax.rate", value); }
    public bool TaxIncluded { get => GetBool("tax.included", true); set => Set("tax.included", value); }

    public string ReceiptProfile { get => Get("receipt.profile", "80"); set => Set("receipt.profile", value); }
    public int ReceiptCustomWidthMm { get => (int)GetLong("receipt.custom_width_mm", 80); set => Set("receipt.custom_width_mm", value); }
    public string ReceiptFooter { get => Get("receipt.footer", "Terima kasih atas kunjungan Anda"); set => Set("receipt.footer", value); }
    public bool AutoPrint { get => GetBool("receipt.auto_print"); set => Set("receipt.auto_print", value); }
    public string ReceiptLogoPath { get => Get("receipt.logo_path"); set => Set("receipt.logo_path", value); }

    public string BackupFolder { get => Get("backup.folder", AppPaths.DefaultBackupFolder); set => Set("backup.folder", value); }
    public long BackupQuotaGb { get => GetLong("backup.quota_gb", 200); set => Set("backup.quota_gb", value); }
    public string BackupLastDate { get => Get("backup.last_date"); set => SetMany([("backup.last_date", value), ("backup.last_snapshot_utc", "")]); }
    public long BackupIntervalMinutes { get => GetLong("backup.interval_minutes", 1440); set => Set("backup.interval_minutes", value); }
    public bool BackupRetentionEnabled { get => GetBool("backup.retention_enabled"); set => Set("backup.retention_enabled", value); }
    public int BackupRetentionDays { get => (int)GetLong("backup.retention_days", 30); set => Set("backup.retention_days", value); }

    public bool PinEnabled { get => GetBool("pin.enabled"); set => Set("pin.enabled", value); }
    public string PinHash { get => Get("pin.hash"); set => Set("pin.hash", value); }
    public int PinFailedCount { get => (int)GetLong("pin.failed_count"); set => Set("pin.failed_count", value); }
    public string PinLockedUntil { get => Get("pin.locked_until"); set => Set("pin.locked_until", value); }

    public string UpdateSourceFolder { get => Get("update.source"); set => Set("update.source", value); }
    public bool UpdateAutoCheck { get => GetBool("update.auto_check", true); set => Set("update.auto_check", value); }
    public string UpdateLastCheck { get => Get("update.last_check"); set => Set("update.last_check", value); }
    public string UpdateMode
    {
        get
        {
            var stored = Get("update.mode");
            if (string.Equals(stored, Services.UpdateService.ModeGitHub, StringComparison.OrdinalIgnoreCase))
                return Services.UpdateService.ModeGitHub;
            if (string.Equals(stored, Services.UpdateService.ModeFolder, StringComparison.OrdinalIgnoreCase))
                return Services.UpdateService.ModeFolder;
            // Instalasi lama yang sudah memakai folder lokal tetap memakai folder;
            // instalasi baru tanpa folder default ke GitHub Releases.
            return string.IsNullOrWhiteSpace(UpdateSourceFolder)
                ? Services.UpdateService.ModeGitHub
                : Services.UpdateService.ModeFolder;
        }
        set => Set("update.mode", string.Equals(value, Services.UpdateService.ModeGitHub, StringComparison.OrdinalIgnoreCase)
            ? Services.UpdateService.ModeGitHub : Services.UpdateService.ModeFolder);
    }
    public bool UpdateUseGitHub { get => UpdateMode == Services.UpdateService.ModeGitHub; set => UpdateMode = value ? Services.UpdateService.ModeGitHub : Services.UpdateService.ModeFolder; }
    public string UpdateGitHubRepository
    {
        get => Get("update.github_repo", Services.UpdateService.DefaultGitHubRepository);
        set => Set("update.github_repo", value);
    }

    public string QrisPayload { get => Get("qris.payload"); set => Set("qris.payload", value); }
    public string QrisMerchant { get => Get("qris.merchant"); set => Set("qris.merchant", value); }

    public bool CashEnabled { get => GetBool("payment.cash", true); set => Set("payment.cash", value); }
    public bool QrisEnabled { get => GetBool("payment.qris", true); set => Set("payment.qris", value); }
    public bool TransferEnabled { get => GetBool("payment.transfer", true); set => Set("payment.transfer", value); }
    /// <summary>Pembulatan tunai ke bawah: 0 (mati), 100, atau 500 rupiah.</summary>
    public long CashRoundingStep { get => GetLong("cash.rounding_step"); set => Set("cash.rounding_step", value); }
    public bool CustomerDisplayEnabled { get => GetBool("display.customer"); set => Set("display.customer", value); }

    public string InstallId => Get("install.id");

    public string SyncMode
    {
        get
        {
            var value = Get("sync.mode", "standalone");
            return value is "host" or "terminal" ? value : "standalone";
        }
        set => Set("sync.mode", value is "host" or "terminal" ? value : "standalone");
    }
    public string SyncDeviceName { get => Get("sync.device_name", Environment.MachineName); set => Set("sync.device_name", value); }
    public int SyncHostPort { get => (int)Math.Clamp(GetLong("sync.host_port", 47777), 1024, 65535); set => Set("sync.host_port", (long)value); }
    public string SyncPairCode { get => Get("sync.pair_code"); set => Set("sync.pair_code", value); }
    public bool SyncRequireStrongPairCode { get => GetBool("sync.require_strong_pair_code", true); set => Set("sync.require_strong_pair_code", value); }
    public string SyncOutletSecret { get => Get("sync.outlet_secret"); set => Set("sync.outlet_secret", value); }
    public string SyncOutletSecrets { get => Get("sync.outlet_secrets"); set => Set("sync.outlet_secrets", value); }
    public bool SyncGiftCardRequireOnline { get => GetBool("sync.gift_card_require_online", true); set => Set("sync.gift_card_require_online", value); }
    public string SyncHostAddress { get => Get("sync.host_address"); set => Set("sync.host_address", value); }
    public string SyncOutletCode { get => Get("sync.outlet_code"); set => Set("sync.outlet_code", value); }
    public string SyncToken { get => Get("sync.token"); set => Set("sync.token", value); }
    public bool SyncAuto { get => GetBool("sync.auto_sync", true); set => Set("sync.auto_sync", value); }
    public bool DashboardEnabled { get => GetBool("dashboard.enabled", false); set => Set("dashboard.enabled", value); }
    public int DashboardPort { get => (int)Math.Clamp(GetLong("dashboard.port", 47778), 1024, 65535); set => Set("dashboard.port", (long)value); }
    public string DashboardToken { get => Get("dashboard.token"); set => Set("dashboard.token", value); }
    public bool SyncTls { get => GetBool("sync.tls", false); set => Set("sync.tls", value); }
    public string SyncHostCert { get => Get("sync.host_cert"); set => Set("sync.host_cert", value); }
    public bool DashboardTls { get => GetBool("dashboard.tls", false); set => Set("dashboard.tls", value); }
    public string SyncLastStatus { get => Get("sync.last_status"); set => Set("sync.last_status", value); }
    public string SyncLastSyncAt { get => Get("sync.last_sync_at"); set => Set("sync.last_sync_at", value); }
    public long SyncLastHostSeq { get => GetLong("sync.last_host_seq", 0); set => Set("sync.last_host_seq", value); }

    public List<PaymentAccount> PaymentAccounts
    {
        get
        {
            try
            {
                return JsonSerializer.Deserialize<List<PaymentAccount>>(Get("transfer.accounts", "[]")) ?? new();
            }
            catch
            {
                return new();
            }
        }
        set => Set("transfer.accounts", JsonSerializer.Serialize(value));
    }

    public string LastSaleNumber { get => Get("sale.last_number"); set => Set("sale.last_number", value); }

    public void AddAudit(string action, string detail)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO audit_logs(action, detail, created_at) VALUES($a, $d, $c)";
        cmd.AddParam("$a", action);
        cmd.AddParam("$d", detail);
        cmd.AddParam("$c", Db.Iso(DateTime.Now));
        cmd.ExecuteNonQuery();
    }

    public List<AuditLogEntry> GetAuditLogs(int limit = 500)
    {
        using var conn = Db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, action, detail, created_at FROM audit_logs
            ORDER BY id DESC LIMIT $limit
            """;
        cmd.AddParam("$limit", limit);
        using var reader = cmd.ExecuteReader();
        var list = new List<AuditLogEntry>();
        while (reader.Read())
        {
            list.Add(new AuditLogEntry
            {
                Id = reader.GetInt64(0),
                Action = reader.GetString(1),
                Detail = reader.GetString(2),
                CreatedAt = Db.ParseDate(reader.GetString(3))
            });
        }
        return list;
    }
}
