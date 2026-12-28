# Menjalankan tests/InstallerTest.ps1 sebagai user lokal standar pada VM/runner sekali pakai.
# Membutuhkan hak administrator untuk membuat user sementara, lalu menghapus user dan folder
# kerja setelah selesai. Hanya untuk CI/VM disposable; jangan dijalankan di PC kerja.
param(
    [Parameter(Mandatory = $true)][string]$Installer,
    [Parameter(Mandatory = $true)][string]$FixtureDirectory,
    [string]$PreviousInstaller = '',
    [Parameter(Mandatory = $true)][string]$OutputDirectory,
    [switch]$DisposableHost,
    [int]$TimeoutSeconds = 900
)
$ErrorActionPreference = 'Stop'
if (-not $DisposableHost) { throw 'Gunakan -DisposableHost hanya pada runner/VM sekali pakai.' }
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Script ini memerlukan hak administrator untuk membuat user lokal sementara.'
}
$Installer = (Resolve-Path -LiteralPath $Installer).Path
$FixtureDirectory = (Resolve-Path -LiteralPath $FixtureDirectory).Path
if ($PreviousInstaller) { $PreviousInstaller = (Resolve-Path -LiteralPath $PreviousInstaller).Path }
if (-not (Test-Path -LiteralPath (Join-Path $FixtureDirectory 'fixtures.json'))) { throw "fixtures.json tidak ditemukan: $FixtureDirectory" }
if (-not (Test-Path -LiteralPath (Join-Path $FixtureDirectory 'backup.key'))) { throw "backup.key tidak ditemukan: $FixtureDirectory" }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { Remove-Item -LiteralPath $OutputDirectory -Recurse -Force }
$scriptDir = $PSScriptRoot
$installerTest = Join-Path (Split-Path $scriptDir -Parent) 'InstallerTest.ps1'
if (-not (Test-Path -LiteralPath $installerTest)) { throw "InstallerTest.ps1 tidak ditemukan: $installerTest" }

$id = [Guid]::NewGuid().ToString('N').Substring(0, 10)
$user = 'hpqa' + $id.Substring(0, 6)
$password = 'Qa' + $id.Substring(0, 8) + 'aA1!'
$work = Join-Path $env:SystemDrive ("qa-heepos-" + $id)
$resultsLocal = Join-Path $work 'installer-results'
$stdout = Join-Path $work 'qa-out.txt'
$stderr = Join-Path $work 'qa-err.txt'
$userCreated = $false
$exitCode = 1
try {
    & net.exe user $user $password /add /y | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Gagal membuat user QA sementara (exit $LASTEXITCODE)." }
    $userCreated = $true
    Write-Host "User QA sementara dibuat: $user"

    New-Item -ItemType Directory -Force -Path $work | Out-Null
    Copy-Item -LiteralPath $installerTest -Destination (Join-Path $work 'InstallerTest.ps1') -Force
    Copy-Item -LiteralPath $Installer -Destination (Join-Path $work 'HeePOS-Setup-candidate.exe') -Force
    Copy-Item -LiteralPath $FixtureDirectory -Destination (Join-Path $work 'fixtures') -Recurse -Force
    $hasPrevious = [bool]$PreviousInstaller
    if ($hasPrevious) {
        Copy-Item -LiteralPath $PreviousInstaller -Destination (Join-Path $work 'HeePOS-Setup-previous.exe') -Force
    }
    $bootstrap = @'
param(
    [string]$Installer,
    [string]$FixtureDirectory,
    [string]$OutputDirectory,
    [string]$PreviousInstaller = ''
)
$ErrorActionPreference = 'Stop'
$identityName = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$shortUser = $identityName.Split('\')[-1]
$profileCandidate = Join-Path $env:SystemDrive ("Users\" + $shortUser)
$profile = $null
foreach ($candidate in @($profileCandidate, [Environment]::GetFolderPath('UserProfile'))) {
    if ([string]::IsNullOrWhiteSpace($candidate)) { continue }
    if (Test-Path -LiteralPath (Join-Path $candidate 'AppData\Local')) { $profile = $candidate; break }
}
if ([string]::IsNullOrWhiteSpace($profile)) { $profile = $profileCandidate }
$env:USERPROFILE = $profile
$env:LOCALAPPDATA = Join-Path $profile 'AppData\Local'
$env:APPDATA = Join-Path $profile 'AppData\Roaming'
$env:PSModulePath = (@(
    (Join-Path $PSHOME 'Modules'),
    (Join-Path $env:ProgramFiles 'WindowsPowerShell\Modules')
) | Where-Object { $_ -and (Test-Path -LiteralPath $_) }) -join ';'
$temp = Join-Path $env:LOCALAPPDATA 'Temp'
New-Item -ItemType Directory -Force -Path $temp | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs') | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $profile 'Desktop') | Out-Null
$env:TEMP = $temp
$env:TMP = $temp
$testScript = Join-Path $PSScriptRoot 'InstallerTest.ps1'
if ($PreviousInstaller) {
    & $testScript -Installer $Installer -FixtureDirectory $FixtureDirectory `
        -OutputDirectory $OutputDirectory -PreviousInstaller $PreviousInstaller -DisposableMachine
}
else {
    & $testScript -Installer $Installer -FixtureDirectory $FixtureDirectory `
        -OutputDirectory $OutputDirectory -DisposableMachine
}
exit 0
'@
    Set-Content -LiteralPath (Join-Path $work 'run-installer-qa.ps1') -Value $bootstrap -Encoding UTF8
    & icacls.exe $work /grant '*S-1-5-32-545:(OI)(CI)M' /T /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Gagal memberi izin folder kerja (exit $LASTEXITCODE)." }

    $secure = ConvertTo-SecureString $password -AsPlainText -Force
    $cred = New-Object System.Management.Automation.PSCredential($user, $secure)
    $arguments = '-NoProfile -STA -ExecutionPolicy Bypass -File "' + (Join-Path $work 'run-installer-qa.ps1') + '" ' +
        '-Installer "' + (Join-Path $work 'HeePOS-Setup-candidate.exe') + '" ' +
        '-FixtureDirectory "' + (Join-Path $work 'fixtures') + '" ' +
        '-OutputDirectory "' + $resultsLocal + '"'
    if ($hasPrevious) { $arguments += ' -PreviousInstaller "' + (Join-Path $work 'HeePOS-Setup-previous.exe') + '"' }

    $p = Start-Process -FilePath 'powershell.exe' -Credential $cred -LoadUserProfile -WorkingDirectory $work `
        -ArgumentList $arguments -RedirectStandardOutput $stdout -RedirectStandardError $stderr -PassThru
    if (-not $p.WaitForExit($TimeoutSeconds * 1000)) {
        try { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } catch { }
        throw "InstallerTest belum selesai setelah $TimeoutSeconds detik."
    }
    $p.Refresh()
    $exitCode = $p.ExitCode
    Write-Host "InstallerTest exit=$exitCode"
    foreach ($file in @($stdout, $stderr)) {
        if (Test-Path -LiteralPath $file) {
            $text = Get-Content -LiteralPath $file -Raw -ErrorAction SilentlyContinue
            if (-not [string]::IsNullOrWhiteSpace($text)) {
                Write-Host ("--- " + (Split-Path $file -Leaf) + " ---")
                Write-Host $text
            }
        }
    }

    $hasResults = Test-Path -LiteralPath $resultsLocal
    New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
    if ($hasResults) {
        foreach ($item in @(Get-ChildItem -LiteralPath $resultsLocal -Force)) {
            Copy-Item -LiteralPath $item.FullName -Destination $OutputDirectory -Recurse -Force
        }
    }
    foreach ($file in @($stdout, $stderr)) {
        if (Test-Path -LiteralPath $file) { Copy-Item -LiteralPath $file -Destination $OutputDirectory -Force }
    }
    if (-not $hasResults) {
        Write-Warning "Folder hasil tidak dibuat: $resultsLocal"
        if ($exitCode -eq 0) { $exitCode = 1 }
        exit $exitCode
    }
    $resultPath = Join-Path $OutputDirectory 'installer-results.json'
    if (Test-Path -LiteralPath $resultPath) {
        $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
        Write-Host ("Installer QA checks={0} failures={1} blocked={2}" -f $result.checks.Count, $result.failures, $result.blocked)
        if ($result.failures -ne 0 -or $result.blocked) { if ($exitCode -eq 0) { $exitCode = 1 } }
    }
    if ($exitCode -ne 0) { exit $exitCode }
}
finally {
    if ($userCreated) {
        & net.exe user $user /delete /y | Out-Null
        Write-Host "User QA sementara dihapus: $user (exit $LASTEXITCODE)"
    }
    try { if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction Stop } }
    catch { Write-Warning "Folder kerja gagal dihapus: $work ($($_.Exception.Message))" }
}
exit 0
