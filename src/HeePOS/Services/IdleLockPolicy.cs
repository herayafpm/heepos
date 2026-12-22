using System.Globalization;
using HeePOS.Data;

namespace HeePOS.Services;

/// <summary>
/// Kebijakan kunci otomatis sesi operator setelah tidak ada aktivitas. Bawaan nonaktif (0 menit)
/// agar perilaku toko tidak berubah sampai pemilik mengaktifkannya di Pengaturan → Keamanan.
/// </summary>
public static class IdleLockPolicy
{
    public const string SettingKey = "security.idle_lock_minutes";
    public const int DefaultMinutes = 0;
    public const int MaximumMinutes = 480;

    public static int Normalize(long minutes)
        => minutes <= 0 || minutes > MaximumMinutes ? DefaultMinutes : (int)minutes;

    public static TimeSpan Timeout(int minutes)
    {
        var normalized = Normalize(minutes);
        return normalized == 0 ? TimeSpan.Zero : TimeSpan.FromMinutes(normalized);
    }

    public static TimeSpan Timeout(SettingsRepository settings)
        => Timeout(Normalize(settings.GetLong(SettingKey, DefaultMinutes)));

    public static bool TryParse(string? text, out int minutes)
    {
        minutes = 0;
        if (!int.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            return false;
        if (value < 0 || value > MaximumMinutes) return false;
        minutes = value;
        return true;
    }

    public static bool ShouldLock(DateTime lastActivityUtc, DateTime nowUtc, TimeSpan timeout)
        => timeout > TimeSpan.Zero && nowUtc - lastActivityUtc >= timeout;
}
