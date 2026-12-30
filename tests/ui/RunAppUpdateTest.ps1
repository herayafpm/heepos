# Dijalankan elevated oleh LogonCommand Windows Sandbox untuk uji update dalam aplikasi
# (Pengaturan -> Tentang -> Periksa Pembaruan -> Pasang Pembaruan) dari GitHub Releases.
param(
    [string]$Tag = 'appupdate',
    [string]$OldVersion = '1.12.0',
    [string]$NewVersion = '',
    [ValidateSet('GitHub', 'Folder')][string]$SourceMode = 'GitHub',
    [string]$UpdateFolder = ''
)
$ErrorActionPreference = 'Continue'
$share = 'C:\QA'
$log = Join-Path $share 'guest-app-update-log.txt'
function Log([string]$Message) {
    "$(Get-Date -Format o) $Message" | Add-Content -LiteralPath $script:log -Encoding UTF8
}
Log "begin app-update tag=$Tag mode=$SourceMode versi=$OldVersion->$NewVersion user=$(whoami)"
$exitCode = 'not-run'
$failures = ''
try {
    & net.exe user qa 'QaPass!2026' /add /y | Out-Null
    Log "net user add exit=$LASTEXITCODE"
    $pw = ConvertTo-SecureString 'QaPass!2026' -AsPlainText -Force
    $cred = New-Object System.Management.Automation.PSCredential('qa', $pw)

    New-Item -ItemType Directory -Force -Path 'C:\qa-work' | Out-Null
    foreach ($name in @('UiTestLib.ps1', 'UiAppUpdateTest.ps1', "HeePOS-Setup-$OldVersion.exe")) {
        Copy-Item -LiteralPath (Join-Path $share $name) -Destination (Join-Path 'C:\qa-work' $name) -Force
    }
    if ($SourceMode -eq 'Folder') {
        if (-not $UpdateFolder) { throw 'Mode Folder memerlukan -UpdateFolder.' }
        $sourceShare = Join-Path $share 'update-source'
        if (-not (Test-Path -LiteralPath $sourceShare -PathType Container)) { throw "Folder update-source tidak ditemukan di share: $sourceShare" }
        $destSource = 'C:\qa-work\update-source'
        New-Item -ItemType Directory -Force -Path $destSource | Out-Null
        foreach ($it in @(Get-ChildItem -LiteralPath $sourceShare -Force)) {
            Copy-Item -LiteralPath $it.FullName -Destination $destSource -Recurse -Force
        }
    }
    & icacls.exe 'C:\qa-work' /grant '*S-1-5-32-545:(OI)(CI)M' /T /Q | Out-Null
    Log "kit copied; icacls exit=$LASTEXITCODE"

    $arguments = "-NoProfile -STA -ExecutionPolicy Bypass -File C:\qa-work\UiAppUpdateTest.ps1 -OldVersion $OldVersion -SourceMode $SourceMode"
    if ($NewVersion) { $arguments += " -NewVersion $NewVersion" }
    if ($SourceMode -eq 'Folder') { $arguments += " -UpdateFolder $UpdateFolder" }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process powershell.exe -Credential $cred -LoadUserProfile -WorkingDirectory 'C:\qa-work' `
        -ArgumentList $arguments -RedirectStandardOutput 'C:\qa-work\ui-out.txt' `
        -RedirectStandardError 'C:\qa-work\ui-err.txt' -PassThru
    $finished = $p.WaitForExit(500000)
    $checksPath = 'C:\qa-work\hasil-update\ui-checks.json'
    if (Test-Path -LiteralPath $checksPath) {
        try {
            $j = Get-Content -LiteralPath $checksPath -Raw | ConvertFrom-Json
            $failures = [string]$j.failures
        }
        catch { $failures = 'unreadable' }
    }
    if ($finished) {
        try { $exitCode = $p.ExitCode } catch { $exitCode = $null }
        if ($null -eq $exitCode) { $exitCode = if ($failures -eq '0') { 0 } else { 1 } }
    }
    else {
        $exitCode = 'timeout'
        Log 'runner TIMEOUT setelah 500 detik'
    }
    Log "runner exit=$exitCode failures=$failures elapsed=$([math]::Round($sw.Elapsed.TotalSeconds))s"
}
catch {
    Log "ERROR: $($_.Exception.Message)"
}
finally {
    $hasil = Join-Path $share "hasil\$Tag"
    New-Item -ItemType Directory -Force -Path $hasil | Out-Null
    $workHasil = 'C:\qa-work\hasil-update'
    if (Test-Path -LiteralPath $workHasil) {
        $items = @(Get-ChildItem -LiteralPath $workHasil -Force)
        foreach ($it in $items) {
            Copy-Item -LiteralPath $it.FullName -Destination $hasil -Recurse -Force -ErrorAction SilentlyContinue
        }
        Log "copied hasil-update items=$($items.Count) to $hasil"
    }
    else { Log 'hasil-update TIDAK ADA di C:\qa-work' }
    foreach ($name in @('ui-out.txt', 'ui-err.txt')) {
        $src = Join-Path 'C:\qa-work' $name
        if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination $hasil -Force }
    }
    Log "done exit=$exitCode"
    Start-Sleep -Seconds 1
    Start-Process shutdown.exe -ArgumentList '/s /t 5 /f' -WindowStyle Hidden
}
