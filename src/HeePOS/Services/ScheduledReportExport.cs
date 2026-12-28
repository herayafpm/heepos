using System.Globalization;
using System.IO;
using System.Windows.Threading;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

public sealed class ReportExportResult
{
    public bool Performed { get; init; }
    public bool Success { get; init; }
    public bool Warning { get; init; }
    public string Message { get; init; } = "";
    public string FilePath { get; init; } = "";
    public DateTime PeriodFrom { get; init; }
    public DateTime PeriodTo { get; init; }
}

public static class ReportExportSchedule
{
    public const int MinIntervalMinutes = 15;
    public const int MaxIntervalMinutes = 10080;
    public const int DefaultIntervalMinutes = 1440;
    public const int MinDays = 1;
    public const int MaxDays = 365;
    public const int DefaultDays = 1;

    public static int ParseInterval(string text)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval) ||
            interval is < MinIntervalMinutes or > MaxIntervalMinutes)
            throw new InvalidOperationException("Interval ekspor laporan harus 15 sampai 10080 menit.");
        return interval;
    }

    public static int ParseDays(string text)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) ||
            days is < MinDays or > MaxDays)
            throw new InvalidOperationException("Periode ekspor laporan harus 1 sampai 365 hari.");
        return days;
    }

    public static bool IsDue(IReadOnlyDictionary<string, string> options, DateTimeOffset nowUtc, TimeZoneInfo localZone)
    {
        string Read(string key, string fallback = "") => options.TryGetValue(key, out var value) ? value : fallback;
        if (!bool.TryParse(Read(ScheduledReportExportService.EnabledSetting), out var enabled) || !enabled) return false;
        var folder = Read(ScheduledReportExportService.FolderSetting).Trim();
        if (folder.Length == 0) return false;
        var interval = ParseInterval(Read(ScheduledReportExportService.IntervalSetting, "1440"));
        var lastFolder = Read(ScheduledReportExportService.LastFolderSetting);
        if (lastFolder.Length > 0 && !SameFolder(folder, lastFolder)) return true;
        var stamp = Read(ScheduledReportExportService.LastUtcSetting);
        if (stamp.Length == 0) return true;
        if (lastFolder.Length == 0 || !DateTimeOffset.TryParseExact(stamp, "O", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var last) || last > nowUtc) return true;
        return nowUtc - last >= TimeSpan.FromMinutes(interval);
    }

    public static string NormalizeFolder(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
    private static bool SameFolder(string first, string second) => string.Equals(NormalizeFolder(first),
        NormalizeFolder(second), StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Ekspor laporan penjualan Excel terjadwal ke folder lokal/USB/network share.
/// Periode selalu hari-hari lengkap yang berakhir kemarin; file ditulis atomik dan
/// kegagalan tidak mengubah timestamp sukses terakhir sehingga dapat dicoba ulang.
/// </summary>
public sealed class ScheduledReportExportService
{
    public const string EnabledSetting = "report.export_enabled";
    public const string FolderSetting = "report.export_folder";
    public const string IntervalSetting = "report.export_interval_minutes";
    public const string DaysSetting = "report.export_days";
    public const string LastUtcSetting = "report.export_last_utc";
    public const string LastFolderSetting = "report.export_last_folder";
    public const string LastFileSetting = "report.export_last_file";
    private static readonly object Gate = new();
    private readonly SettingsRepository _settings;
    private readonly TimeProvider _clock;
    private readonly ReportRepository _reports = new();

    public ScheduledReportExportService(SettingsRepository settings, TimeProvider? clock = null)
    {
        _settings = settings;
        _clock = clock ?? TimeProvider.System;
    }

    public ReportExportResult RunIfNeeded()
    {
        lock (Gate)
        {
            try
            {
                using var databaseLease = DatabaseAccess.Acquire(exclusive: false);
                var options = _settings.GetSnapshot(refresh: true);
                if (!ReportExportSchedule.IsDue(options, _clock.GetUtcNow(), _clock.LocalTimeZone))
                    return new ReportExportResult { Performed = false, Success = true };
                return ExportCore(options);
            }
            catch (Exception ex)
            {
                AppLog.Error("report", "Ekspor laporan otomatis gagal", ex);
                Audit("report.export.failed", ex.Message);
                return new ReportExportResult { Performed = true, Success = false, Warning = true,
                    Message = "Ekspor laporan otomatis gagal: " + ex.Message };
            }
        }
    }

    public ReportExportResult ExportNow()
    {
        lock (Gate)
        {
            try
            {
                using var databaseLease = DatabaseAccess.Acquire(exclusive: false);
                return ExportCore(_settings.GetSnapshot(refresh: true));
            }
            catch (Exception ex)
            {
                AppLog.Error("report", "Ekspor laporan gagal", ex);
                Audit("report.export.failed", ex.Message);
                return new ReportExportResult { Performed = true, Success = false, Warning = true,
                    Message = "Ekspor laporan gagal: " + ex.Message };
            }
        }
    }

    private ReportExportResult ExportCore(IReadOnlyDictionary<string, string> options)
    {
        string Read(string key, string fallback = "") => options.TryGetValue(key, out var value) ? value : fallback;
        var folder = Read(FolderSetting).Trim();
        if (folder.Length == 0) throw new InvalidOperationException("Folder ekspor laporan belum diatur.");
        var days = ReportExportSchedule.ParseDays(Read(DaysSetting, "1"));
        Directory.CreateDirectory(folder);
        var nowUtc = _clock.GetUtcNow();
        var localToday = TimeZoneInfo.ConvertTime(nowUtc, _clock.LocalTimeZone).Date;
        var to = localToday.AddDays(-1);
        var from = to.AddDays(-(days - 1));
        var snapshot = _reports.LoadSnapshotCore(from, to);
        var storeName = Read("store.name", "HeePOS");
        if (string.IsNullOrWhiteSpace(storeName)) storeName = "HeePOS";
        var fileName = $"Laporan-{from:yyyyMMdd}-{to:yyyyMMdd}.xlsx";
        var path = Path.Combine(folder, fileName);
        ReportExcelExporter.Export(path, storeName, from, to, snapshot.Summary, snapshot.Daily,
            snapshot.TopProducts, snapshot.Payments);
        try
        {
            _settings.SetMany([
                (LastUtcSetting, nowUtc.ToString("O", CultureInfo.InvariantCulture)),
                (LastFolderSetting, ReportExportSchedule.NormalizeFolder(folder)),
                (LastFileSetting, path)
            ]);
        }
        catch (Exception ex)
        {
            AppLog.Warning("report", "File laporan tersimpan tetapi status jadwal gagal disimpan: " + ex.Message);
        }
        Audit("report.export.success", path);
        return new ReportExportResult
        {
            Performed = true, Success = true, Message = $"Laporan diekspor: {path}",
            FilePath = path, PeriodFrom = from, PeriodTo = to
        };
    }

    public static string StatusText(SettingsRepository settings)
    {
        var enabled = settings.GetBool(EnabledSetting, false);
        var folder = settings.Get(FolderSetting, "").Trim();
        var intervalText = settings.Get(IntervalSetting, "1440");
        var daysText = settings.Get(DaysSetting, "1");
        var interval = int.TryParse(intervalText, out var parsedInterval) ? parsedInterval : ReportExportSchedule.DefaultIntervalMinutes;
        var days = int.TryParse(daysText, out var parsedDays) ? parsedDays : ReportExportSchedule.DefaultDays;
        var lines = new List<string>();
        if (!enabled)
        {
            lines.Add("Ekspor laporan otomatis nonaktif.");
        }
        else if (folder.Length == 0)
        {
            lines.Add("Ekspor laporan otomatis aktif, tetapi folder tujuan belum diatur.");
        }
        else
        {
            lines.Add($"Ekspor otomatis aktif setiap {interval:N0} menit untuk {days:N0} hari terakhir " +
                      $"(berakhir kemarin) ke {folder}.");
        }
        var stamp = settings.Get(LastUtcSetting, "");
        if (!string.IsNullOrWhiteSpace(stamp) &&
            DateTimeOffset.TryParseExact(stamp, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last))
        {
            var local = last.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            var file = settings.Get(LastFileSetting, "");
            lines.Add($"Ekspor terakhir: {local}" + (string.IsNullOrWhiteSpace(file) ? "." : $" -> {file}"));
        }
        else
        {
            lines.Add("Belum pernah diekspor.");
        }
        return string.Join("\n", lines);
    }

    private void Audit(string action, string detail)
    {
        try { _settings.AddAudit(action, detail); }
        catch (Exception ex) { AppLog.Warning("report", "Audit ekspor laporan gagal: " + ex.Message); }
    }
}

/// <summary>Menjalankan ekspor laporan terjadwal di luar dispatcher UI.</summary>
public sealed class ReportExportScheduler : IDisposable
{
    private readonly ScheduledReportExportService _service;
    private readonly DispatcherTimer _timer;
    private readonly object _gate = new();
    private Task<ReportExportResult>? _inFlight;
    private bool _stopping;

    public ReportExportScheduler(ScheduledReportExportService service)
    {
        _service = service;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += (_, _) => { _ = CheckNowAsync(); };
    }

    public event Action<ReportExportResult>? ExportCompleted;
    public void Start() { lock (_gate) _stopping = false; _timer.Start(); }
    public void Stop() { _timer.Stop(); lock (_gate) _stopping = true; }

    public Task<ReportExportResult> CheckNowAsync()
    {
        lock (_gate)
        {
            if (_stopping) return Task.FromResult(new ReportExportResult { Success = true });
            if (_inFlight is { IsCompleted: false }) return _inFlight;
            var task = Task.Run(RunExport);
            _inFlight = task;
            _ = task.ContinueWith(completed => Publish(completed.Result), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }
    }

    private ReportExportResult RunExport()
    {
        try { return _service.RunIfNeeded(); }
        catch (Exception ex)
        {
            AppLog.Error("report", "Ekspor laporan otomatis gagal", ex);
            return new ReportExportResult { Warning = true, Message = "Ekspor laporan otomatis gagal: " + ex.Message };
        }
    }

    private void Publish(ReportExportResult result)
    {
        if ((!result.Performed && result.Success) || _timer.Dispatcher.HasShutdownStarted) return;
        _timer.Dispatcher.BeginInvoke(new Action(() =>
        {
            lock (_gate) { if (_stopping) return; }
            ExportCompleted?.Invoke(result);
        }));
    }

    public ReportExportResult CheckNow()
    {
        Task<ReportExportResult>? pending;
        lock (_gate) pending = _inFlight;
        pending?.GetAwaiter().GetResult();
        var result = RunExport(); Publish(result); return result;
    }

    public void RunOnExit()
    {
        Stop();
        Task<ReportExportResult>? pending;
        lock (_gate) pending = _inFlight;
        pending?.GetAwaiter().GetResult();
        RunExport();
    }

    public void Dispose() => Stop();
}
