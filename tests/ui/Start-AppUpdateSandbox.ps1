# Menjalankan uji update dalam aplikasi (GitHub Releases) di Windows Sandbox dari host.
param(
    [Parameter(Mandatory = $true)][string]$OldInstaller,
    [string]$NewVersion = '',
    [ValidateSet('GitHub', 'Folder')][string]$SourceMode = 'GitHub',
    [string]$LocalPackageDirectory = '',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'hasil\appupdate'),
    [int]$TimeoutSeconds = 560
)
$ErrorActionPreference = 'Stop'
$OldInstaller = (Resolve-Path -LiteralPath $OldInstaller).Path
$oldVer = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($OldInstaller).FileVersion
if (-not $oldVer) { throw "Versi installer tidak terbaca: $OldInstaller" }
$oldVer = ($oldVer.Trim() -replace '(\.0)+$', '')
if (-not $NewVersion) {
    $propsPath = Join-Path $PSScriptRoot '..\..\Directory.Build.props'
    [xml]$props = Get-Content -LiteralPath $propsPath -Raw
    $NewVersion = [string](@($props.Project.PropertyGroup.HeePosVersion | Where-Object { $_ })[0])
}
if ($NewVersion -notmatch '^\d+\.\d+\.\d+$') { throw "Versi target tidak valid: $NewVersion" }
$root = Join-Path $env:TEMP ("heepos-appupdate-sandbox-{0}-{1}-{2}" -f $oldVer, $NewVersion, (Get-Date -Format 'yyyyMMdd-HHmmss'))
$share = Join-Path $root 'share'
New-Item -ItemType Directory -Force -Path $share | Out-Null
foreach ($name in @('UiTestLib.ps1', 'UiAppUpdateTest.ps1', 'RunAppUpdateTest.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $share $name) -Force
}
Copy-Item -LiteralPath $OldInstaller -Destination (Join-Path $share "HeePOS-Setup-$oldVer.exe") -Force
if ($SourceMode -eq 'Folder') {
    if (-not $LocalPackageDirectory) { throw 'Mode Folder memerlukan -LocalPackageDirectory berisi update.json, signature, dan installer.' }
    $packageDir = (Resolve-Path -LiteralPath $LocalPackageDirectory).Path
    $manifestPath = Join-Path $packageDir 'update.json'
    $signaturePath = Join-Path $packageDir 'update.json.sig'
    $secondaryPath = Join-Path $packageDir 'update.json.sig2'
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw "update.json tidak ditemukan: $manifestPath" }
    if (-not (Test-Path -LiteralPath $signaturePath -PathType Leaf)) { throw "update.json.sig tidak ditemukan: $signaturePath" }
    $manifest = [IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json
    $packageFile = [string]$manifest.file
    if (-not $packageFile -or $packageFile -match '[\\/:]' -or $packageFile -notmatch '\.exe$') { throw "Nama installer manifest tidak valid: $packageFile" }
    $packageInstaller = Join-Path $packageDir $packageFile
    if (-not (Test-Path -LiteralPath $packageInstaller -PathType Leaf)) { throw "Installer manifest tidak ditemukan: $packageInstaller" }
    if ([string]$manifest.version -ne $NewVersion) { throw "Versi manifest $($manifest.version) berbeda dari target $NewVersion." }
    $sharePackage = Join-Path $share 'update-source'
    New-Item -ItemType Directory -Force -Path $sharePackage | Out-Null
    Copy-Item -LiteralPath $manifestPath -Destination (Join-Path $sharePackage 'update.json') -Force
    Copy-Item -LiteralPath $signaturePath -Destination (Join-Path $sharePackage 'update.json.sig') -Force
    if (Test-Path -LiteralPath $secondaryPath -PathType Leaf) {
        Copy-Item -LiteralPath $secondaryPath -Destination (Join-Path $sharePackage 'update.json.sig2') -Force
    }
    Copy-Item -LiteralPath $packageInstaller -Destination (Join-Path $sharePackage $packageFile) -Force
}
$extraGuestArgs = if ($SourceMode -eq 'Folder') { ' -SourceMode Folder -UpdateFolder C:\QA\update-source' } else { ' -SourceMode GitHub' }

$shareXml = [System.Security.SecurityElement]::Escape($share)
$wsb = @"
<Configuration>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$shareXml</HostFolder>
      <SandboxFolder>C:\QA</SandboxFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\QA\RunAppUpdateTest.ps1 -Tag appupdate -OldVersion $oldVer -NewVersion $NewVersion$extraGuestArgs</Command>
  </LogonCommand>
</Configuration>
"@
$wsbPath = Join-Path $root 'run-appupdate.wsb'
Set-Content -LiteralPath $wsbPath -Value $wsb -Encoding ASCII

Write-Host "sandbox root: $root mode=$SourceMode"
Start-Process -FilePath "$env:SystemRoot\System32\WindowsSandbox.exe" -ArgumentList ('"' + $wsbPath + '"')
$logFile = Join-Path $share 'guest-app-update-log.txt'
$sw = [Diagnostics.Stopwatch]::StartNew()
$log = ''
do {
    Start-Sleep -Seconds 5
    if (Test-Path -LiteralPath $logFile) { $log = Get-Content -LiteralPath $logFile -Raw -ErrorAction SilentlyContinue }
} while ($sw.Elapsed.TotalSeconds -lt $TimeoutSeconds -and $log -notmatch 'done exit=')
Write-Host "elapsed=$([int]$sw.Elapsed.TotalSeconds)s"
Write-Host $log

$src = Join-Path $share 'hasil\appupdate'
if (Test-Path -LiteralPath $src) {
    $dest = [IO.Path]::GetFullPath($OutputDirectory)
    if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    foreach ($it in @(Get-ChildItem -LiteralPath $src -Force)) {
        Copy-Item -LiteralPath $it.FullName -Destination $dest -Recurse -Force
    }
    Write-Host "hasil disalin ke: $dest"
}
else {
    Write-Warning "Hasil tidak ditemukan di $src"
}
if ($log -notmatch 'done exit=') { Write-Warning 'Sandbox belum selesai dalam batas waktu'; exit 2 }
if ($log -notmatch 'done exit=0(\D|$)') { exit 1 }
exit 0
