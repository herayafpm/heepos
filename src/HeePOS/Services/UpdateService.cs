using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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
    public byte[] ManifestBytes { get; init; } = Array.Empty<byte>();
    public byte[] SignatureBytes { get; init; } = Array.Empty<byte>();
    public byte[] SecondarySignatureBytes { get; init; } = Array.Empty<byte>();
    public long PackageSize { get; init; }
    public DateTime CheckedAt { get; init; } = DateTime.Now;
    public string DownloadUrl { get; init; } = "";
    public string Repository { get; init; } = "";
    public bool RequiresDownload => !string.IsNullOrWhiteSpace(DownloadUrl);
}

/// <summary>
/// Pemeriksa pembaruan dari folder lokal/network share atau GitHub Releases.
/// Setelah aplikasi ditutup, installer dijalankan senyap lalu aplikasi dibuka kembali.
/// </summary>
public sealed class UpdateService
{
    public const string ModeFolder = "folder";
    public const string ModeGitHub = "github";
    public const string DefaultGitHubRepository = "herayafpm/heepos";
    private const string DefaultGitHubBaseUrl = "https://github.com";
    private const int MaxManifestBytes = 65_536;
    private const int MaxSignatureBytes = 4_096;
    private const long MaxInstallerBytes = 512L * 1024L * 1024L;
    private static readonly HttpClient SharedHttpClient = CreateHttpClient();
    private static readonly Regex PemPublicKeyBlock = new(
        @"-----BEGIN PUBLIC KEY-----.*?-----END PUBLIC KEY-----", RegexOptions.Singleline | RegexOptions.Compiled);

    private readonly SettingsRepository _settings;
    private readonly IReadOnlyList<string> _publicKeys;
    private readonly HttpClient _httpClient;
    private readonly string _gitHubBaseUrl;

    public UpdateService(SettingsRepository settings, string? publicKey = null, HttpClient? httpClient = null,
        string? gitHubBaseUrl = null, IEnumerable<string>? additionalPublicKeys = null)
    {
        _settings = settings;
        string keyText;
        if (publicKey is null)
        {
            using var resource = typeof(UpdateService).Assembly.GetManifestResourceStream("HeePOS.UpdatePublicKey")
                ?? throw new InvalidOperationException("Kunci verifikasi pembaruan tidak tersedia.");
            using var reader = new StreamReader(resource);
            keyText = reader.ReadToEnd();
        }
        else keyText = publicKey;

        var keys = ExtractPublicKeys(keyText);
        if (additionalPublicKeys is not null)
            foreach (var extra in additionalPublicKeys)
                foreach (var block in ExtractPublicKeys(extra))
                    if (!keys.Contains(block, StringComparer.Ordinal)) keys.Add(block);
        if (keys.Count == 0)
            throw new InvalidOperationException("Kunci verifikasi pembaruan tidak tersedia.");
        _publicKeys = keys;
        _httpClient = httpClient ?? SharedHttpClient;
        _gitHubBaseUrl = string.IsNullOrWhiteSpace(gitHubBaseUrl) ? DefaultGitHubBaseUrl : gitHubBaseUrl.TrimEnd('/');
    }

    private static List<string> ExtractPublicKeys(string? text)
    {
        var keys = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return keys;
        foreach (Match match in PemPublicKeyBlock.Matches(text))
            if (!keys.Contains(match.Value, StringComparer.Ordinal)) keys.Add(match.Value);
        if (keys.Count == 0) keys.Add(text.Trim());
        return keys;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HeePOS-Updater/" + AppInfo.Version);
        return client;
    }

    private UpdateManifest Authenticate(byte[] payload, byte[] signature, byte[]? secondarySignature = null)
    {
        var signatures = new List<byte[]>();
        if (signature.Length > 0) signatures.Add(signature);
        if (secondarySignature is { Length: > 0 }) signatures.Add(secondarySignature);
        var verified = false;
        foreach (var publicKey in _publicKeys)
        {
            using var rsa = RSA.Create();
            try { rsa.ImportFromPem(publicKey); }
            catch (Exception) { continue; }
            foreach (var candidate in signatures)
            {
                if (rsa.VerifyData(payload, candidate, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
                {
                    verified = true;
                    break;
                }
            }
            if (verified) break;
        }
        if (!verified)
            throw new InvalidOperationException("Tanda tangan pembaruan tidak cocok dengan penerbit tepercaya.");
        var manifest = JsonSerializer.Deserialize<UpdateManifest>(payload,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Manifest pembaruan kosong.");
        if (string.IsNullOrWhiteSpace(manifest.File) || manifest.File.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 ||
            manifest.File != Path.GetFileName(manifest.File) || !manifest.File.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Nama file pembaruan harus berupa nama installer .exe.");
        if (manifest.Sha256 is null || manifest.Sha256.Length != 64 || !manifest.Sha256.All(Uri.IsHexDigit))
            throw new InvalidOperationException("Checksum SHA256 pembaruan wajib diisi dengan 64 digit hex.");
        return manifest;
    }

    private UpdateManifest AuthenticateUpdateIdentity(UpdateCheckResult update)
    {
        var manifest = Authenticate(update.ManifestBytes, update.SignatureBytes, update.SecondarySignatureBytes);
        if (!TryVersion(manifest.Version, out var version) || !TryVersion(AppInfo.Version, out var current) || version <= current ||
            manifest.Version.Trim() != update.NewVersion ||
            !string.Equals(manifest.Sha256, update.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Identitas paket berubah sejak pemeriksaan.");
        return manifest;
    }

    public UpdateCheckResult Check(string? sourceFolder = null)
    {
        try { return CheckCore(sourceFolder); }
        catch (Exception ex) { return Fail("Pemeriksaan pembaruan gagal: " + ex.Message); }
    }

    /// <summary>Periksa rilis stable terbaru di GitHub Releases tanpa memerlukan token.</summary>
    public UpdateCheckResult CheckGitHub(string? repository = null, CancellationToken cancellation = default)
    {
        try { return CheckGitHubCoreAsync(repository, cancellation).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return Fail("Pemeriksaan pembaruan ke GitHub melewati batas waktu. Periksa koneksi internet."); }
        catch (Exception ex) { return Fail("Pemeriksaan pembaruan GitHub gagal: " + ex.Message); }
    }

    private async Task<UpdateCheckResult> CheckGitHubCoreAsync(string? repository, CancellationToken cancellation)
    {
        var repo = NormalizeRepository(string.IsNullOrWhiteSpace(repository) ? _settings.UpdateGitHubRepository : repository);
        if (repo is null)
            return Fail("Repositori GitHub tidak valid. Gunakan format pemilik/nama-repo.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        var manifestUrl = BuildGitHubDownloadUrl(repo, "update.json");
        var signatureUrl = manifestUrl + ".sig";
        byte[] payload;
        byte[] signatureBytes;
        byte[]? secondarySignatureBytes;
        try
        {
            payload = await GetBytesAsync(manifestUrl, MaxManifestBytes, token, "File update.json").ConfigureAwait(false);
            signatureBytes = await GetBytesAsync(signatureUrl, MaxSignatureBytes, token, "File update.json.sig").ConfigureAwait(false);
            secondarySignatureBytes = await GetOptionalBytesAsync(manifestUrl + ".sig2", MaxSignatureBytes, token,
                "File update.json.sig2").ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return Fail("Pemeriksaan pembaruan ke GitHub melewati batas waktu. Periksa koneksi internet."); }
        catch (HttpRequestException ex) { return Fail("Tidak dapat terhubung ke GitHub: " + ex.Message); }
        catch (Exception ex) { return Fail("Pemeriksaan pembaruan GitHub gagal: " + ex.Message); }

        UpdateManifest manifest;
        byte[] signature;
        byte[] secondarySignature = Array.Empty<byte>();
        try
        {
            signature = Convert.FromBase64String(Encoding.UTF8.GetString(signatureBytes).Trim());
            if (secondarySignatureBytes is { Length: > 0 })
                secondarySignature = Convert.FromBase64String(Encoding.UTF8.GetString(secondarySignatureBytes).Trim());
            manifest = Authenticate(payload, signature, secondarySignature);
        }
        catch (Exception ex)
        {
            return Fail("File update.json tidak dapat dibaca: " + ex.Message);
        }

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

        return new UpdateCheckResult
        {
            Success = true,
            Available = true,
            NewVersion = manifest.Version.Trim(),
            Message = $"Pembaruan {manifest.Version.Trim()} tersedia.",
            Notes = manifest.Notes,
            Sha256 = manifest.Sha256.Trim(),
            ManifestBytes = payload,
            SignatureBytes = signature,
            SecondarySignatureBytes = secondarySignature,
            DownloadUrl = BuildGitHubDownloadUrl(repo, manifest.File),
            Repository = repo
        };
    }

    private UpdateCheckResult CheckCore(string? sourceFolder)
    {
        var folder = string.IsNullOrWhiteSpace(sourceFolder) ? _settings.UpdateSourceFolder : sourceFolder;
        if (string.IsNullOrWhiteSpace(folder))
            return Fail("Folder sumber pembaruan belum diatur. Atur di Pengaturan → Tentang.");

        if (!Directory.Exists(folder))
            return Fail("Folder sumber pembaruan tidak ditemukan: " + folder);

        var manifestPath = Path.Combine(folder, "update.json");
        if (!File.Exists(manifestPath))
            return Fail("File update.json tidak ditemukan di folder sumber.");

        UpdateManifest manifest;
        byte[] payload;
        byte[] signature;
        byte[] secondarySignature = Array.Empty<byte>();
        try
        {
            var signaturePath = manifestPath + ".sig";
            var secondaryPath = manifestPath + ".sig2";
            if (!File.Exists(signaturePath)) return Fail("Tanda tangan update.json.sig tidak ditemukan.");
            if (new FileInfo(manifestPath).Length > MaxManifestBytes || new FileInfo(signaturePath).Length > MaxSignatureBytes)
                return Fail("File manifest atau tanda tangan terlalu besar.");
            payload = File.ReadAllBytes(manifestPath);
            signature = Convert.FromBase64String(File.ReadAllText(signaturePath).Trim());
            if (File.Exists(secondaryPath))
            {
                if (new FileInfo(secondaryPath).Length > MaxSignatureBytes)
                    return Fail("File manifest atau tanda tangan terlalu besar.");
                var secondaryText = File.ReadAllText(secondaryPath).Trim();
                if (secondaryText.Length > 0)
                    secondarySignature = Convert.FromBase64String(secondaryText);
            }
            manifest = Authenticate(payload, signature, secondarySignature);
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
            if (!installer.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return Fail("Nama file pada update.json tidak valid.");
        }
        catch (Exception ex)
        {
            return Fail("Lokasi file pembaruan tidak valid: " + ex.Message);
        }

        if (!File.Exists(installer))
            return Fail($"File pembaruan \"{manifest.File}\" tidak ditemukan.");

        if ((File.GetAttributes(installer) & FileAttributes.ReparsePoint) != 0)
            return Fail("Installer berupa link tidak diperbolehkan.");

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
            ManifestBytes = payload,
            SignatureBytes = signature,
            SecondarySignatureBytes = secondarySignature,
            PackageSize = new FileInfo(installer).Length
        };
    }

    /// <summary>Unduh installer GitHub ke folder sementara setelah ulang verifikasi manifest.</summary>
    public UpdateCheckResult DownloadPackage(UpdateCheckResult update, IProgress<OperationProgress>? progress = null,
        CancellationToken cancellation = default)
        => DownloadPackageAsync(update, progress, cancellation).GetAwaiter().GetResult();

    private async Task<UpdateCheckResult> DownloadPackageAsync(UpdateCheckResult update,
        IProgress<OperationProgress>? progress, CancellationToken cancellation)
    {
        if (!update.Success || !update.Available)
            throw new InvalidOperationException("Tidak ada pembaruan yang dapat dipasang.");
        var repository = NormalizeRepository(update.Repository);
        if (repository is null)
            throw new InvalidOperationException("Sumber repositori GitHub pembaruan tidak valid.");

        var manifest = AuthenticateUpdateIdentity(update);
        var url = BuildGitHubDownloadUrl(repository, manifest.File);
        var downloadDir = Path.Combine(Path.GetTempPath(), "HeePOSUpdateDownload-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(downloadDir);
        var target = Path.Combine(downloadDir, "setup.exe");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        var token = timeout.Token;
        try
        {
            progress?.Report(new OperationProgress("Menghubungi GitHub..."));
            using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Unduhan installer gagal (HTTP {(int)response.StatusCode}).");
            var total = response.Content.Headers.ContentLength;
            if (total > MaxInstallerBytes)
                throw new InvalidOperationException("Ukuran installer terlalu besar.");

            progress?.Report(new OperationProgress($"Mengunduh {manifest.File}..."));
            long received = 0;
            var lastPercent = -1;
            var buffer = new byte[81920];
            using (var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
            using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, buffer.Length, useAsync: true))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), token).ConfigureAwait(false)) > 0)
                {
                    received += read;
                    if (received > MaxInstallerBytes)
                        throw new InvalidOperationException("Ukuran installer melebihi batas.");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    if (total is > 0)
                    {
                        var percent = (int)Math.Clamp(received * 100 / total.Value, 0, 100);
                        if (percent != lastPercent && (percent == 100 || lastPercent < 0 || percent - lastPercent >= 5))
                        {
                            lastPercent = percent;
                            progress?.Report(new OperationProgress($"Mengunduh {manifest.File}... {percent}%", percent));
                        }
                    }
                    else if (received % (1024 * 1024) < read)
                    {
                        progress?.Report(new OperationProgress($"Mengunduh {manifest.File}... {received / (1024 * 1024)} MB"));
                    }
                }
                await output.FlushAsync(token).ConfigureAwait(false);
                var actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                if (!string.Equals(actual, manifest.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Checksum installer yang diunduh tidak cocok.");
            }

            progress?.Report(new OperationProgress("Installer terverifikasi.", 100));
            return new UpdateCheckResult
            {
                Success = true,
                Available = true,
                CurrentVersion = update.CurrentVersion,
                NewVersion = update.NewVersion,
                Message = update.Message,
                Notes = update.Notes,
                InstallerPath = target,
                Sha256 = update.Sha256,
                ManifestBytes = update.ManifestBytes,
                SignatureBytes = update.SignatureBytes,
                SecondarySignatureBytes = update.SecondarySignatureBytes,
                PackageSize = received,
                CheckedAt = update.CheckedAt,
                Repository = repository
            };
        }
        catch
        {
            TryDeleteDirectory(downloadDir);
            throw;
        }
    }

    public void Apply(UpdateCheckResult update)
    {
        if (!update.Success || !update.Available)
            throw new InvalidOperationException("Tidak ada pembaruan yang dapat dipasang.");
        if (!File.Exists(update.InstallerPath))
            throw new FileNotFoundException("File installer pembaruan tidak ditemukan.", update.InstallerPath);

        var setupPath = StageVerifiedPackage(update);
        TryDeleteDownloadedSource(update.InstallerPath);
        var tempDir = Path.GetDirectoryName(setupPath)!;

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

        try
        {
            _settings.AddAudit("update.apply",
                $"Memasang pembaruan {update.NewVersion} (SHA256 {update.Sha256}, sumber {update.Repository})");
        }
        catch (Exception ex) { AppLog.Warning("update", "Audit pemasangan pembaruan gagal: " + ex.Message); }
        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
        AppLog.Info("update", $"Menjalankan pembaruan ke {update.NewVersion} dari {setupPath}");
    }

    public string StageVerifiedPackage(UpdateCheckResult update)
    {
        var manifest = AuthenticateUpdateIdentity(update);
        var tempDir = Path.Combine(Path.GetTempPath(), "HeePOSUpdate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var target = Path.Combine(tempDir, "setup.exe");
        try
        {
            File.Copy(update.InstallerPath, target, false);
            if (!string.Equals(ComputeSha256(target), manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Checksum paket berubah sejak pemeriksaan.");
            return target;
        }
        catch
        {
            try { File.Delete(target); Directory.Delete(tempDir); } catch { }
            throw;
        }
    }

    public static string BuildUpdaterScript(string setupPath, string targetExe)
    {
        static string Q(string value) => "'" + value.Replace("'", "''") + "'";

        return string.Join(Environment.NewLine,
            "$ErrorActionPreference = 'SilentlyContinue'",
            "Wait-Process -Id " + Environment.ProcessId + " -ErrorAction SilentlyContinue",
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

    private async Task<byte[]> GetBytesAsync(string url, int maxBytes, CancellationToken token, string label)
    {
        using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidOperationException(
                $"{label} tidak ditemukan di rilis terbaru GitHub. Pastikan repositori publik dan sudah memiliki rilis.");
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"{label} gagal diunduh (HTTP {(int)response.StatusCode}).");
        return await ReadLimitedAsync(response, maxBytes, token, label).ConfigureAwait(false);
    }

    private async Task<byte[]?> GetOptionalBytesAsync(string url, int maxBytes, CancellationToken token, string label)
    {
        using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"{label} gagal diunduh (HTTP {(int)response.StatusCode}).");
        return await ReadLimitedAsync(response, maxBytes, token, label).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, int maxBytes, CancellationToken token, string label)
    {
        if (response.Content.Headers.ContentLength > maxBytes)
            throw new InvalidOperationException($"{label} terlalu besar.");
        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), token).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > maxBytes)
                throw new InvalidOperationException($"{label} terlalu besar.");
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }

    private string BuildGitHubDownloadUrl(string repository, string fileName)
        => $"{_gitHubBaseUrl}/{repository}/releases/latest/download/{Uri.EscapeDataString(fileName)}";

    private static string? NormalizeRepository(string? repository)
    {
        var value = (repository ?? "").Trim().Trim('/');
        if (value.Length is 0 or > 200) return null;
        var parts = value.Split('/');
        if (parts.Length != 2) return null;
        foreach (var part in parts)
        {
            if (part.Length == 0 || part.Length > 100 || part is "." or "..") return null;
            if (!part.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')) return null;
        }
        return parts[0] + "/" + parts[1];
    }

    private static void TryDeleteDownloadedSource(string installerPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(installerPath)) return;
            var full = Path.GetFullPath(installerPath);
            var directory = Path.GetDirectoryName(full);
            if (directory is null) return;
            var tempRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
            if (!directory.StartsWith(tempRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
            if (!Path.GetFileName(directory).StartsWith("HeePOSUpdateDownload-", StringComparison.Ordinal)) return;
            if (File.Exists(full)) File.Delete(full);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
        catch { /* best-effort cleanup */ }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { /* best-effort cleanup */ }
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
