# Menjalankan uji UI wizard restore installer (fresh install, pilih backup .db
# terenkripsi + backup.key lintas komputer, kunci salah ditolak) di Windows Sandbox.
param(
    [Parameter(Mandatory = $true)][string]$Installer,
    [Parameter(Mandatory = $true)][string]$FixtureDirectory,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'hasil\installer-restore'),
    [int]$TimeoutSeconds = 540
)
$ErrorActionPreference = 'Stop'
$Installer = (Resolve-Path -LiteralPath $Installer).Path
$FixtureDirectory = (Resolve-Path -LiteralPath $FixtureDirectory).Path
if (-not (Test-Path -LiteralPath (Join-Path $FixtureDirectory 'fixtures.json') -PathType Leaf)) {
    throw "Folder fixture tidak memuat fixtures.json: $FixtureDirectory"
}
if (-not (Test-Path -LiteralPath (Join-Path $FixtureDirectory 'backup.key') -PathType Leaf)) {
    throw "Folder fixture tidak memuat backup.key: $FixtureDirectory"
}
$root = Join-Path $env:TEMP ("heepos-installer-restore-ui-{0}" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
$share = Join-Path $root 'share'
New-Item -ItemType Directory -Force -Path $share | Out-Null
foreach ($name in @('UiTestLib.ps1', 'UiInstallerRestoreTest.ps1', 'RunInstallerRestoreUiTest.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $share $name) -Force
}
Copy-Item -LiteralPath $Installer -Destination (Join-Path $share 'HeePOS-Setup-candidate.exe') -Force
Copy-Item -LiteralPath $FixtureDirectory -Destination (Join-Path $share 'fixtures') -Recurse -Force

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
    <Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\QA\RunInstallerRestoreUiTest.ps1 -Tag installer-restore -Installer C:\QA\HeePOS-Setup-candidate.exe -Fixtures C:\QA\fixtures</Command>
  </LogonCommand>
</Configuration>
"@
$wsbPath = Join-Path $root 'run-installer-restore.wsb'
Set-Content -LiteralPath $wsbPath -Value $wsb -Encoding ASCII

Write-Host "sandbox root: $root"
Start-Process -FilePath "$env:SystemRoot\System32\WindowsSandbox.exe" -ArgumentList ('"' + $wsbPath + '"')
$logFile = Join-Path $share 'guest-installer-restore-log.txt'
$sw = [Diagnostics.Stopwatch]::StartNew()
$log = ''
do {
    Start-Sleep -Seconds 5
    if (Test-Path -LiteralPath $logFile) { $log = Get-Content -LiteralPath $logFile -Raw -ErrorAction SilentlyContinue }
} while ($sw.Elapsed.TotalSeconds -lt $TimeoutSeconds -and $log -notmatch 'done exit=')
Write-Host "elapsed=$([int]$sw.Elapsed.TotalSeconds)s"
Write-Host $log

$src = Join-Path $share 'hasil\installer-restore'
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
