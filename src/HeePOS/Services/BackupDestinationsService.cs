using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

public sealed record BackupDestinationResult(string Folder, bool Success, string Message);

/// <summary>
/// Salin backup terenkripsi terbaru ke beberapa tujuan lokal/USB/network share sekaligus.
/// Setiap salinan diverifikasi SHA-256 terhadap sumbernya.
/// </summary>
public static class BackupDestinationsService
{
    public const string SettingKey = "backup.destinations";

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

    public static List<BackupDestinationResult> CopyLatestToAll(SettingsRepository settings)
    {
        var source = OffsiteBackup.FindLatest(settings.BackupFolder)
            ?? throw new InvalidOperationException("Belum ada file backup. Jalankan Backup Sekarang terlebih dahulu.");
        var destinations = GetDestinations(settings);
        var results = new List<BackupDestinationResult>();
        foreach (var folder in destinations)
        {
            try
            {
                if (!Directory.Exists(folder)) throw new InvalidOperationException("Folder tujuan tidak ditemukan.");
                var target = Path.Combine(folder, Path.GetFileName(source));
                var temp = target + ".partial-" + Guid.NewGuid().ToString("N");
                try
                {
                    File.Copy(source, temp, true);
                    if (Hash(source) != Hash(temp)) throw new IOException("Hash salinan tidak cocok.");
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
                    try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
                }
                results.Add(new BackupDestinationResult(folder, true, $"Tersalin & terverifikasi: {target}"));
            }
            catch (Exception ex)
            {
                AppLog.Warning("backup", $"Salin backup ke {folder} gagal: {ex.Message}");
                results.Add(new BackupDestinationResult(folder, false, ex.Message));
            }
        }
        return results;
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
