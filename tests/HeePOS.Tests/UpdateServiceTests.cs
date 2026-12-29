using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HeePOS.Data;
using HeePOS.Services;
using Xunit;

namespace HeePOS.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class UpdateServiceTests : IDisposable
{
    private const string NewVersion = "99.0.0";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "heepos-update-" + Guid.NewGuid().ToString("N"));
    private readonly string _folder;
    private readonly string _installer;
    private readonly RSA _key = RSA.Create(2048);
    private readonly SettingsRepository _settings = new();
    private readonly UpdateService _service;
    private readonly string _sha;

    public UpdateServiceTests()
    {
        _folder = Path.Combine(_root, "src");
        Directory.CreateDirectory(_folder);
        _installer = Path.Combine(_folder, "HeePOS-Setup-99.0.0.exe");
        File.WriteAllBytes(_installer, [1, 2, 3, 4, 5]);
        _sha = UpdateService.ComputeSha256(_installer);
        _service = new UpdateService(_settings, _key.ExportSubjectPublicKeyInfoPem());
    }

    public void Dispose()
    {
        _key.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private void Publish(string version = NewVersion, string? sha = null, string? file = null,
        RSA? signer = null, bool writeSignature = true)
    {
        var manifest = Path.Combine(_folder, "update.json");
        File.WriteAllText(manifest, JsonSerializer.Serialize(new
        {
            version,
            file = file ?? Path.GetFileName(_installer),
            sha256 = sha ?? _sha,
            notes = "Catatan uji"
        }));
        var sig = Path.Combine(_folder, "update.json.sig");
        if (!writeSignature) { if (File.Exists(sig)) File.Delete(sig); return; }
        File.WriteAllText(sig, Convert.ToBase64String((signer ?? _key).SignData(
            File.ReadAllBytes(manifest), HashAlgorithmName.SHA256, RSASignaturePadding.Pss)));
    }

    [Fact]
    public void Sha256_matches_known_vector()
    {
        var file = Path.Combine(_root, "abc.bin");
        File.WriteAllBytes(file, Encoding.ASCII.GetBytes("abc"));
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            UpdateService.ComputeSha256(file));
    }

    [Fact]
    public void Signed_newer_manifest_is_available_with_details()
    {
        Publish();
        var result = _service.Check(_folder);
        Assert.True(result.Success, result.Message);
        Assert.True(result.Available);
        Assert.Equal(NewVersion, result.NewVersion);
        Assert.Equal(_sha, result.Sha256);
        Assert.Equal(5, result.PackageSize);
        Assert.Equal("Catatan uji", result.Notes);
        Assert.Equal(Path.GetFullPath(_installer), result.InstallerPath, ignoreCase: true);
    }

    [Theory]
    [InlineData("v99.0.0")]
    [InlineData("99.0")]
    [InlineData("99.0.0.1")]
    public void Version_formats_are_normalised(string version)
    {
        Publish(version);
        var result = _service.Check(_folder);
        Assert.True(result.Success && result.Available, result.Message);
    }

    [Theory]
    [InlineData("1.4.0")]
    [InlineData("1.3.0")]
    [InlineData("1.2.8")]
    [InlineData("1.0.0")]
    [InlineData("0.0.1")]
    public void Same_or_older_version_is_not_an_update(string version)
    {
        Publish(version);
        var result = _service.Check(_folder);
        Assert.True(result.Success);
        Assert.False(result.Available);
    }

    [Fact]
    public void Invalid_version_text_is_rejected()
    {
        Publish("bukan-versi");
        var result = _service.Check(_folder);
        Assert.False(result.Success);
    }

    [Fact]
    public void Manifest_signed_with_another_key_is_rejected()
    {
        using var attacker = RSA.Create(2048);
        Publish(signer: attacker);
        var result = _service.Check(_folder);
        Assert.False(result.Success);
        Assert.Contains("Tanda tangan", result.Message);
    }

    [Fact]
    public void Manifest_edited_after_signing_is_rejected()
    {
        Publish();
        var path = Path.Combine(_folder, "update.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace("99.0.0", "99.0.1"));
        var result = _service.Check(_folder);
        Assert.False(result.Success);
        Assert.Contains("Tanda tangan", result.Message);
    }

    [Fact]
    public void Missing_signature_or_manifest_or_folder_is_rejected()
    {
        Publish(writeSignature: false);
        Assert.Contains("update.json.sig", _service.Check(_folder).Message);

        File.Delete(Path.Combine(_folder, "update.json"));
        Assert.Contains("update.json tidak ditemukan", _service.Check(_folder).Message);

        Assert.Contains("tidak ditemukan", _service.Check(Path.Combine(_root, "nope")).Message);
    }

    [Fact]
    public void Garbage_signature_text_is_rejected()
    {
        Publish();
        File.WriteAllText(Path.Combine(_folder, "update.json.sig"), "bukan base64 !!!");
        Assert.False(_service.Check(_folder).Success);
    }

    [Theory]
    [InlineData("..\\evil.exe")]
    [InlineData("../evil.exe")]
    [InlineData("sub/evil.exe")]
    [InlineData("C:evil.exe")]
    [InlineData("installer.msi")]
    [InlineData("")]
    public void Unsafe_installer_names_are_rejected_even_when_signed(string file)
    {
        Publish(file: file);
        var result = _service.Check(_folder);
        Assert.False(result.Success);
    }

    [Theory]
    [InlineData("deadbeef")]
    [InlineData("")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void Malformed_checksum_is_rejected(string sha)
    {
        Publish(sha: sha);
        Assert.False(_service.Check(_folder).Success);
    }

    [Fact]
    public void Checksum_mismatch_and_missing_installer_are_rejected()
    {
        Publish(sha: new string('a', 64));
        Assert.Contains("Checksum", _service.Check(_folder).Message);

        Publish();
        File.Delete(_installer);
        Assert.False(_service.Check(_folder).Success);
    }

    [Fact]
    public void Embedded_production_key_does_not_trust_a_test_key()
    {
        Publish();
        Assert.False(new UpdateService(_settings).Check(_folder).Success);
    }

    [Fact]
    public void Manifest_signed_by_either_embedded_transition_key_is_accepted()
    {
        using var nextKey = RSA.Create(2048);
        var dualService = new UpdateService(_settings,
            _key.ExportSubjectPublicKeyInfoPem() + Environment.NewLine + nextKey.ExportSubjectPublicKeyInfoPem());
        Publish();
        var oldResult = dualService.Check(_folder);
        Assert.True(oldResult.Success && oldResult.Available, oldResult.Message);

        Publish(signer: nextKey);
        var nextResult = dualService.Check(_folder);
        Assert.True(nextResult.Success && nextResult.Available, nextResult.Message);

        using var attacker = RSA.Create(2048);
        Publish(signer: attacker);
        Assert.False(dualService.Check(_folder).Success);
    }

    [Fact]
    public void Optional_secondary_signature_is_accepted_and_verified_during_staging()
    {
        using var attacker = RSA.Create(2048);
        Publish(signer: attacker);
        var manifestPath = Path.Combine(_folder, "update.json");
        var secondary = Convert.ToBase64String(_key.SignData(File.ReadAllBytes(manifestPath),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
        File.WriteAllText(Path.Combine(_folder, "update.json.sig2"), secondary);

        var result = _service.Check(_folder);
        Assert.True(result.Success && result.Available, result.Message);
        Assert.NotEmpty(result.SecondarySignatureBytes);
        var staged = _service.StageVerifiedPackage(result);
        try { Assert.Equal(_sha, UpdateService.ComputeSha256(staged)); }
        finally { Directory.Delete(Path.GetDirectoryName(staged)!, true); }

        // Jika signature tambahan dihapus dari hasil pemeriksaan, signature utama yang tidak valid ditolak.
        Assert.Throws<InvalidOperationException>(() => _service.StageVerifiedPackage(new UpdateCheckResult
        {
            Success = true, Available = true, NewVersion = result.NewVersion, InstallerPath = result.InstallerPath,
            Sha256 = result.Sha256, ManifestBytes = result.ManifestBytes, SignatureBytes = result.SignatureBytes
        }));
    }

    [Fact]
    public void Secondary_signature_alone_does_not_replace_required_primary_signature_file()
    {
        Publish(writeSignature: false);
        var manifestPath = Path.Combine(_folder, "update.json");
        File.WriteAllText(Path.Combine(_folder, "update.json.sig2"), Convert.ToBase64String(
            _key.SignData(File.ReadAllBytes(manifestPath), HashAlgorithmName.SHA256, RSASignaturePadding.Pss)));
        var result = _service.Check(_folder);
        Assert.False(result.Success);
        Assert.Contains("update.json.sig", result.Message);
    }

    [Fact]
    public void Staging_copies_a_verified_package()
    {
        Publish();
        var update = _service.Check(_folder);
        var staged = _service.StageVerifiedPackage(update);
        try
        {
            Assert.Equal(_sha, UpdateService.ComputeSha256(staged));
            Assert.NotEqual(update.InstallerPath, staged);
        }
        finally { Directory.Delete(Path.GetDirectoryName(staged)!, true); }
    }

    [Fact]
    public void Staging_rejects_a_package_swapped_after_the_check()
    {
        Publish();
        var update = _service.Check(_folder);
        File.WriteAllBytes(_installer, [9, 9, 9]);
        var error = Assert.Throws<InvalidOperationException>(() => _service.StageVerifiedPackage(update));
        Assert.Contains("Checksum", error.Message);
    }

    [Fact]
    public void Staging_rejects_tampered_manifest_bytes_or_identity()
    {
        Publish();
        var update = _service.Check(_folder);

        var tamperedBytes = update.ManifestBytes.ToArray();
        tamperedBytes[^2] ^= 0x01;
        Assert.Throws<InvalidOperationException>(() => _service.StageVerifiedPackage(new UpdateCheckResult
        {
            Success = true, Available = true, NewVersion = update.NewVersion, InstallerPath = update.InstallerPath,
            Sha256 = update.Sha256, ManifestBytes = tamperedBytes, SignatureBytes = update.SignatureBytes
        }));

        Assert.Throws<InvalidOperationException>(() => _service.StageVerifiedPackage(new UpdateCheckResult
        {
            Success = true, Available = true, NewVersion = "99.9.9", InstallerPath = update.InstallerPath,
            Sha256 = update.Sha256, ManifestBytes = update.ManifestBytes, SignatureBytes = update.SignatureBytes
        }));
    }

    [Fact]
    public void Apply_requires_an_available_successful_check()
    {
        Assert.Throws<InvalidOperationException>(() => _service.Apply(new UpdateCheckResult { Success = true, Available = false }));
        Assert.Throws<InvalidOperationException>(() => _service.Apply(new UpdateCheckResult { Success = false, Available = true }));
    }

    [Fact]
    public void Updater_script_escapes_single_quotes_and_runs_silently()
    {
        var script = UpdateService.BuildUpdaterScript(@"C:\Users\O'Brien\setup.exe", @"C:\Apps\Hee'POS\HeePOS.exe");
        Assert.Contains(@"'C:\Users\O''Brien\setup.exe'", script);
        Assert.Contains(@"'C:\Apps\Hee''POS\HeePOS.exe'", script);
        Assert.Contains("/VERYSILENT", script);
        Assert.Contains("Wait-Process -Id " + Environment.ProcessId, script);
    }
}
