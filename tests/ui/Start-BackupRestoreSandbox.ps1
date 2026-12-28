# Menjalankan uji UI backup/salin tujuan/restore di Windows Sandbox dari host.
param(
    [Parameter(Mandatory = $true)][string]$Installer,
    [string]$FixtureDirectory = '',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'hasil\backup-restore'),
    [int]$TimeoutSeconds = 540
)
$ErrorActionPreference = 'Stop'
$Installer = (Resolve-Path -LiteralPath $Installer).Path
if ($FixtureDirectory) {
    $FixtureDirectory = (Resolve-Path -LiteralPath $FixtureDirectory).Path
    if (-not (Test-Path -LiteralPath (Join-Path $FixtureDirectory 'valid-v11.db') -PathType Leaf)) {
        throw "Fixture legacy valid-v11.db tidak ditemukan di: $FixtureDirectory"
    }
}
$root = Join-Path $env:TEMP ("heepos-backup-restore-sandbox-{0}" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
$share = Join-Path $root 'share'
New-Item -ItemType Directory -Force -Path $share | Out-Null
foreach ($name in @('UiTestLib.ps1', 'UiBackupRestoreTest.ps1', 'RunBackupRestoreTest.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $share $name) -Force
}
Copy-Item -LiteralPath $Installer -Destination (Join-Path $share 'HeePOS-Setup-candidate.exe') -Force
if ($FixtureDirectory) {
    Copy-Item -LiteralPath (Join-Path $FixtureDirectory 'valid-v11.db') -Destination (Join-Path $share 'legacy-v11.db') -Force
}

$shareXml = [System.Security.SecurityElement]::Escape($share)
$legacyArg = if ($FixtureDirectory) { 'C:\QA\legacy-v11.db' } else { '' }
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
    <Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\QA\RunBackupRestoreTest.ps1 -Tag backup-restore -Installer C:\QA\HeePOS-Setup-candidate.exe -LegacyFixture "$legacyArg"</Command>
  </LogonCommand>
</Configuration>
"@
$wsbPath = Join-Path $root 'run-backup-restore.wsb'
Set-Content -LiteralPath $wsbPath -Value $wsb -Encoding ASCII

Write-Host "sandbox root: $root"
Start-Process -FilePath "$env:SystemRoot\System32\WindowsSandbox.exe" -ArgumentList ('"' + $wsbPath + '"')
$logFile = Join-Path $share 'guest-backup-restore-log.txt'
$sw = [Diagnostics.Stopwatch]::StartNew()
$log = ''
do {
    Start-Sleep -Seconds 5
    if (Test-Path -LiteralPath $logFile) { $log = Get-Content -LiteralPath $logFile -Raw -ErrorAction SilentlyContinue }
} while ($sw.Elapsed.TotalSeconds -lt $TimeoutSeconds -and $log -notmatch 'done exit=')
Write-Host "elapsed=$([int]$sw.Elapsed.TotalSeconds)s"
Write-Host $log

$src = Join-Path $share 'hasil\backup-restore'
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
