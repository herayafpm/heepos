using System.Windows.Threading;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

/// <summary>Automatic snapshots run off the dispatcher; exit drains an active snapshot.</summary>
public sealed class BackupScheduler : IDisposable
{
    private readonly BackupService _backup;
    private readonly SettingsRepository _settings;
    private readonly DispatcherTimer _timer;
    private readonly object _gate = new();
    private Task<BackupResult>? _inFlight;
    private bool _stopping;

    public BackupScheduler(BackupService backup, SettingsRepository settings)
    {
        _backup = backup; _settings = settings;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        _timer.Tick += (_, _) => { _ = CheckNowAsync(); };
    }

    public event Action<BackupResult>? BackupCompleted;
    public void Start() { lock (_gate) _stopping = false; _timer.Start(); }
    public void Stop() { _timer.Stop(); lock (_gate) _stopping = true; }

    public Task<BackupResult> CheckNowAsync()
    {
        lock (_gate)
        {
            if (_stopping) return Task.FromResult(new BackupResult { Success = true });
            if (_inFlight is { IsCompleted: false }) return _inFlight;
            var task = Task.Run(RunBackup);
            _inFlight = task;
            _ = task.ContinueWith(completed => Publish(completed.Result), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }
    }

    private BackupResult RunBackup()
    {
        try { return _backup.RunDailyBackupIfNeeded(); }
        catch (Exception ex)
        {
            AppLog.Error("backup", "Backup otomatis gagal", ex);
            return new BackupResult { Warning = true, Message = "Backup otomatis gagal: " + ex.Message };
        }
    }

    private void Publish(BackupResult result)
    {
        if ((!result.Performed && result.Success) || _timer.Dispatcher.HasShutdownStarted) return;
        _timer.Dispatcher.BeginInvoke(new Action(() =>
        {
            lock (_gate) { if (_stopping) return; }
            BackupCompleted?.Invoke(result);
        }));
    }

    public BackupResult CheckNow()
    {
        Task<BackupResult>? pending;
        lock (_gate) pending = _inFlight;
        pending?.GetAwaiter().GetResult();
        var result = RunBackup(); Publish(result); return result;
    }

    public void RunOnExit()
    {
        Stop();
        Task<BackupResult>? pending;
        lock (_gate) pending = _inFlight;
        pending?.GetAwaiter().GetResult();
        if (_settings.BackupLastDate != DateTime.Today.ToString("yyyy-MM-dd")) RunBackup();
    }

    public void Dispose() => Stop();
}
