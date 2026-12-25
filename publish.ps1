param(
    [string]$Output = (Join-Path $PSScriptRoot "publish"),
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"
$project = Join-Path $PSScriptRoot "src\HeePOS\HeePOS.csproj"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "dotnet SDK tidak ditemukan. Pasang .NET 10 SDK terlebih dahulu."
}

if ($FrameworkDependent) {
    Write-Host "Membuat paket framework-dependent (komputer toko perlu .NET 10 Desktop Runtime)..."
    dotnet publish $project -c Release -o $Output --nologo -p:RestoreLockedMode=true
}
else {
    Write-Host "Membuat paket self-contained untuk Windows x64..."
    dotnet publish $project -c Release -r win-x64 --self-contained true -o $Output --nologo -p:RestoreLockedMode=true
}

if ($LASTEXITCODE -ne 0) { throw "Publish gagal." }

Copy-Item (Join-Path $PSScriptRoot "README.md") (Join-Path $Output "README.md") -Force
Copy-Item (Join-Path $PSScriptRoot "CHANGELOG.md") (Join-Path $Output "CHANGELOG.md") -Force
Copy-Item (Join-Path $PSScriptRoot "LICENSE") (Join-Path $Output "LICENSE") -Force

$appExe = Join-Path $Output "HeePOS.exe"
if (Test-Path -LiteralPath $appExe) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "tools\SignArtifact.ps1") `
        -Files $appExe -Description "aplikasi HeePOS"
    if ($LASTEXITCODE -ne 0) { throw "Code signing aplikasi gagal." }
}

Write-Host ""
Write-Host "Selesai. Folder aplikasi: $Output"
Write-Host "Jalankan HeePOS.exe dari folder tersebut."
