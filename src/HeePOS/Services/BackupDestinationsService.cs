using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

public sealed record BackupDestinationResult(string Folder, bool Success, string Message, string FileName = "", DateTime? AtUtc = null);

/// <summary>
/// Salin backup terenkripsi terbaru ke beberapa tujuan lokal/USB/network share sekaligus.
/// Setiap salinan diverifikasi SHA-256 terhadap sumbernya dan status terakhir disimpan
/// per tujuan agar kegagalan (USB lepas/share offline) terlihat di UI.
/// </summary>
public static class BackupDestinationsService
{
    public const string SettingKey = "backup.destinations";
    public const string AutoCopySettingKey = "backup.auto_copy";
    public const string StatusSettingKey = "backup.destination_status";

    public static List<string> GetDestinations(SettingsRepository settings)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(settings.Get(SettingKey, "[]")) ?? new();
        }
        catch { return new(); }
    }

    public static void SaveDestinations(SettingsRepository settings, IEnumerable<string> folders)
    {
        var clean = folders.Select(f => (f ?? "").Trim()).Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        settings.Set(SettingKey, JsonSerializer.Serialize(clean));
    }

    public static bool AutoCopyEnabled(SettingsRepository settings)
        => settings.GetBool(AutoCopySettingKey, true);

    public static void SetAutoCopy(SettingsRepository settings, bool enabled)
        => settings.Set(AutoCopySettingKey, enabled);

    public static List<BackupDestinationResult> CopyLatestToAll(SettingsRepository settings)
    {
        var source = OffsiteBackup.FindLatest(settings.BackupFolder)
            ?? throw new InvalidOperationException("Belum ada file backup. Jalankan Backup Sekarang terlebih dahulu.");
        return CopyToAll(settings, source);
    }

    public static List<BackupDestinationResult> CopyToAll(SettingsRepository settings, string source)
    {
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
            throw new InvalidOperationException("File backup sumber tidak ditemukan: " + source);
        var sourceFile = Path.GetFullPath(source);
        var sourceFolder = Path.GetFullPath(Path.GetDirectoryName(sourceFile)!);
        var destinations = GetDestinations(settings);
        var results = new List<BackupDestinationResult>();
        foreach (var folder in destinations)
        {
            try
            {
                if (!Directory.Exists(folder)) throw new InvalidOperationException("Folder tujuan tidak ditemukan.");
                if (string.Equals(CanonicalDirectory(folder), CanonicalDirectory(sourceFolder),
                        StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Folder tujuan sama dengan folder backup utama.");
                var target = Path.Combine(folder, Path.GetFileName(sourceFile));
                var temp = target + ".partial-" + Guid.NewGuid().ToString("N");
                try
                {
                    File.Copy(sourceFile, temp, true);
                    if (Hash(sourceFile) != Hash(temp)) throw new IOException("Hash salinan tidak cocok.");
                    if (File.Exists(target))
                    {
                        var previous = target + ".old-" + Guid.NewGuid().ToString("N");
                        File.Move(target, previous);
                        try { File.Move(temp, target); }
                        catch { File.Move(previous, target, true); throw; }
                        try { File.Delete(previous); } catch (IOException) { }
                    }
                    else File.Move(temp, target);
                }
                finally
                {
                    try { if (File.Exists(temp)) File.Delete(temp); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                var message = $"Tersalin & terverifikasi: {target}";
                results.Add(new BackupDestinationResult(folder, true, message, Path.GetFileName(sourceFile), DateTime.Now));
                AppLog.Info("backup", $"Salin backup ke tujuan berhasil folder={folder} file={Path.GetFileName(sourceFile)}");
            }
            catch (Exception ex)
            {
                AppLog.Warning("backup", $"Salin backup ke {folder} gagal: {ex.Message}");
                results.Add(new BackupDestinationResult(folder, false, ex.Message, Path.GetFileName(sourceFile), DateTime.Now));
            }
        }
        if (results.Count > 0) SaveStatuses(settings, results);
        return results;
    }

    public static List<BackupDestinationResult> GetStatuses(SettingsRepository settings)
    {
        try
        {
            return JsonSerializer.Deserialize<List<BackupDestinationResult>>(settings.Get(StatusSettingKey, "[]")) ?? new();
        }
        catch { return new(); }
    }

    private static void SaveStatuses(SettingsRepository settings, List<BackupDestinationResult> results)
    {
        try
        {
            settings.Set(StatusSettingKey, JsonSerializer.Serialize(results));
            var failed = results.Count(r => !r.Success);
            settings.AddAudit("backup.destination",
                failed == 0
                    ? $"{results.Count} tujuan backup tersalin & terverifikasi"
                    : $"{results.Count - failed} tujuan berhasil, {failed} gagal");
        }
        catch (Exception ex)
        {
            AppLog.Warning("backup", "Status salin tujuan backup gagal disimpan: " + ex.Message);
        }
    }

    public static string StatusText(SettingsRepository settings)
    {
        var destinations = GetDestinations(settings);
        if (destinations.Count == 0) return "Belum ada folder tujuan tambahan (atur di Data & Ekspor atau kolom di atas).";
        var statuses = GetStatuses(settings)
            .OrderBy(r => r.Folder, StringComparer.OrdinalIgnoreCase).ToList();
        var lines = new List<string>
        {
            (AutoCopyEnabled(settings) ? "Salin otomatis aktif" : "Salin otomatis nonaktif") +
            $" untuk {destinations.Count} tujuan."
        };
        foreach (var folder in destinations)
        {
            var status = statuses.FirstOrDefault(s => string.Equals(s.Folder, folder, StringComparison.OrdinalIgnoreCase));
            if (status is null)
            {
                lines.Add($"BELUM DISALIN  {folder}");
                continue;
            }
            var when = status.AtUtc is { } at ? at.ToString("dd/MM/yyyy HH:mm") : "-";
            lines.Add($"{(status.Success ? "OK" : "GAGAL")}  {folder} ({when}): {status.Message}");
        }
        return string.Join("\n", lines);
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string CanonicalDirectory(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd('\\', '/');
        try
        {
            var info = new DirectoryInfo(full);
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            if (target is not null) return Path.GetFullPath(target.FullName).TrimEnd('\\', '/');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return full;
    }
}
