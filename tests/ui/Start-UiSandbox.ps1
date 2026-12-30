# Menjalankan UiUpgradeTest di Windows Sandbox dari host.
# Menyiapkan folder share (skrip tests/ui + dua installer), menulis konfigurasi
# .wsb sementara, meluncurkan Windows Sandbox, memantau guest-ui-log.txt sampai
# selesai, lalu menyalin hasil ke -OutputDirectory.
param(
    [ValidateSet('Advanced', 'OpenApp', 'Clean')]
    [string]$Mode = 'Advanced',
    [string]$NewInstaller = (Join-Path $PSScriptRoot '..\..\installer\output\HeePOS-Setup-1.20.0.exe'),
    [string]$OldInstaller = (Join-Path $PSScriptRoot '..\..\installer\output\HeePOS-Setup-1.19.0.exe'),
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'hasil'),
    [int]$TimeoutSeconds = 560
)
$ErrorActionPreference = 'Stop'
function Get-ShortVersion([string]$Path) {
    $v = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($Path).FileVersion
    if (-not $v) { throw "Versi file tidak terbaca: $Path" }
    $v = $v.Trim()
    return ($v -replace '(\.0)+$', '')
}
foreach ($src in @($OldInstaller, $NewInstaller)) {
    if (-not (Test-Path -LiteralPath $src)) { throw "Installer tidak ada: $src" }
}
$oldVer = Get-ShortVersion $OldInstaller
$newVer = Get-ShortVersion $NewInstaller
$root = Join-Path $env:TEMP ("heepos-ui-sandbox-{0}-{1}-{2}" -f $Mode, $newVer, (Get-Date -Format 'yyyyMMdd-HHmmss'))
$share = Join-Path $root 'share'
New-Item -ItemType Directory -Force -Path $share | Out-Null

foreach ($f in @('UiTestLib.ps1', 'UiUpgradeTest.ps1', 'RunUiTest.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $f) -Destination (Join-Path $share $f) -Force
}
Copy-Item -LiteralPath $OldInstaller -Destination (Join-Path $share "HeePOS-Setup-$oldVer.exe") -Force
Copy-Item -LiteralPath $NewInstaller -Destination (Join-Path $share "HeePOS-Setup-$newVer.exe") -Force

$wsb = @"
<Configuration>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$share</HostFolder>
      <SandboxFolder>C:\QA</SandboxFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\QA\RunUiTest.ps1 -Mode $Mode -Tag $Mode -OldVersion $oldVer -NewVersion $newVer</Command>
  </LogonCommand>
</Configuration>
"@
$wsbPath = Join-Path $root 'run-ui.wsb'
Set-Content -LiteralPath $wsbPath -Value $wsb -Encoding ASCII

Write-Host "sandbox root: $root"
Start-Process -FilePath "$env:SystemRoot\System32\WindowsSandbox.exe" -ArgumentList ('"' + $wsbPath + '"')
$logFile = Join-Path $share 'guest-ui-log.txt'
$sw = [Diagnostics.Stopwatch]::StartNew()
$log = ''
do {
    Start-Sleep -Seconds 5
    if (Test-Path -LiteralPath $logFile) { $log = Get-Content -LiteralPath $logFile -Raw -ErrorAction SilentlyContinue }
} while ($sw.Elapsed.TotalSeconds -lt $TimeoutSeconds -and $log -notmatch 'done exit=')
Write-Host "elapsed=$([int]$sw.Elapsed.TotalSeconds)s"
Write-Host $log

$src = Join-Path $share "hasil\$Mode"
if (Test-Path -LiteralPath $src) {
    $dest = Join-Path $OutputDirectory $Mode
    if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    foreach ($it in @(Get-ChildItem -LiteralPath $src -Force)) {
        Copy-Item -LiteralPath $it.FullName -Destination $dest -Recurse -Force
    }
    Write-Host "hasil disalin ke: $dest"
} else {
    Write-Warning "Hasil tidak ditemukan di $src"
}
if ($log -notmatch 'done exit=') { Write-Warning 'Sandbox belum selesai dalam batas waktu'; exit 2 }
if ($log -notmatch 'done exit=0(\D|$)') { exit 1 }
exit 0
