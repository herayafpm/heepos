# Dijalankan elevated oleh LogonCommand Windows Sandbox.
# Membuat user lokal standar "qa", menyalin kit InstallerTest ke C:\qa-work, lalu
# menjalankan InstallerTest.ps1 sebagai "qa" (bukan admin). Hasil disalin ke
# folder share (C:\QA\hasil\<Tag>) lalu Sandbox dimatikan dari dalam.
param(
    [string]$Tag = 'installer'
)
$ErrorActionPreference = 'Continue'
$share = 'C:\QA'
$log = Join-Path $share 'guest-installer-log.txt'
function Log([string]$Message) {
    "$(Get-Date -Format o) $Message" | Add-Content -LiteralPath $script:log -Encoding UTF8
}
Log "begin installer-qa tag=$Tag user=$(whoami)"
$exitCode = 'not-run'
$failures = ''
try {
    & net.exe user qa 'QaPass!2026' /add /y | Out-Null
    Log "net user add exit=$LASTEXITCODE"
    $pw = ConvertTo-SecureString 'QaPass!2026' -AsPlainText -Force
    $cred = New-Object System.Management.Automation.PSCredential('qa', $pw)

    New-Item -ItemType Directory -Force -Path 'C:\qa-work' | Out-Null
    Copy-Item -LiteralPath (Join-Path $share 'InstallerTest.ps1') -Destination 'C:\qa-work\InstallerTest.ps1' -Force
    Copy-Item -LiteralPath (Join-Path $share 'HeePOS-Setup-candidate.exe') -Destination 'C:\qa-work\HeePOS-Setup-candidate.exe' -Force
    Copy-Item -LiteralPath (Join-Path $share 'fixtures') -Destination 'C:\qa-work\fixtures' -Recurse -Force
    $hasPrevious = Test-Path -LiteralPath (Join-Path $share 'HeePOS-Setup-previous.exe')
    if ($hasPrevious) {
        Copy-Item -LiteralPath (Join-Path $share 'HeePOS-Setup-previous.exe') -Destination 'C:\qa-work\HeePOS-Setup-previous.exe' -Force
    }
    & icacls.exe 'C:\qa-work' /grant '*S-1-5-32-545:(OI)(CI)M' /T /Q | Out-Null
    Log "kit copied; icacls exit=$LASTEXITCODE previous=$hasPrevious"

    $arguments = '-NoProfile -STA -ExecutionPolicy Bypass -File C:\qa-work\InstallerTest.ps1 ' +
        '-Installer C:\qa-work\HeePOS-Setup-candidate.exe -FixtureDirectory C:\qa-work\fixtures ' +
        '-OutputDirectory C:\qa-work\installer-results -DisposableMachine'
    if ($hasPrevious) { $arguments += ' -PreviousInstaller C:\qa-work\HeePOS-Setup-previous.exe' }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process powershell.exe -Credential $cred -LoadUserProfile -WorkingDirectory 'C:\qa-work' `
        -ArgumentList $arguments -RedirectStandardOutput 'C:\qa-work\qa-out.txt' `
        -RedirectStandardError 'C:\qa-work\qa-err.txt' -PassThru
    $finished = $p.WaitForExit(520000)
    $resultPath = 'C:\qa-work\installer-results\installer-results.json'
    if (Test-Path -LiteralPath $resultPath) {
        try {
            $j = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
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
        Log 'runner TIMEOUT setelah 520 detik'
    }
    Log "runner exit=$exitCode failures=$failures elapsed=$([math]::Round($sw.Elapsed.TotalSeconds))s"
}
catch {
    Log "ERROR: $($_.Exception.Message)"
}
finally {
    $hasil = Join-Path $share "hasil\$Tag"
    New-Item -ItemType Directory -Force -Path $hasil | Out-Null
    $workHasil = 'C:\qa-work\installer-results'
    if (Test-Path -LiteralPath $workHasil) {
        $items = @(Get-ChildItem -LiteralPath $workHasil -Force)
        foreach ($it in $items) {
            Copy-Item -LiteralPath $it.FullName -Destination $hasil -Recurse -Force -ErrorAction SilentlyContinue
        }
        Log "copied installer-results items=$($items.Count) to $hasil"
    }
    else { Log 'installer-results TIDAK ADA di C:\qa-work' }
    foreach ($name in @('qa-out.txt', 'qa-err.txt')) {
        $src = Join-Path 'C:\qa-work' $name
        if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination $hasil -Force }
    }
    Log "done exit=$exitCode"
    Start-Sleep -Seconds 1
    Start-Process shutdown.exe -ArgumentList '/s /t 5 /f' -WindowStyle Hidden
}
