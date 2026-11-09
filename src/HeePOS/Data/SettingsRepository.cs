using System.Text.Json;
using HeePOS.Models;

namespace HeePOS.Data;

public sealed class SettingsRepository
{
    private readonly Dictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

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
            Set("install.id", Guid.NewGuid().ToString("N"));
        if (!_cache.ContainsKey("backup.folder"))
            Set("backup.folder", AppPaths.DefaultBackupFolder);
    }

    public string Get(string key, string fallback = "")
    {
        lock (_lock) return _cache.TryGetValue(key, out var value) ? value : fallback;
    }

    public IReadOnlyDictionary<string, string> GetSnapshot()
    {
        lock (_lock) return new Dictionary<string, string>(_cache, StringComparer.OrdinalIgnoreCase);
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
            })).ToArray();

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
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO audit_logs(action, detail, created_at) VALUES($a, $d, $c)";
                cmd.AddParam("$a", auditAction);
                cmd.AddParam("$d", auditDetail);
                cmd.AddParam("$c", Db.Iso(DateTime.Now));
                cmd.ExecuteNonQuery();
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
    public string BackupLastDate { get => Get("backup.last_date"); set => Set("backup.last_date", value); }
    public bool BackupRetentionEnabled { get => GetBool("backup.retention_enabled"); set => Set("backup.retention_enabled", value); }
    public int BackupRetentionDays { get => (int)GetLong("backup.retention_days", 30); set => Set("backup.retention_days", value); }

    public bool PinEnabled { get => GetBool("pin.enabled"); set => Set("pin.enabled", value); }
    public string PinHash { get => Get("pin.hash"); set => Set("pin.hash", value); }
    public int PinFailedCount { get => (int)GetLong("pin.failed_count"); set => Set("pin.failed_count", value); }
    public string PinLockedUntil { get => Get("pin.locked_until"); set => Set("pin.locked_until", value); }

    public string UpdateSourceFolder { get => Get("update.source"); set => Set("update.source", value); }
    public bool UpdateAutoCheck { get => GetBool("update.auto_check", true); set => Set("update.auto_check", value); }
    public string UpdateLastCheck { get => Get("update.last_check"); set => Set("update.last_check", value); }

    public string QrisPayload { get => Get("qris.payload"); set => Set("qris.payload", value); }
    public string QrisMerchant { get => Get("qris.merchant"); set => Set("qris.merchant", value); }

    public bool CashEnabled { get => GetBool("payment.cash", true); set => Set("payment.cash", value); }
    public bool QrisEnabled { get => GetBool("payment.qris", true); set => Set("payment.qris", value); }
    public bool TransferEnabled { get => GetBool("payment.transfer", true); set => Set("payment.transfer", value); }

    public string InstallId => Get("install.id");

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
