# Menjalankan uji update dalam aplikasi (GitHub Releases) di Windows Sandbox dari host.
param(
    [Parameter(Mandatory = $true)][string]$OldInstaller,
    [string]$NewVersion = '',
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
    <Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\QA\RunAppUpdateTest.ps1 -Tag appupdate -OldVersion $oldVer -NewVersion $NewVersion</Command>
  </LogonCommand>
</Configuration>
"@
$wsbPath = Join-Path $root 'run-appupdate.wsb'
Set-Content -LiteralPath $wsbPath -Value $wsb -Encoding ASCII

Write-Host "sandbox root: $root"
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
