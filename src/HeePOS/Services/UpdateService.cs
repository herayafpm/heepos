using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using HeePOS.Data;
using HeePOS.Infrastructure;

namespace HeePOS.Services;

public sealed class UpdateManifest
{
    public string Version { get; set; } = "";
    public string File { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string Notes { get; set; } = "";
    public bool Mandatory { get; set; }
}

public sealed class UpdateCheckResult
{
    public bool Success { get; init; }
    public bool Available { get; init; }
    public string CurrentVersion { get; init; } = AppInfo.Version;
    public string NewVersion { get; init; } = "";
    public string Message { get; init; } = "";
    public string Notes { get; init; } = "";
    public string InstallerPath { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public long PackageSize { get; init; }
    public DateTime CheckedAt { get; init; } = DateTime.Now;
}

/// <summary>
/// Pemeriksa pembaruan dari folder lokal/network share. Folder berisi update.json dan file installer.
/// Setelah aplikasi ditutup, installer dijalankan senyap lalu aplikasi dibuka kembali.
/// </summary>
public sealed class UpdateService
{
    private readonly SettingsRepository _settings;

    public UpdateService(SettingsRepository settings) => _settings = settings;

    public UpdateCheckResult Check(string? sourceFolder = null)
    {
        var folder = string.IsNullOrWhiteSpace(sourceFolder) ? _settings.UpdateSourceFolder : sourceFolder;
        if (string.IsNullOrWhiteSpace(folder))
            return Fail("Folder sumber pembaruan belum diatur. Atur di Pengaturan → Tentang.");

        if (!Directory.Exists(folder))
            return Fail("Folder sumber pembaruan tidak ditemukan: " + folder);

        var manifestPath = Path.Combine(folder, "update.json");
        if (!File.Exists(manifestPath))
            return Fail("File update.json tidak ditemukan di folder sumber.");

        UpdateManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<UpdateManifest>(
                File.ReadAllText(manifestPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex)
        {
            return Fail("File update.json tidak dapat dibaca: " + ex.Message);
        }

        if (manifest is null || string.IsNullOrWhiteSpace(manifest.Version) ||
            string.IsNullOrWhiteSpace(manifest.File))
            return Fail("File update.json tidak lengkap (versi dan file wajib diisi).");

        if (!TryVersion(manifest.Version, out var newVersion))
            return Fail("Versi pada update.json tidak valid: " + manifest.Version);
        if (!TryVersion(AppInfo.Version, out var currentVersion))
            return Fail("Versi aplikasi saat ini tidak valid: " + AppInfo.Version);

        if (newVersion <= currentVersion)
            return new UpdateCheckResult
            {
                Success = true,
                Available = false,
                NewVersion = manifest.Version.Trim(),
                Message = $"Aplikasi sudah memakai versi terbaru ({AppInfo.Version})."
            };

        string installer;
        try
        {
            var root = Path.GetFullPath(folder);
            installer = Path.GetFullPath(Path.Combine(folder, manifest.File));
            if (!installer.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return Fail("Nama file pada update.json tidak valid.");
        }
        catch (Exception ex)
        {
            return Fail("Lokasi file pembaruan tidak valid: " + ex.Message);
        }

        if (!File.Exists(installer))
            return Fail($"File pembaruan \"{manifest.File}\" tidak ditemukan.");

        if (!string.IsNullOrWhiteSpace(manifest.Sha256))
        {
            var actual = ComputeSha256(installer);
            if (!string.Equals(actual, manifest.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                return Fail("Checksum file pembaruan tidak cocok. Paket mungkin rusak atau belum selesai disalin.");
        }

        var notes = manifest.Notes;
        if (string.IsNullOrWhiteSpace(notes))
        {
            var changelog = Path.Combine(folder, "CHANGELOG.md");
            if (File.Exists(changelog))
            {
                try { notes = File.ReadAllText(changelog); } catch { /* opsional */ }
            }
        }

        return new UpdateCheckResult
        {
            Success = true,
            Available = true,
            NewVersion = manifest.Version.Trim(),
            Message = $"Pembaruan {manifest.Version.Trim()} tersedia.",
            Notes = notes,
            InstallerPath = installer,
            Sha256 = manifest.Sha256.Trim(),
            PackageSize = new FileInfo(installer).Length
        };
    }

    public void Apply(UpdateCheckResult update)
    {
        if (!update.Success || !update.Available)
            throw new InvalidOperationException("Tidak ada pembaruan yang dapat dipasang.");
        if (!File.Exists(update.InstallerPath))
            throw new FileNotFoundException("File installer pembaruan tidak ditemukan.", update.InstallerPath);

        var tempDir = Path.Combine(Path.GetTempPath(), "HeePOSUpdate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var setupPath = Path.Combine(tempDir, "setup.exe");
        File.Copy(update.InstallerPath, setupPath, true);

        if (!string.IsNullOrWhiteSpace(update.Sha256))
        {
            var actual = ComputeSha256(setupPath);
            if (!string.Equals(actual, update.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(setupPath); } catch { }
                throw new InvalidOperationException(
                    "Checksum file pembaruan berubah sejak pemeriksaan. Salin ulang paket dan periksa lagi.");
            }
        }

        var installedExe = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "HeePOS", "HeePOS.exe");
        if (!File.Exists(installedExe))
            throw new InvalidOperationException(
                "Folder instalasi HeePOS tidak ditemukan. Pembaruan otomatis hanya tersedia " +
                "untuk aplikasi yang dipasang dengan installer. Untuk versi portable, ganti folder " +
                "aplikasi secara manual.");

        var targetExe = installedExe;

        var scriptPath = Path.Combine(tempDir, "apply-update.ps1");
        File.WriteAllText(scriptPath, BuildUpdaterScript(setupPath, targetExe));

        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
        AppLog.Info("update", $"Menjalankan pembaruan ke {update.NewVersion} dari {update.InstallerPath}");
    }

    public static string BuildUpdaterScript(string setupPath, string targetExe)
    {
        static string Q(string value) => "'" + value.Replace("'", "''") + "'";

        return string.Join(Environment.NewLine,
            "$ErrorActionPreference = 'SilentlyContinue'",
            "Start-Sleep -Seconds 4",
            "$installer = " + Q(setupPath),
            "$target = " + Q(targetExe),
            "$p = Start-Process -FilePath $installer -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -Wait -PassThru",
            "if ($p.ExitCode -eq 0) {",
            "    Start-Sleep -Seconds 1",
            "    if (Test-Path $target) { Start-Process -FilePath $target }",
            "}",
            "Remove-Item $MyInvocation.MyCommand.Path -Force");
    }

    public static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static bool TryVersion(string text, out Version version)
    {
        var normalized = text.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(normalized, out var parsed))
        {
            version = new Version();
            return false;
        }

        version = new Version(parsed.Major, Math.Max(parsed.Minor, 0),
            Math.Max(parsed.Build, 0), Math.Max(parsed.Revision, 0));
        return true;
    }

    private static UpdateCheckResult Fail(string message)
        => new() { Success = false, Message = message };
}
