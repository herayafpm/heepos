# Requires PowerShell 7 (System.Reflection.Metadata, .NET RSA-PSS and PEM support).
# Mode -AllowUnsignedManifest skips only the update manifest requirement; all other
# checks still run.
param(
    [string]$PublishDir,
    [string]$RestoreDir,
    [string]$PackageDir = (Join-Path $PSScriptRoot '../installer/output'),
    [string]$ReportPath,
    [switch]$AllowUnsignedManifest,
    [switch]$RequireSigned
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
[xml]$props = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw
$version = [string](@($props.Project.PropertyGroup.HeePosVersion | Where-Object { $_ })[0])
if (-not $version) { throw 'HeePosVersion tidak ditemukan di Directory.Build.props.' }
$expectedAssemblyVersion = "$version.0"
$buildInfoPath = Join-Path $PackageDir 'build-info.json'
if (Test-Path -LiteralPath $buildInfoPath) {
    $buildInfo = Get-Content -LiteralPath $buildInfoPath -Raw | ConvertFrom-Json
    if ($buildInfo.version -ne $version) { throw 'Build info berbeda versi dari source.' }
    if (-not $PublishDir) { $PublishDir = $buildInfo.publishDir }
    if (-not $RestoreDir) { $RestoreDir = $buildInfo.restoreDir }
}
if (-not $PublishDir) { $PublishDir = Join-Path $root 'publish' }
if (-not $RestoreDir) { $RestoreDir = Join-Path $root 'installer/restore-engine' }
$schemaSource = Get-Content -LiteralPath (Join-Path $root 'src/HeePOS/Data/Db.cs') -Raw
$match = [regex]::Match($schemaSource, 'CurrentSchemaVersion\s*=\s*(\d+)')
if (-not $match.Success) { throw 'Versi skema source tidak ditemukan.' }
$expectedSchema = [int]$match.Groups[1].Value
if (-not ('HeePosReleaseMetadata' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'ReleaseMetadata.cs') }
$checks = [Collections.Generic.List[string]]::new()
function Check([string]$Name, [bool]$Passed) {
    if (-not $Passed) { throw "Verifikasi rilis gagal: $Name" }
    $checks.Add($Name)
    Write-Host "PASS  $Name"
}
$app = Join-Path $PublishDir 'HeePOS.dll'
$helper = Join-Path $RestoreDir 'PosRestoreTool.dll'
foreach ($path in @($app, $helper)) {
    Check ("Versi assembly " + [IO.Path]::GetFileName($path)) ([Reflection.AssemblyName]::GetAssemblyName($path).Version.ToString() -eq $expectedAssemblyVersion)
    Check ("Skema " + [IO.Path]::GetFileName($path)) ([int][HeePosReleaseMetadata]::Constant($path, 'HeePOS.Data', 'Db', 'CurrentSchemaVersion') -eq $expectedSchema)
}
Check 'Versi AppInfo hasil publish' ([HeePosReleaseMetadata]::Constant($app, 'HeePOS.Infrastructure', 'AppInfo', 'Version') -eq $version)
$appProductVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($app).ProductVersion
$helperProductVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($helper).ProductVersion
Check 'Revisi build aplikasi dan helper konsisten' ($appProductVersion -ceq $helperProductVersion)
Check 'Changelog embedded sesuai versi' ([HeePosReleaseMetadata]::Resource($app, 'HeePOS.CHANGELOG.md').Contains("## [$version]"))
foreach ($pair in @(@($PublishDir, 'HeePOS'), @($RestoreDir, 'PosRestoreTool'))) {
    $folder, $name = $pair
    Check ("Versi executable $name") ([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $folder "$name.exe")).FileVersion -eq $expectedAssemblyVersion)
    $runtime = Get-Content -LiteralPath (Join-Path $folder "$name.runtimeconfig.json") -Raw | ConvertFrom-Json
    Check ("Runtime self-contained $name") (@($runtime.runtimeOptions.includedFrameworks).Count -gt 0 -and (Test-Path -LiteralPath (Join-Path $folder 'coreclr.dll')))
    $deps = Get-Content -LiteralPath (Join-Path $folder "$name.deps.json") -Raw | ConvertFrom-Json
    Check ("Target Windows x64 $name") ($deps.runtimeTarget.name.EndsWith('/win-x64'))
    $files = @(Get-ChildItem -LiteralPath $folder -Recurse -File)
    Check ("Tidak ada data toko/kunci privat di $name") (@($files | Where-Object { $_.Name -match '(?i)\.private\.pem$|^pos\.db(?:-|$)' }).Count -eq 0)
}
$file = "HeePOS-Setup-$version.exe"
$installer = Join-Path $PackageDir $file
Check 'File installer tersedia' (Test-Path -LiteralPath $installer -PathType Leaf)
$installerVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($installer)
$numericInstallerVersion = '{0}.{1}.{2}.{3}' -f $installerVersion.FileMajorPart, $installerVersion.FileMinorPart, $installerVersion.FileBuildPart, $installerVersion.FilePrivatePart
Check 'Versi executable installer' ($numericInstallerVersion -eq $expectedAssemblyVersion)
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
$checksum = Get-Content -LiteralPath (Join-Path $root 'SHA256SUMS.txt') -Raw
Check 'SHA256SUMS.txt cocok paket' ($checksum.Trim() -ceq "$hash  installer\output\$file")

$manifestPath = Join-Path $PackageDir 'update.json'
$signaturePath = Join-Path $PackageDir 'update.json.sig'
$hasManifest = Test-Path -LiteralPath $manifestPath -PathType Leaf
$hasSignature = Test-Path -LiteralPath $signaturePath -PathType Leaf
$manifestSigned = $false
if ($hasManifest -or $hasSignature) {
    Check 'Manifest pembaruan dan signature tersedia' ($hasManifest -and $hasSignature)
    $payload = [IO.File]::ReadAllBytes($manifestPath)
    $signatureCandidates = [Collections.Generic.List[byte[]]]::new()
    $signatureCandidates.Add([Convert]::FromBase64String([IO.File]::ReadAllText($signaturePath).Trim()))
    $secondaryPath = Join-Path $PackageDir 'update.json.sig2'
    if (Test-Path -LiteralPath $secondaryPath -PathType Leaf) {
        try {
            $secondary = [Convert]::FromBase64String([IO.File]::ReadAllText($secondaryPath).Trim())
            if ($secondary.Length -gt 0) { $signatureCandidates.Add($secondary) }
        } catch { Write-Warning "File update.json.sig2 tidak dapat dibaca dan diabaikan: $($_.Exception.Message)" }
    }
    $publicKeyText = [HeePosReleaseMetadata]::Resource($app, 'HeePOS.UpdatePublicKey')
    $publicKeys = @([regex]::Matches($publicKeyText, '-----BEGIN PUBLIC KEY-----.*?-----END PUBLIC KEY-----', [Text.RegularExpressions.RegexOptions]::Singleline) |
        ForEach-Object { $_.Value })
    if ($publicKeys.Count -eq 0) { $publicKeys = @($publicKeyText.Trim()) }
    $signatureValid = $false
    foreach ($publicKey in $publicKeys) {
        $rsa = [Security.Cryptography.RSA]::Create()
        try {
            $rsa.ImportFromPem($publicKey)
            foreach ($candidate in $signatureCandidates) {
                if ($rsa.VerifyData($payload, $candidate, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pss)) {
                    $signatureValid = $true
                    break
                }
            }
        } catch { } finally { $rsa.Dispose() }
        if ($signatureValid) { break }
    }
    Check 'Signature manifest dengan public key embedded aplikasi' $signatureValid
    $manifest = [Text.Encoding]::UTF8.GetString($payload) | ConvertFrom-Json
    Check 'Versi dan nama paket manifest' ($manifest.version -eq $version -and $manifest.file -ceq $file)
    Check 'SHA256 installer cocok manifest' ($hash -ceq $manifest.sha256)
    $manifestSigned = $true
}
elseif (-not $AllowUnsignedManifest) {
    throw 'Verifikasi rilis gagal: update.json dan update.json.sig tidak ditemukan. Jalankan tools/SignUpdate.ps1 terlebih dahulu atau gunakan -AllowUnsignedManifest untuk paket uji tanpa kunci privat.'
}
else {
    Write-Host 'INFO  Paket tanpa update.json/update.json.sig (mode -AllowUnsignedManifest).'
    $checks.Add('Paket tanpa manifest pembaruan bertanda tangan (mode uji)')
}

$authenticode = Get-AuthenticodeSignature -LiteralPath $installer
$appAuthenticode = Get-AuthenticodeSignature -LiteralPath (Join-Path $PublishDir 'HeePOS.exe')
$helperAuthenticode = Get-AuthenticodeSignature -LiteralPath (Join-Path $RestoreDir 'PosRestoreTool.exe')
if ($RequireSigned) {
    Check 'Authenticode installer valid (wajib)' (([string]$authenticode.Status) -eq 'Valid')
    Check 'Authenticode aplikasi valid (wajib)' (([string]$appAuthenticode.Status) -eq 'Valid')
    Check 'Authenticode mesin restore valid (wajib)' (([string]$helperAuthenticode.Status) -eq 'Valid')
}
$limitations = @(
    'Belum diuji install/upgrade/uninstall pada VM bersih.',
    'Belum diuji perangkat toko atau pemutusan listrik fisik.',
    'Signature manifest terpisah dari Authenticode Windows.'
)
if (-not $manifestSigned) {
    $limitations += 'Paket tanpa manifest bertanda tangan tidak dapat dipakai untuk pembaruan otomatis.'
}
$report = [ordered]@{
    version = $version; schema = $expectedSchema; installer = [IO.Path]::GetFullPath($installer)
    sha256 = $hash; sizeBytes = (Get-Item -LiteralPath $installer).Length
    appProductVersion = $appProductVersion; helperProductVersion = $helperProductVersion
    publishDir = [IO.Path]::GetFullPath($PublishDir); restoreDir = [IO.Path]::GetFullPath($RestoreDir)
    manifestSigned = $manifestSigned
    authenticode = [string]$authenticode.Status
    authenticodeApp = [string]$appAuthenticode.Status
    authenticodeHelper = [string]$helperAuthenticode.Status
    codeSigningRequired = [bool]$RequireSigned
    checks = @($checks)
    limitations = $limitations
}
if ($ReportPath) {
    [IO.File]::WriteAllText([IO.Path]::GetFullPath($ReportPath), ($report | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
}
$manifestStatus = if ($manifestSigned) { 'bertanda tangan' } else { 'tidak ada (mode uji)' }
Write-Host "Verifikasi paket $version / skema $expectedSchema selesai: $($checks.Count) pemeriksaan. Authenticode installer: $($authenticode.Status); aplikasi: $($appAuthenticode.Status); mesin restore: $($helperAuthenticode.Status). Manifest: $manifestStatus."
