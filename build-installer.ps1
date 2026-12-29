param(
    [switch]$SkipPublish,
    [string]$UpdateNotes = '',
    [switch]$RequireSigned
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$publishDir = Join-Path $root "publish"
$iss = Join-Path $root "installer\HeePOS.iss"
[xml]$propsXml = Get-Content -LiteralPath (Join-Path $root "Directory.Build.props") -Raw
$version = $propsXml.Project.PropertyGroup.HeePosVersion
if ($version -is [array]) { $version = $version[0] }
if (-not $version) { throw "HeePosVersion tidak ditemukan di Directory.Build.props" }
$schemaText = Get-Content -LiteralPath (Join-Path $root 'src\HeePOS\Data\Db.cs') -Raw
$schemaMatch = [regex]::Match($schemaText, 'CurrentSchemaVersion\s*=\s*(\d+)')
if (-not $schemaMatch.Success) { throw 'Versi skema source tidak ditemukan.' }
$schemaVersion = [int]$schemaMatch.Groups[1].Value

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "dotnet SDK tidak ditemukan. Pasang .NET 10 SDK terlebih dahulu."
}
if (-not (Get-Command pwsh -ErrorAction SilentlyContinue)) {
    throw "PowerShell 7 (pwsh) diperlukan untuk verifikasi rilis dan penandatanganan manifest."
}

$updateKeyOverride = [Environment]::GetEnvironmentVariable('HEEPOS_UPDATE_KEY')
$updateKey = if (-not [string]::IsNullOrWhiteSpace($updateKeyOverride)) { $updateKeyOverride }
    else { Join-Path $root "tools\UpdateKey\update-key.private.pem" }
$updateKeyNext = [Environment]::GetEnvironmentVariable('HEEPOS_UPDATE_KEY_NEXT')
if (-not [string]::IsNullOrWhiteSpace($updateKeyOverride) -and -not (Test-Path -LiteralPath $updateKey -PathType Leaf)) {
    throw "HEEPOS_UPDATE_KEY menunjuk berkas yang tidak ditemukan: $updateKey"
}
if (-not [string]::IsNullOrWhiteSpace($updateKeyNext) -and -not (Test-Path -LiteralPath $updateKeyNext -PathType Leaf)) {
    throw "HEEPOS_UPDATE_KEY_NEXT menunjuk berkas yang tidak ditemukan: $updateKeyNext"
}
if (-not [string]::IsNullOrWhiteSpace($updateKeyNext) -and -not (Test-Path -LiteralPath $updateKey -PathType Leaf)) {
    throw "HEEPOS_UPDATE_KEY_NEXT memerlukan kunci utama pembaruan yang tersedia."
}
if ($RequireSigned) {
    $hasSigningIdentity = (-not [string]::IsNullOrWhiteSpace($env:HEEPOS_SIGN_PFX)) -or (-not [string]::IsNullOrWhiteSpace($env:HEEPOS_SIGN_CERT_SHA1))
    if (-not $hasSigningIdentity) {
        throw "Mode -RequireSigned memerlukan sertifikat code signing: set HEEPOS_SIGN_PFX (+ HEEPOS_SIGN_PFX_PASSWORD) atau HEEPOS_SIGN_CERT_SHA1. Lihat docs/CODE-SIGNING.md."
    }
    if (-not (Test-Path -LiteralPath $updateKey -PathType Leaf)) {
        throw "Mode -RequireSigned memerlukan kunci privat pembaruan agar update.json/update.json.sig ikut ditandatangani."
    }
}

if (-not $SkipPublish) {
    $stageRoot = Join-Path $root ("installer\build-stage\" + [Guid]::NewGuid().ToString('N'))
    $publishDir = Join-Path $stageRoot 'app'
    Write-Host "1/2 Membuat publish aplikasi..."
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "publish.ps1") -Output $publishDir
    if ($LASTEXITCODE -ne 0) { throw "Publish aplikasi gagal." }
}
elseif (-not (Test-Path (Join-Path $publishDir "HeePOS.exe"))) {
    throw "Folder publish belum ada. Jalankan tanpa -SkipPublish terlebih dahulu."
}

$publishedVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $publishDir 'HeePOS.dll')).Version.ToString(3)
if ($publishedVersion -ne $version) { throw "Versi publish $publishedVersion berbeda dari source $version. Bangun ulang tanpa -SkipPublish." }
if (-not $stageRoot) { $stageRoot = Join-Path $root ("installer\build-stage\" + [Guid]::NewGuid().ToString('N')) }
$restoreDir = Join-Path $stageRoot 'restore-engine'

$candidates = @(
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
)
$iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}
if (-not $iscc) {
    throw "Inno Setup 6 tidak ditemukan. Pasang dengan: winget install JRSoftware.InnoSetup"
}

Write-Host "Membuat mesin restore self-contained dari source validator aplikasi..."
dotnet publish (Join-Path $root "tools\PosRestoreTool\PosRestoreTool.csproj") -c Release -r win-x64 --self-contained true -o $restoreDir --nologo -p:RestoreLockedMode=true
if ($LASTEXITCODE -ne 0) { throw "Publish mesin restore gagal." }

$restoreExe = Join-Path $restoreDir "PosRestoreTool.exe"
if (Test-Path -LiteralPath $restoreExe) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "tools\SignArtifact.ps1") `
        -Files $restoreExe -Description "mesin restore HeePOS"
    if ($LASTEXITCODE -ne 0) { throw "Code signing mesin restore gagal." }
}

Write-Host "2/2 Membuat installer versi $version..."
& $iscc "/DMyAppVersion=$version" "/DMyPublishDir=$publishDir" "/DMyRestoreDir=$restoreDir" $iss
if ($LASTEXITCODE -ne 0) { throw "Pembuatan installer gagal." }

$output = Join-Path $root "installer\output\HeePOS-Setup-$version.exe"
if (-not (Test-Path $output)) { throw "File installer tidak ditemukan: $output" }

& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "tools\SignArtifact.ps1") `
    -Files $output -Description "installer HeePOS"
if ($LASTEXITCODE -ne 0) { throw "Code signing installer gagal." }

@{ version = [string]$version; publishDir = $publishDir; restoreDir = $restoreDir } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path (Split-Path $output -Parent) 'build-info.json') -Encoding utf8

$packageHash = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
"$packageHash  installer\output\HeePOS-Setup-$version.exe" |
    Set-Content -LiteralPath (Join-Path $root "SHA256SUMS.txt") -Encoding ascii

$hasUpdateKey = Test-Path -LiteralPath $updateKey -PathType Leaf
$verifyArgs = @(
    '-NoProfile', '-File', (Join-Path $root 'tools\VerifyRelease.ps1'),
    '-PublishDir', $publishDir, '-RestoreDir', $restoreDir,
    '-ReportPath', (Join-Path (Split-Path $output -Parent) "verification-$version.json")
)
if ($RequireSigned) { $verifyArgs += '-RequireSigned' }
if ($hasUpdateKey) {
    if ([string]::IsNullOrWhiteSpace($UpdateNotes)) {
        $UpdateNotes = "HeePOS $version (skema $schemaVersion). Cadangkan data sebelum migrasi; binary skema lama tidak dapat membuka skema lebih baru."
    }
    $signArgs = @('-NoProfile', '-File', (Join-Path $root "tools\SignUpdate.ps1"),
        '-Installer', $output, '-Version', $version, '-Notes', $UpdateNotes, '-KeyPath', $updateKey)
    if (-not [string]::IsNullOrWhiteSpace($updateKeyNext)) { $signArgs += @('-SecondaryKeyPath', $updateKeyNext) }
    & pwsh @signArgs
    if ($LASTEXITCODE -ne 0) { throw "Penandatanganan manifest pembaruan gagal." }
}
else {
    Write-Host "Kunci pembaruan tidak tersedia; manifest bertanda tangan tidak dibuat. Verifikasi dijalankan tanpa manifest."
    foreach ($stale in @('update.json.sig2')) {
        $stalePath = Join-Path (Split-Path $output -Parent) $stale
        if (Test-Path -LiteralPath $stalePath) { Remove-Item -LiteralPath $stalePath -Force }
    }
    $verifyArgs += '-AllowUnsignedManifest'
}
& pwsh @verifyArgs
if ($LASTEXITCODE -ne 0) { throw 'Verifikasi paket gagal; jangan distribusikan installer ini.' }

$size = [math]::Round((Get-Item $output).Length / 1MB, 1)
Write-Host ""
Write-Host "Selesai: $output ($size MB)"
