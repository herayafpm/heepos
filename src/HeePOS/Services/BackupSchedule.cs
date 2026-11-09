using System.Globalization;
using System.IO;
using HeePOS.Data;

namespace HeePOS.Services;

public static class BackupSchedule
{
    public const int MinIntervalMinutes = 15;
    public const int MaxIntervalMinutes = 1440;
    public const int DefaultIntervalMinutes = 1440;

    public static int ParseInterval(string text)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval) ||
            interval is < MinIntervalMinutes or > MaxIntervalMinutes)
            throw new InvalidOperationException("Interval backup harus 15 sampai 1440 menit.");
        return interval;
    }

    public static bool IsDue(IReadOnlyDictionary<string, string> options, DateTimeOffset nowUtc, TimeZoneInfo localZone)
    {
        string Read(string key, string fallback = "") => options.TryGetValue(key, out var value) ? value : fallback;
        var interval = ParseInterval(Read("backup.interval_minutes", "1440"));
        var folder = Read("backup.folder", AppPaths.DefaultBackupFolder);
        if (string.IsNullOrWhiteSpace(folder)) throw new InvalidOperationException("Folder backup belum diatur.");
        var lastFolder = Read("backup.last_folder");
        if (lastFolder.Length > 0 && !SameFolder(folder, lastFolder)) return true;
        var stamp = Read("backup.last_snapshot_utc");
        if (stamp.Length > 0)
        {
            if (lastFolder.Length == 0 || !DateTimeOffset.TryParseExact(stamp, "O", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var last) || last > nowUtc) return true;
            return nowUtc - last >= TimeSpan.FromMinutes(interval);
        }
        // Old versions stored only a date: preserve daily behavior until the next
        // successful snapshot, but a shorter configured interval needs a baseline now.
        var today = TimeZoneInfo.ConvertTime(nowUtc, localZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return interval != DefaultIntervalMinutes || Read("backup.last_date") != today;
    }

    public static string NormalizeFolder(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
    private static bool SameFolder(string first, string second) => string.Equals(NormalizeFolder(first),
        NormalizeFolder(second), StringComparison.OrdinalIgnoreCase);
}
