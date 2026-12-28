# Dijalankan elevated oleh LogonCommand Windows Sandbox untuk uji UI LAN.
param(
    [string]$Tag = 'lan-sync',
    [string]$Installer = 'C:\QA\HeePOS-Setup-candidate.exe'
)
$ErrorActionPreference = 'Continue'
$share = 'C:\QA'
$log = Join-Path $share 'guest-lan-sync-log.txt'
function Log([string]$Message) {
    "$(Get-Date -Format o) $Message" | Add-Content -LiteralPath $script:log -Encoding UTF8
}
Log "begin lan-sync tag=$Tag user=$(whoami)"
$exitCode = 'not-run'
$failures = ''
try {
    & net.exe user qa 'QaPass!2026' /add /y | Out-Null
    Log "net user add exit=$LASTEXITCODE"
    $pw = ConvertTo-SecureString 'QaPass!2026' -AsPlainText -Force
    $cred = New-Object System.Management.Automation.PSCredential('qa', $pw)

    New-Item -ItemType Directory -Force -Path 'C:\qa-work' | Out-Null
    foreach ($name in @('UiTestLib.ps1', 'UiLanSyncTest.ps1')) {
        Copy-Item -LiteralPath (Join-Path $share $name) -Destination (Join-Path 'C:\qa-work' $name) -Force
    }
    Copy-Item -LiteralPath (Join-Path $share 'HeePOS-Setup-candidate.exe') -Destination 'C:\qa-work\HeePOS-Setup-candidate.exe' -Force
    & icacls.exe 'C:\qa-work' /grant '*S-1-5-32-545:(OI)(CI)M' /T /Q | Out-Null
    Log "kit copied; icacls exit=$LASTEXITCODE"
    $appPath = 'C:\Users\qa\AppData\Local\Programs\HeePOS\HeePOS.exe'
    & netsh.exe advfirewall firewall delete rule name="HeePOS QA Sandbox" | Out-Null
    & netsh.exe advfirewall firewall add rule name="HeePOS QA Sandbox" dir=in action=allow program="$appPath" enable=yes profile=any | Out-Null
    Log "firewall rule exit=$LASTEXITCODE program=$appPath"

    $arguments = '-NoProfile -STA -ExecutionPolicy Bypass -File C:\qa-work\UiLanSyncTest.ps1 ' +
        '-Installer C:\qa-work\HeePOS-Setup-candidate.exe'
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process powershell.exe -Credential $cred -LoadUserProfile -WorkingDirectory 'C:\qa-work' `
        -ArgumentList $arguments -RedirectStandardOutput 'C:\qa-work\ui-out.txt' `
        -RedirectStandardError 'C:\qa-work\ui-err.txt' -PassThru
    $finished = $p.WaitForExit(450000)
    $checksPath = 'C:\qa-work\hasil-lan-sync\ui-checks.json'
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
        Log 'runner TIMEOUT setelah 450 detik'
    }
    Log "runner exit=$exitCode failures=$failures elapsed=$([math]::Round($sw.Elapsed.TotalSeconds))s"
}
catch {
    Log "ERROR: $($_.Exception.Message)"
}
finally {
    $hasil = Join-Path $share "hasil\$Tag"
    New-Item -ItemType Directory -Force -Path $hasil | Out-Null
    $workHasil = 'C:\qa-work\hasil-lan-sync'
    if (Test-Path -LiteralPath $workHasil) {
        $items = @(Get-ChildItem -LiteralPath $workHasil -Force)
        foreach ($it in $items) {
            Copy-Item -LiteralPath $it.FullName -Destination $hasil -Recurse -Force -ErrorAction SilentlyContinue
        }
        Log "copied hasil-lan-sync items=$($items.Count) to $hasil"
    }
    else { Log 'hasil-lan-sync TIDAK ADA di C:\qa-work' }
    foreach ($name in @('ui-out.txt', 'ui-err.txt')) {
        $src = Join-Path 'C:\qa-work' $name
        if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination $hasil -Force }
    }
    foreach ($dataName in @('host-data', 'terminal-data')) {
        $logDir = Join-Path (Join-Path 'C:\qa-work' $dataName) 'Logs'
        if (Test-Path -LiteralPath $logDir) {
            $target = Join-Path $hasil ("logs-" + $dataName)
            New-Item -ItemType Directory -Force -Path $target | Out-Null
            foreach ($f in @(Get-ChildItem -LiteralPath $logDir -File -ErrorAction SilentlyContinue)) {
                Copy-Item -LiteralPath $f.FullName -Destination $target -Force -ErrorAction SilentlyContinue
            }
            Log "logs $dataName copied"
        }
    }
    # Hentikan aplikasi agar file log/DB tidak terkunci saat shutdown.
    Get-Process -Name HeePOS -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Log "done exit=$exitCode"
    Start-Sleep -Seconds 1
    Start-Process shutdown.exe -ArgumentList '/s /t 5 /f' -WindowStyle Hidden
}
