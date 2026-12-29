# Dijalankan elevated oleh LogonCommand Windows Sandbox.
# Membuat user lokal standar "qa", menyalin kit uji ke C:\qa-work, menjalankan
# UiUpgradeTest.ps1 sebagai "qa" (bukan admin), menyalin hasil ke folder
# share (C:\QA\hasil\<Tag>), lalu mematikan Sandbox dari dalam.
param(
    [ValidateSet('Advanced', 'OpenApp', 'Clean')]
    [string]$Mode = 'Advanced',
    [string]$Tag = '',
    [string]$OldVersion = '1.15.0',
    [string]$NewVersion = '1.16.0'
)
if (-not $Tag) { $Tag = $Mode }
$ErrorActionPreference = 'Continue'
$share = 'C:\QA'
$log = Join-Path $share 'guest-ui-log.txt'
function Log([string]$Message) {
    "$(Get-Date -Format o) $Message" | Add-Content -LiteralPath $script:log -Encoding UTF8
}
Log "begin mode=$Mode tag=$Tag versi=$OldVersion->$NewVersion user=$(whoami)"
$exitCode = 'not-run'
$failures = ''
try {
    & net.exe user qa 'QaPass!2026' /add /y | Out-Null
    Log "net user add exit=$LASTEXITCODE"
    $pw = ConvertTo-SecureString 'QaPass!2026' -AsPlainText -Force
    $cred = New-Object System.Management.Automation.PSCredential('qa', $pw)

    New-Item -ItemType Directory -Force -Path 'C:\qa-work' | Out-Null
    foreach ($name in @('UiTestLib.ps1', 'UiUpgradeTest.ps1', "HeePOS-Setup-$OldVersion.exe", "HeePOS-Setup-$NewVersion.exe")) {
        Copy-Item -LiteralPath (Join-Path $share $name) -Destination (Join-Path 'C:\qa-work' $name) -Force
    }
    & icacls.exe 'C:\qa-work' /grant '*S-1-5-32-545:(OI)(CI)M' /T /Q | Out-Null
    Log "kit copied; icacls exit=$LASTEXITCODE"

    $sw = [Diagnostics.Stopwatch]::StartNew()
    # Tanpa -WindowStyle Hidden: aplikasi WPF dan wizard butuh desktop interaktif.
    $p = Start-Process powershell.exe -Credential $cred -LoadUserProfile -WorkingDirectory 'C:\qa-work' `
        -ArgumentList "-NoProfile -STA -ExecutionPolicy Bypass -File C:\qa-work\UiUpgradeTest.ps1 -Mode $Mode -OldVersion $OldVersion -NewVersion $NewVersion" `
        -RedirectStandardOutput 'C:\qa-work\ui-out.txt' -RedirectStandardError 'C:\qa-work\ui-err.txt' -PassThru
    $finished = $p.WaitForExit(560000)
    $checksPath = 'C:\qa-work\hasil-ui\ui-checks.json'
    if (Test-Path -LiteralPath $checksPath) {
        try { $j = Get-Content -LiteralPath $checksPath -Raw | ConvertFrom-Json; $failures = $j.failures } catch { $failures = 'unreadable' }
    }
    if ($finished) {
        try { $exitCode = $p.ExitCode } catch { $exitCode = $null }
        if ($null -eq $exitCode) { $exitCode = if ($failures -eq 0) { 0 } else { 1 } }
    } else {
        $exitCode = 'timeout'
        Log 'runner TIMEOUT setelah 560 detik'
    }
    Log "runner exit=$exitCode failures=$failures elapsed=$([math]::Round($sw.Elapsed.TotalSeconds))s"
}
catch {
    Log "ERROR: $($_.Exception.Message)"
}
finally {
    $hasil = Join-Path $share "hasil\$Tag"
    New-Item -ItemType Directory -Force -Path $hasil | Out-Null
    $workHasil = 'C:\qa-work\hasil-ui'
    if (Test-Path -LiteralPath $workHasil) {
        $items = @(Get-ChildItem -LiteralPath $workHasil -Force)
        foreach ($it in $items) { Copy-Item -LiteralPath $it.FullName -Destination $hasil -Recurse -Force -ErrorAction SilentlyContinue }
        Log "copied hasil-ui items=$($items.Count) to $hasil"
    } else { Log 'hasil-ui TIDAK ADA di C:\qa-work' }
    foreach ($name in @('ui-out.txt', 'ui-err.txt')) {
        $src = Join-Path 'C:\qa-work' $name
        if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination $hasil -Force }
    }
    Log "done exit=$exitCode"
    Start-Sleep -Seconds 1
    Start-Process shutdown.exe -ArgumentList '/s /t 5 /f' -WindowStyle Hidden
}
