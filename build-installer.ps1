param(
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$project = Join-Path $root "src\HeePOS\HeePOS.csproj"
$publishDir = Join-Path $root "publish"
$iss = Join-Path $root "installer\HeePOS.iss"
[xml]$projectXml = Get-Content -Raw $project
$version = $projectXml.Project.PropertyGroup.Version
if ($version -is [array]) { $version = $version[0] }
if (-not $version) { throw "Versi proyek tidak ditemukan di $project" }
$schemaText = Get-Content -LiteralPath (Join-Path $root 'src\HeePOS\Data\Db.cs') -Raw
$schemaMatch = [regex]::Match($schemaText, 'CurrentSchemaVersion\s*=\s*(\d+)')
if (-not $schemaMatch.Success) { throw 'Versi skema source tidak ditemukan.' }
$schemaVersion = [int]$schemaMatch.Groups[1].Value

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "dotnet SDK tidak ditemukan. Pasang .NET 10 SDK terlebih dahulu."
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

$updateKey = Join-Path $root "tools\UpdateKey\update-key.private.pem"
if (Test-Path -LiteralPath $updateKey) {
    & pwsh -NoProfile -File (Join-Path $root "tools\SignUpdate.ps1") -Installer $output -Version $version -Notes "Kandidat uji $version, skema $schemaVersion. Cadangkan data sebelum migrasi; binary skema lama tidak dapat membuka skema lebih baru."
    if ($LASTEXITCODE -ne 0) { throw "Penandatanganan manifest pembaruan gagal." }
    & pwsh -NoProfile -File (Join-Path $root 'tools\VerifyRelease.ps1') -PublishDir $publishDir -RestoreDir $restoreDir -ReportPath (Join-Path (Split-Path $output -Parent) "verification-$version.json")
    if ($LASTEXITCODE -ne 0) { throw 'Verifikasi paket gagal; jangan distribusikan installer ini.' }
}
else {
    Write-Host "Kunci pembaruan tidak tersedia; manifest bertanda tangan tidak dibuat."
}

$size = [math]::Round((Get-Item $output).Length / 1MB, 1)
Write-Host ""
Write-Host "Selesai: $output ($size MB)"
