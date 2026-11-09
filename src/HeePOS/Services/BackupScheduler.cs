using System.Windows.Threading;
using HeePOS.Data;

namespace HeePOS.Services;

/// <summary>Menjalankan backup harian saat aplikasi terus terbuka dan saat aplikasi ditutup.</summary>
public sealed class BackupScheduler : IDisposable
{
    private readonly BackupService _backup;
    private readonly SettingsRepository _settings;
    private readonly DispatcherTimer _timer;

    public BackupScheduler(BackupService backup, SettingsRepository settings)
    {
        _backup = backup;
        _settings = settings;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        _timer.Tick += (_, _) => CheckNow();
    }

    public event Action<BackupResult>? BackupCompleted;

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();

    public BackupResult CheckNow()
    {
        var result = _backup.RunDailyBackupIfNeeded();
        if (result.Performed || !result.Success)
            BackupCompleted?.Invoke(result);
        return result;
    }

    public void RunOnExit()
    {
        if (_settings.BackupLastDate == DateTime.Today.ToString("yyyy-MM-dd")) return;
        _backup.RunDailyBackupIfNeeded();
    }

    public void Dispose() => Stop();
}
