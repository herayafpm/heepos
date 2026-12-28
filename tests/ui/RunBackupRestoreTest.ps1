# Dijalankan elevated oleh LogonCommand Windows Sandbox untuk uji UI backup,
# salin otomatis ke tujuan tambahan, dan restore database lewat Pengaturan -> Backup.
param(
    [string]$Tag = 'backup-restore',
    [string]$Installer = 'C:\QA\HeePOS-Setup-candidate.exe',
    [string]$LegacyFixture = ''
)
$ErrorActionPreference = 'Continue'
$share = 'C:\QA'
$log = Join-Path $share 'guest-backup-restore-log.txt'
function Log([string]$Message) {
    "$(Get-Date -Format o) $Message" | Add-Content -LiteralPath $script:log -Encoding UTF8
}
Log "begin backup-restore tag=$Tag user=$(whoami)"
$exitCode = 'not-run'
$failures = ''
try {
    & net.exe user qa 'QaPass!2026' /add /y | Out-Null
    Log "net user add exit=$LASTEXITCODE"
    $pw = ConvertTo-SecureString 'QaPass!2026' -AsPlainText -Force
    $cred = New-Object System.Management.Automation.PSCredential('qa', $pw)

    New-Item -ItemType Directory -Force -Path 'C:\qa-work\backup','C:\qa-work\tujuan' | Out-Null
    foreach ($name in @('UiTestLib.ps1', 'UiBackupRestoreTest.ps1')) {
        Copy-Item -LiteralPath (Join-Path $share $name) -Destination (Join-Path 'C:\qa-work' $name) -Force
    }
    Copy-Item -LiteralPath (Join-Path $share 'HeePOS-Setup-candidate.exe') -Destination 'C:\qa-work\HeePOS-Setup-candidate.exe' -Force
    $legacyArg = ''
    if ($LegacyFixture -and (Test-Path -LiteralPath $LegacyFixture)) {
        Copy-Item -LiteralPath $LegacyFixture -Destination 'C:\qa-work\legacy-v11.db' -Force
        $legacyArg = ' -LegacyBackupFile C:\qa-work\legacy-v11.db'
    }
    & icacls.exe 'C:\qa-work' /grant '*S-1-5-32-545:(OI)(CI)M' /T /Q | Out-Null
    Log "kit copied; icacls exit=$LASTEXITCODE"

    $arguments = '-NoProfile -STA -ExecutionPolicy Bypass -File C:\qa-work\UiBackupRestoreTest.ps1 ' +
        '-Installer C:\qa-work\HeePOS-Setup-candidate.exe -BackupFolder C:\qa-work\backup -DestinationFolder C:\qa-work\tujuan' + $legacyArg
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process powershell.exe -Credential $cred -LoadUserProfile -WorkingDirectory 'C:\qa-work' `
        -ArgumentList $arguments -RedirectStandardOutput 'C:\qa-work\ui-out.txt' `
        -RedirectStandardError 'C:\qa-work\ui-err.txt' -PassThru
    $finished = $p.WaitForExit(480000)
    $checksPath = 'C:\qa-work\hasil-backup-restore\ui-checks.json'
    if (Test-Path -LiteralPath $checksPath) {
        try {
            $j = Get-Content -LiteralPath $checksPath -Raw | ConvertFrom-Json
            $failures = [string]$j.failures
            if ($j.fatal) { $failures = 'fatal' }
        }
        catch { $failures = 'unreadable' }
    }
    if ($finished) {
        try { $exitCode = $p.ExitCode } catch { $exitCode = $null }
        if ($null -eq $exitCode) { $exitCode = if ($failures -eq '0') { 0 } else { 1 } }
    }
    else {
        $exitCode = 'timeout'
        Log 'runner TIMEOUT setelah 480 detik'
    }
    Log "runner exit=$exitCode failures=$failures elapsed=$([math]::Round($sw.Elapsed.TotalSeconds))s"
}
catch {
    Log "ERROR: $($_.Exception.Message)"
}
finally {
    $hasil = Join-Path $share "hasil\$Tag"
    New-Item -ItemType Directory -Force -Path $hasil | Out-Null
    $workHasil = 'C:\qa-work\hasil-backup-restore'
    if (Test-Path -LiteralPath $workHasil) {
        $items = @(Get-ChildItem -LiteralPath $workHasil -Force)
        foreach ($it in $items) {
            Copy-Item -LiteralPath $it.FullName -Destination $hasil -Recurse -Force -ErrorAction SilentlyContinue
        }
        Log "copied hasil-backup-restore items=$($items.Count) to $hasil"
    }
    else { Log 'hasil-backup-restore TIDAK ADA di C:\qa-work' }
    foreach ($srcDir in @('C:\qa-work\backup', 'C:\qa-work\tujuan', 'C:\qa-work\kunci')) {
        if (Test-Path -LiteralPath $srcDir) {
            $target = Join-Path $hasil (Split-Path $srcDir -Leaf)
            New-Item -ItemType Directory -Force -Path $target | Out-Null
            foreach ($it in @(Get-ChildItem -LiteralPath $srcDir -Force)) {
                Copy-Item -LiteralPath $it.FullName -Destination $target -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }
    foreach ($name in @('ui-out.txt', 'ui-err.txt')) {
        $src = Join-Path 'C:\qa-work' $name
        if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination $hasil -Force }
    }
    Log "done exit=$exitCode"
    Start-Sleep -Seconds 1
    Start-Process shutdown.exe -ArgumentList '/s /t 5 /f' -WindowStyle Hidden
}
