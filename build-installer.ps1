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

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "dotnet SDK tidak ditemukan. Pasang .NET 10 SDK terlebih dahulu."
}

if (-not $SkipPublish) {
    Write-Host "1/2 Membuat publish aplikasi..."
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "publish.ps1")
    if ($LASTEXITCODE -ne 0) { throw "Publish aplikasi gagal." }
}
elseif (-not (Test-Path (Join-Path $publishDir "HeePOS.exe"))) {
    throw "Folder publish belum ada. Jalankan tanpa -SkipPublish terlebih dahulu."
}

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

Write-Host "2/2 Membuat installer versi $version..."
& $iscc "/DMyAppVersion=$version" $iss
if ($LASTEXITCODE -ne 0) { throw "Pembuatan installer gagal." }

$output = Join-Path $root "installer\output\HeePOS-Setup-$version.exe"
if (-not (Test-Path $output)) { throw "File installer tidak ditemukan: $output" }

$size = [math]::Round((Get-Item $output).Length / 1MB, 1)
Write-Host ""
Write-Host "Selesai: $output ($size MB)"
