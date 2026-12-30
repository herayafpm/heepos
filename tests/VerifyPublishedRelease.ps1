# Verifikasi pasca-rilis aset update GitHub Releases: update.json/update.json.sig
# dari API rilis dan endpoint releases/latest/download, checksum installer, serta
# ringkasan QA/SBOM. Tidak memerlukan .NET SDK; memakai PowerShell 7 (.NET RSA).
param(
    [string]$Repository = 'herayafpm/heepos',
    [Parameter(Mandatory = $true)][string]$Tag,
    [string]$PublicKeyPath = (Join-Path $PSScriptRoot '..\src\HeePOS\Resources\update-public.pem'),
    [int]$WaitSeconds = 300
)
$ErrorActionPreference = 'Stop'
if ($Tag -notmatch '^v(\d+\.\d+\.\d+)$') { throw "Tag tidak valid: $Tag" }
$expectedVersion = $Matches[1]
$apiHeaders = @{ 'User-Agent' = 'HeePOS-QA'; 'Accept' = 'application/vnd.github+json' }
$deadline = [DateTime]::UtcNow.AddSeconds($WaitSeconds)
$release = $null
while ([DateTime]::UtcNow -lt $deadline) {
    try {
        $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repository/releases/tags/$Tag" -Headers $apiHeaders
        if ($release -and -not $release.draft -and -not $release.prerelease -and @($release.assets).Count -gt 0) { break }
    }
    catch { }
    Start-Sleep -Seconds 10
}
if (-not $release) { throw "Rilis $Tag tidak ditemukan dalam batas waktu." }
if ($release.draft -or $release.prerelease) { throw "Rilis $Tag masih draft/prerelease." }
$assets = @{}
foreach ($asset in @($release.assets)) { $assets[[string]$asset.name] = $asset }
$required = @("HeePOS-Setup-$expectedVersion.exe", 'update.json', 'update.json.sig', 'SHA256SUMS.txt', "qa-summary-$expectedVersion.md", "sbom-$expectedVersion.cdx.json")
foreach ($name in $required) {
    if (-not $assets.ContainsKey($name)) { throw "Aset rilis $Tag tidak ditemukan: $name" }
}
Write-Host "PASS  Rilis $Tag published dengan aset wajib"

$temp = Join-Path $env:TEMP ('heepos-published-qa-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $temp | Out-Null
try {
    function Download-Asset([string]$Name, [string]$Target) {
        Invoke-WebRequest -Uri $assets[$Name].browser_download_url -OutFile $Target -Headers @{ 'User-Agent' = 'HeePOS-QA' }
        if (-not (Test-Path -LiteralPath $Target -PathType Leaf)) { throw "Gagal mengunduh aset $Name" }
    }
    foreach ($name in @("HeePOS-Setup-$expectedVersion.exe", 'update.json', 'update.json.sig', 'SHA256SUMS.txt')) {
        Download-Asset $name (Join-Path $temp $name)
    }
    $manifestBytes = [IO.File]::ReadAllBytes((Join-Path $temp 'update.json'))
    $manifest = [Text.Encoding]::UTF8.GetString($manifestBytes) | ConvertFrom-Json
    if ([string]$manifest.version -ne $expectedVersion) { throw "update.json versi $($manifest.version) != $expectedVersion." }
    if ([string]$manifest.file -ne "HeePOS-Setup-$expectedVersion.exe") { throw "update.json file tidak cocok: $($manifest.file)." }
    Write-Host "PASS  update.json versi dan nama file cocok ($expectedVersion)"

    $blocks = @([regex]::Matches([IO.File]::ReadAllText($PublicKeyPath),
        '-----BEGIN PUBLIC KEY-----.*?-----END PUBLIC KEY-----',
        [Text.RegularExpressions.RegexOptions]::Singleline) | ForEach-Object { $_.Value.Trim() })
    if ($blocks.Count -lt 1) { throw 'Public key update tidak ditemukan.' }
    $signature = [Convert]::FromBase64String([IO.File]::ReadAllText((Join-Path $temp 'update.json.sig')).Trim())
    $verified = $false
    foreach ($block in $blocks) {
        $rsa = [Security.Cryptography.RSA]::Create()
        try {
            $rsa.ImportFromPem($block)
            if ($rsa.VerifyData($manifestBytes, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256,
                    [Security.Cryptography.RSASignaturePadding]::Pss)) { $verified = $true; break }
        }
        finally { $rsa.Dispose() }
    }
    if (-not $verified) { throw 'Tanda tangan update.json.sig tidak cocok dengan public key tertanam.' }
    Write-Host 'PASS  Tanda tangan update.json.sig cocok dengan public key tertanam'

    $installerHash = (Get-FileHash -LiteralPath (Join-Path $temp "HeePOS-Setup-$expectedVersion.exe") -Algorithm SHA256).Hash.ToLowerInvariant()
    if ([string]$manifest.sha256 -ne $installerHash) { throw 'SHA256 installer tidak cocok dengan update.json.' }
    if (-not ([IO.File]::ReadAllText((Join-Path $temp 'SHA256SUMS.txt')) -match [regex]::Escape($installerHash))) {
        throw 'SHA256 installer tidak cocok dengan SHA256SUMS.txt.'
    }
    Write-Host "PASS  Checksum installer cocok dengan manifest dan SHA256SUMS.txt ($installerHash)"

    # Verifikasi endpoint publik yang dipakai auto-update GitHub Releases.
    $latestManifestPath = Join-Path $temp 'latest-update.json'
    $latestSigPath = Join-Path $temp 'latest-update.json.sig'
    Invoke-WebRequest -Uri "https://github.com/$Repository/releases/latest/download/update.json" -OutFile $latestManifestPath -Headers @{ 'User-Agent' = 'HeePOS-QA' }
    Invoke-WebRequest -Uri "https://github.com/$Repository/releases/latest/download/update.json.sig" -OutFile $latestSigPath -Headers @{ 'User-Agent' = 'HeePOS-QA' }
    $latestBytes = [IO.File]::ReadAllBytes($latestManifestPath)
    $latest = [Text.Encoding]::UTF8.GetString($latestBytes) | ConvertFrom-Json
    if ([string]$latest.version -ne $expectedVersion) { throw "releases/latest/download/update.json versi $($latest.version) != $expectedVersion." }
    $latestSig = [Convert]::FromBase64String([IO.File]::ReadAllText($latestSigPath).Trim())
    $latestVerified = $false
    foreach ($block in $blocks) {
        $rsa = [Security.Cryptography.RSA]::Create()
        try {
            $rsa.ImportFromPem($block)
            if ($rsa.VerifyData($latestBytes, $latestSig, [Security.Cryptography.HashAlgorithmName]::SHA256,
                    [Security.Cryptography.RSASignaturePadding]::Pss)) { $latestVerified = $true; break }
        }
        finally { $rsa.Dispose() }
    }
    if (-not $latestVerified) { throw 'Tanda tangan releases/latest/download/update.json.sig tidak valid.' }
    Write-Host 'PASS  releases/latest/download/update.json dan .sig cocok dengan versi rilis'
}
finally {
    try { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue } } catch { }
}
Write-Host "Verifikasi rilis publik $Tag selesai."
