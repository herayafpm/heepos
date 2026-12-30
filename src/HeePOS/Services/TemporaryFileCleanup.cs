using System.IO;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

/// <summary>
/// Membersihkan sisa berkas sementara berisi data sensitif (plaintext validasi restore,
/// salinan database plaintext, direktori katalog/ekspor, dan staging restore) yang
/// tertinggal bila proses sebelumnya berhenti mendadak. Dipanggil saat aplikasi mulai.
/// </summary>
public static class TemporaryFileCleanup
{
    private static readonly string[] TempFilePrefixes =
    [
        "heepos-validate-",
        "heepos-plaintext-"
    ];

    private static readonly string[] TempDirectoryPrefixes =
    [
        "heepos-catalog-"
    ];

    private static readonly string[] UpdateDirectoryPrefixes =
    [
        "HeePOSUpdate-",
        "HeePOSUpdateDownload-"
    ];

    private static readonly string[] DataFilePatterns =
    [
        "restore-*.tmp",
        "backup.key.tmp-*",
        "*.enc-*"
    ];

    public static int CleanupStartup() => Cleanup(Path.GetTempPath(), AppPaths.DataDirectory);

    /// <summary>Membersihkan direktori yang diberikan; mengembalikan jumlah entri yang dihapus.</summary>
    public static int Cleanup(string tempRoot, string dataRoot)
    {
        var removed = 0;
        if (!string.IsNullOrWhiteSpace(tempRoot) && Directory.Exists(tempRoot))
            removed += CleanupTemp(tempRoot);
        if (!string.IsNullOrWhiteSpace(dataRoot) && Directory.Exists(dataRoot))
            removed += CleanupData(dataRoot);
        return removed;
    }

    private static int CleanupTemp(string tempRoot)
    {
        var removed = 0;
        foreach (var prefix in TempFilePrefixes)
        {
            foreach (var path in SafeEnumerateFiles(tempRoot, prefix + "*"))
            {
                if (TryDeleteFile(path)) removed++;
            }
        }
        foreach (var prefix in TempDirectoryPrefixes)
        {
            foreach (var path in SafeEnumerateDirectories(tempRoot, prefix + "*"))
            {
                if (TryDeleteDirectory(path)) removed++;
            }
        }
        var staleBefore = DateTime.UtcNow.AddDays(-1);
        foreach (var prefix in UpdateDirectoryPrefixes)
        {
            foreach (var path in SafeEnumerateDirectories(tempRoot, prefix + "*"))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(path) > staleBefore) continue;
                }
                catch (Exception) { continue; }
                if (TryDeleteDirectory(path)) removed++;
            }
        }
        return removed;
    }

    private static int CleanupData(string dataRoot)
    {
        var removed = 0;
        foreach (var pattern in DataFilePatterns)
        {
            foreach (var path in SafeEnumerateFiles(dataRoot, pattern))
            {
                // Staging enkripsi/database aktif tidak boleh dihapus bila masih dipegang proses lain.
                if (TryDeleteFile(path)) removed++;
            }
        }
        return removed;
    }

    private static IEnumerable<string> SafeEnumerateFiles(string root, string pattern)
    {
        try { return Directory.GetFiles(root, pattern, SearchOption.TopDirectoryOnly); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warning("cleanup", "Gagal membaca folder sementara: " + ex.Message);
            return Array.Empty<string>();
        }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string root, string pattern)
    {
        try { return Directory.GetDirectories(root, pattern, SearchOption.TopDirectoryOnly); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warning("cleanup", "Gagal membaca folder sementara: " + ex.Message);
            return Array.Empty<string>();
        }
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryDeleteDirectory(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return false;
            ClearReadOnly(path);
            Directory.Delete(path, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void ClearReadOnly(string root)
    {
        foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
        {
            try
            {
                var attributes = File.GetAttributes(file);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
