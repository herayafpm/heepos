using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HeePOS.Data;
using HeePOS.Infrastructure;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class GitHubUpdateServiceTests : IDisposable
{
    private const string Repository = "owner/repo";
    private const string AssetPrefix = "https://github.com/owner/repo/releases/latest/download/";
    private readonly RSA _key = RSA.Create(2048);
    private readonly SettingsRepository _settings = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "heepos-github-update-" + Guid.NewGuid().ToString("N"));

    public GitHubUpdateServiceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        _key.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(request.RequestUri!);
            return Task.FromResult(responder(request));
        }
    }

    private sealed class ImmediateProgress(Action<OperationProgress> report) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => report(value);
    }

    private sealed class Package
    {
        public byte[] Installer { get; init; } = [];
        public byte[] Manifest { get; init; } = [];
        public string Signature { get; init; } = "";
        public string Sha256 { get; init; } = "";
        public string FileName { get; init; } = "HeePOS-Setup-99.0.0.exe";
    }

    private Package Publish(string version = "99.0.0", RSA? signer = null, string? servedInstaller = null,
        string? manifestFile = null)
    {
        var fileName = manifestFile ?? "HeePOS-Setup-99.0.0.exe";
        var installer = servedInstaller is null
            ? Encoding.UTF8.GetBytes("fake installer " + version)
            : Encoding.UTF8.GetBytes(servedInstaller);
        var sha = Convert.ToHexString(SHA256.HashData(installer)).ToLowerInvariant();
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version,
            file = fileName,
            sha256 = sha,
            notes = "Catatan rilis GitHub"
        });
        var signature = Convert.ToBase64String((signer ?? _key).SignData(
            manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
        return new Package
        {
            Installer = installer, Manifest = manifest, Signature = signature, Sha256 = sha, FileName = fileName
        };
    }

    private static HttpResponseMessage Bytes(byte[] bytes, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new ByteArrayContent(bytes) };

    private static HttpResponseMessage Text(string text, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(text, Encoding.UTF8) };

    private (UpdateService Service, StubHandler Handler, List<OperationProgress> Progress) CreateService(
        Package package, Func<HttpRequestMessage, HttpResponseMessage?>? extra = null)
    {
        var handler = new StubHandler(request =>
        {
            var custom = extra?.Invoke(request);
            if (custom is not null) return custom;
            var path = request.RequestUri!.AbsoluteUri;
            if (path == AssetPrefix + "update.json") return Bytes(package.Manifest);
            if (path == AssetPrefix + "update.json.sig") return Text(package.Signature);
            if (path == AssetPrefix + package.FileName) return Bytes(package.Installer);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var progress = new List<OperationProgress>();
        var service = new UpdateService(_settings, _key.ExportSubjectPublicKeyInfoPem(), new HttpClient(handler));
        return (service, handler, progress);
    }

    private static int DownloadDirectoryCount()
        => Directory.GetDirectories(Path.GetTempPath(), "HeePOSUpdateDownload-*").Length;

    [Fact]
    public void Signed_GitHub_release_is_available_and_downloads_verified_package()
    {
        var package = Publish();
        var (service, handler, progress) = CreateService(package);
        var check = service.CheckGitHub(Repository);
        Assert.True(check.Success, check.Message);
        Assert.True(check.Available);
        Assert.True(check.RequiresDownload);
        Assert.Equal("99.0.0", check.NewVersion);
        Assert.Equal("Catatan rilis GitHub", check.Notes);
        Assert.Equal(Repository, check.Repository);
        Assert.Equal(AssetPrefix + "HeePOS-Setup-99.0.0.exe", check.DownloadUrl);
        Assert.Equal("", check.InstallerPath);
        Assert.Contains(handler.Requests, uri => uri.AbsoluteUri == AssetPrefix + "update.json");
        Assert.Contains(handler.Requests, uri => uri.AbsoluteUri == AssetPrefix + "update.json.sig");

        var downloaded = service.DownloadPackage(check,
            new ImmediateProgress(update => progress.Add(update)));
        try
        {
            Assert.True(File.Exists(downloaded.InstallerPath));
            Assert.Equal(package.Sha256, UpdateService.ComputeSha256(downloaded.InstallerPath));
            Assert.Equal(package.Installer.Length, downloaded.PackageSize);
            Assert.Equal("", downloaded.DownloadUrl);
            Assert.NotEmpty(progress);
            Assert.Equal(100, progress[^1].Percent);
            Assert.Contains(handler.Requests, uri => uri.AbsoluteUri == AssetPrefix + package.FileName);
        }
        finally
        {
            var dir = Path.GetDirectoryName(downloaded.InstallerPath);
            if (dir is not null) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void GitHub_manifest_with_wrong_key_or_tampered_payload_is_rejected()
    {
        using var attacker = RSA.Create(2048);
        var package = Publish(signer: attacker);
        var (service, _, _) = CreateService(package);
        var result = service.CheckGitHub(Repository);
        Assert.False(result.Success);
        Assert.Contains("Tanda tangan", result.Message);

        var tampered = package.Manifest.ToArray();
        tampered[^3] ^= 0x01;
        var (tamperedService, _, _) = CreateService(new Package
        {
            Installer = package.Installer,
            Manifest = tampered,
            Signature = package.Signature,
            Sha256 = package.Sha256,
            FileName = package.FileName
        });
        Assert.False(tamperedService.CheckGitHub(Repository).Success);
    }

    [Fact]
    public void GitHub_repository_validation_and_http_errors_are_reported_clearly()
    {
        var package = Publish();
        var (service, handler, _) = CreateService(package);
        Assert.False(service.CheckGitHub("owner/repo/extra").Success);
        Assert.False(service.CheckGitHub("../evil/repo").Success);
        Assert.False(service.CheckGitHub("owner/repo with space").Success);
        Assert.Empty(handler.Requests);

        var (notFound, _, _) = CreateService(package);
        var missing = notFound.CheckGitHub("other/missing");
        Assert.False(missing.Success);
        Assert.Contains("tidak ditemukan", missing.Message, StringComparison.OrdinalIgnoreCase);

        var (serverError, _, _) = CreateService(package, request =>
            request.RequestUri!.AbsoluteUri.EndsWith("/update.json", StringComparison.Ordinal)
                ? Text("error", HttpStatusCode.InternalServerError)
                : null);
        var failed = serverError.CheckGitHub(Repository);
        Assert.False(failed.Success);
        Assert.Contains("HTTP 500", failed.Message);
    }

    [Fact]
    public void GitHub_manifest_size_is_limited()
    {
        var package = Publish();
        var (service, _, _) = CreateService(package, request =>
            request.RequestUri!.AbsoluteUri.EndsWith("/update.json", StringComparison.Ordinal)
                ? Bytes(new byte[70_000])
                : null);
        var result = service.CheckGitHub(Repository);
        Assert.False(result.Success);
        Assert.Contains("terlalu besar", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GitHub_same_or_older_version_is_not_an_update()
    {
        var package = Publish("1.0.0");
        var (service, _, _) = CreateService(package);
        var result = service.CheckGitHub(Repository);
        Assert.True(result.Success, result.Message);
        Assert.False(result.Available);
    }

    [Fact]
    public void GitHub_download_rejects_checksum_mismatch_and_removes_temp_directory()
    {
        var manifestPackage = Publish();
        var after = DownloadDirectoryCount();
        var (service, _, _) = CreateService(manifestPackage,
            request => request.RequestUri!.AbsoluteUri.EndsWith(".exe", StringComparison.Ordinal)
                ? Bytes(Encoding.UTF8.GetBytes("tampered installer"))
                : null);
        var check = service.CheckGitHub(Repository);
        Assert.True(check.Success, check.Message);
        var error = Assert.Throws<InvalidOperationException>(() => service.DownloadPackage(check));
        Assert.Contains("Checksum", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(after, DownloadDirectoryCount());
    }

    [Fact]
    public void GitHub_download_cancellation_removes_temp_directory()
    {
        var package = Publish();
        var (service, _, _) = CreateService(package);
        var check = service.CheckGitHub(Repository);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var after = DownloadDirectoryCount();
        Assert.ThrowsAny<OperationCanceledException>(() => service.DownloadPackage(check, cancellation: canceled.Token));
        Assert.Equal(after, DownloadDirectoryCount());
    }

    [Fact]
    public void Embedded_production_key_does_not_trust_GitHub_test_key()
    {
        var package = Publish();
        var handler = new StubHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            if (uri.EndsWith("/update.json", StringComparison.Ordinal)) return Bytes(package.Manifest);
            if (uri.EndsWith("/update.json.sig", StringComparison.Ordinal)) return Text(package.Signature);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var service = new UpdateService(_settings, httpClient: new HttpClient(handler));
        var result = service.CheckGitHub(Repository);
        Assert.False(result.Success);
        Assert.Contains("Tanda tangan", result.Message);
    }

    [Fact]
    public void GitHub_optional_secondary_signature_is_fetched_and_allows_transition()
    {
        using var attacker = RSA.Create(2048);
        var package = Publish(signer: attacker);
        var secondary = Convert.ToBase64String(_key.SignData(package.Manifest,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
        var handler = new StubHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            if (uri.EndsWith("/update.json", StringComparison.Ordinal)) return Bytes(package.Manifest);
            if (uri.EndsWith("/update.json.sig", StringComparison.Ordinal)) return Text(package.Signature);
            if (uri.EndsWith("/update.json.sig2", StringComparison.Ordinal)) return Text(secondary);
            if (uri.EndsWith("/" + package.FileName, StringComparison.Ordinal)) return Bytes(package.Installer);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var service = new UpdateService(_settings, _key.ExportSubjectPublicKeyInfoPem(), new HttpClient(handler));
        var check = service.CheckGitHub(Repository);
        Assert.True(check.Success, check.Message);
        Assert.True(check.Available);
        Assert.NotEmpty(check.SecondarySignatureBytes);
        Assert.Contains(handler.Requests, uri => uri.AbsoluteUri == AssetPrefix + "update.json.sig2");

        var downloaded = service.DownloadPackage(check);
        try
        {
            Assert.True(File.Exists(downloaded.InstallerPath));
            Assert.NotEmpty(downloaded.SecondarySignatureBytes);
        }
        finally
        {
            var dir = Path.GetDirectoryName(downloaded.InstallerPath);
            if (dir is not null) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void GitHub_selected_setting_and_custom_repository_are_used_by_default()
    {
        var originalUseGitHub = _settings.UpdateUseGitHub;
        var originalRepo = _settings.UpdateGitHubRepository;
        var package = Publish();
        try
        {
            _settings.UpdateUseGitHub = true;
            _settings.UpdateGitHubRepository = Repository;
            var handler = new StubHandler(request =>
            {
                var uri = request.RequestUri!.AbsoluteUri;
                if (uri.EndsWith("/update.json", StringComparison.Ordinal)) return Bytes(package.Manifest);
                if (uri.EndsWith("/update.json.sig", StringComparison.Ordinal)) return Text(package.Signature);
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });
            var service = new UpdateService(_settings, _key.ExportSubjectPublicKeyInfoPem(), new HttpClient(handler));
            var result = service.CheckGitHub();
            Assert.True(result.Success, result.Message);
            Assert.Equal(Repository, result.Repository);
        }
        finally
        {
            _settings.UpdateGitHubRepository = originalRepo;
            _settings.UpdateUseGitHub = originalUseGitHub;
        }
    }
}
