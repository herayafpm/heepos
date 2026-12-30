# Run only in a disposable Windows VM/account with no existing HeePOS installation.
# Requires Windows PowerShell 5.1 or PowerShell 7, not a .NET SDK/runtime installation.
param(
    [Parameter(Mandatory)][string]$Installer,
    [Parameter(Mandatory)][string]$FixtureDirectory,
    [string]$PreviousInstaller,
    [string]$OutputDirectory = (Join-Path $env:TEMP ('heepos-installer-qa-' + [guid]::NewGuid().ToString('N'))),
    [switch]$DisposableMachine
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# /DIR does not redirect the data path, registry or shortcuts. Refuse to start on
# an account with any existing data, including the legacy installation.
if (-not $DisposableMachine) { throw 'Jalankan hanya di VM/akun Windows uji sekali pakai dengan -DisposableMachine.' }
$localAppData = $env:LOCALAPPDATA
if ([string]::IsNullOrWhiteSpace($localAppData)) {
    $localAppData = [Environment]::GetFolderPath('LocalApplicationData')
}
if ([string]::IsNullOrWhiteSpace($localAppData)) {
    $userProfile = $env:USERPROFILE
    if ([string]::IsNullOrWhiteSpace($userProfile)) { $userProfile = [Environment]::GetFolderPath('UserProfile') }
    $localAppData = Join-Path $userProfile 'AppData\Local'
}
$data = Join-Path $localAppData 'HeePOS'
$app = Join-Path $localAppData 'Programs\HeePOS'
$startMenu = [Environment]::GetFolderPath('Programs')
if ([string]::IsNullOrWhiteSpace($startMenu)) {
    $startMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
}
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
if ([string]::IsNullOrWhiteSpace($desktop)) {
    $desktop = Join-Path $env:USERPROFILE 'Desktop'
}
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{9C4E2A6B-7D3F-4B1E-8A5C-2F6D9E1B3C47}_is1'
$protected = @($data, $app, (Join-Path $localAppData 'MinimarketPos'),
    (Join-Path $localAppData 'Programs\MinimarketPos'), (Join-Path $startMenu 'HeePOS.lnk'),
    (Join-Path $startMenu 'Uninstall HeePOS.lnk'), (Join-Path $desktop 'HeePOS.lnk'),
    (Join-Path $startMenu 'Minimarket POS'), (Join-Path $startMenu 'Minimarket POS.lnk'),
    (Join-Path $startMenu 'Uninstall Minimarket POS.lnk'), (Join-Path $desktop 'Minimarket POS.lnk'), $uninstallKey)
foreach ($path in $protected) {
    if (Test-Path -LiteralPath $path) { throw "Lingkungan tidak bersih; tidak ada perubahan dilakukan: $path" }
}
if (Get-Process HeePOS,MinimarketPos -ErrorAction SilentlyContinue) { throw 'Aplikasi POS sedang berjalan.' }
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Gunakan PowerShell biasa, bukan Run as administrator, untuk membuktikan instalasi per pengguna.'
}
$Installer = (Resolve-Path -LiteralPath $Installer).Path
$FixtureDirectory = (Resolve-Path -LiteralPath $FixtureDirectory).Path
if ($PreviousInstaller) { $PreviousInstaller = (Resolve-Path -LiteralPath $PreviousInstaller).Path }
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Folder hasil harus baru.' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$manifest = Get-Content -LiteralPath (Join-Path $FixtureDirectory 'fixtures.json') -Raw | ConvertFrom-Json
if (-not $manifest.synthetic) { throw 'Hanya fixture sintetis yang diterima.' }
foreach ($entry in $manifest.sha256.PSObject.Properties) {
    if ([IO.Path]::GetFileName($entry.Name) -cne $entry.Name) { throw 'Nama fixture tidak valid.' }
    $hash = (Get-FileHash -LiteralPath (Join-Path $FixtureDirectory $entry.Name) -Algorithm SHA256).Hash
    if ($hash -ine $entry.Value) { throw "Checksum fixture berbeda: $($entry.Name)" }
}
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$checks = [Collections.Generic.List[object]]::new()
$failures = 0
$blocked = $false

function Check([string]$Name, [bool]$Passed, [string]$Detail = '') {
    $status = if ($Passed) { 'PASS' } else { 'FAIL' }
    if (-not $Passed) { $script:failures++ }
    $script:checks.Add([pscustomobject]@{ name = $Name; status = $status; detail = $Detail })
    Write-Host "$status  $Name $Detail"
    if (-not $Passed) { throw "Kasus gagal; hentikan dan pertahankan lingkungan untuk pemeriksaan: $Name" }
}

$keyFile = Join-Path $FixtureDirectory 'backup.key'
if (-not (Test-Path -LiteralPath $keyFile)) { throw 'Fixture tanpa backup.key; buat ulang dengan --release-restore.' }

function Run-Setup([string]$Executable, [string]$Name, [string]$Restore = '', [switch]$WithoutKey,
    [string]$RestoreKey = '', [string]$RestoreKeyPassword = '') {
    $log = Join-Path $OutputDirectory "$Name.log"
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"")
    if (-not ([IO.Path]::GetFileName($Executable)).StartsWith('unins', [StringComparison]::OrdinalIgnoreCase)) {
        $arguments += @("/DIR=`"$app`"", '/TASKS=')
        if ($Restore) {
            $arguments += "/RESTOREFILE=`"$Restore`""
            if (-not $WithoutKey) {
                $keyToUse = if ($RestoreKey) { $RestoreKey } else { $keyFile }
                $arguments += "/RESTOREKEY=`"$keyToUse`""
                if ($RestoreKeyPassword) { $arguments += "/RESTOREKEYPASSWORD=`"$RestoreKeyPassword`"" }
            }
        }
    }
    $process = Start-Process -FilePath $Executable -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $null = $process.Handle
    if (-not $process.WaitForExit(120000)) {
        # Do not kill an installer in the middle of replacement. Preserve the VM.
        throw "Installer belum selesai setelah 120 detik; periksa proses di VM. Log: $log"
    }
    $process.Refresh()
    if (-not (Test-Path -LiteralPath $log)) { throw "Installer tidak menghasilkan log: $Name" }
    return $process.ExitCode
}

function Database-Hash {
    $path = Join-Path $data 'pos.db'
    if (Test-Path -LiteralPath $path) { return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
    return 'missing'
}

function Get-UninstallerExecutable {
    $candidates = @(Get-ChildItem -LiteralPath $app -Filter 'unins*.exe' -File -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending)
    if ($candidates.Count -eq 0) { return '' }
    return $candidates[0].FullName
}

try {
    # Simulasi pindah komputer: akun ini belum punya kunci, jadi backup terenkripsi harus ditolak.
    $exitCode = Run-Setup $Installer 'encrypted-without-key' (Join-Path $FixtureDirectory "valid-v$($manifest.schema).db") -WithoutKey
    Check 'Backup terenkripsi tanpa kunci ditolak' ($exitCode -ne 0 -and
        -not (Test-Path -LiteralPath (Join-Path $app 'HeePOS.exe')) -and (Database-Hash) -eq 'missing') "exit=$exitCode"

    # Rejected input must not install binaries or initialize a live database.
    foreach ($name in @('not-sqlite', 'missing-table', 'future-schema', 'foreign-key', 'double-shift-v4')) {
        $exitCode = Run-Setup $Installer "invalid-$name" (Join-Path $FixtureDirectory "$name.db")
        Check "Invalid $name ditolak sebelum instalasi" ($exitCode -ne 0 -and
            -not (Test-Path -LiteralPath (Join-Path $app 'HeePOS.exe')) -and (Database-Hash) -eq 'missing') "exit=$exitCode"
    }
    $exitCode = Run-Setup $Installer 'fresh-install'
    Check 'Instalasi baru selesai' ($exitCode -eq 0 -and (Test-Path -LiteralPath (Join-Path $app 'HeePOS.exe'))) "exit=$exitCode"
    Check 'Silent install tidak membuka aplikasi' (-not (Get-Process HeePOS -ErrorAction SilentlyContinue))
    Check 'Uninstaller dan registrasi tersedia' ([bool](Get-UninstallerExecutable) -and (Test-Path -LiteralPath $uninstallKey))
    $installedVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $app 'HeePOS.exe')).FileVersion

    # Each restore starts with a distinct old DB. Never delete the retained data.
    $lastHash = 'missing'
    foreach ($version in 2..([int]$manifest.schema)) {
        $source = Join-Path $FixtureDirectory "valid-v$version.db"
        $sourceHash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
        $existingBackups = @(Get-ChildItem -LiteralPath $data -Directory -Filter 'sebelum-restore-*' -ErrorAction SilentlyContinue | ForEach-Object FullName)
        $exitCode = Run-Setup $Installer "restore-v$version" $source
        Check "Silent restore v$version berhasil" ($exitCode -eq 0 -and (Database-Hash) -ne 'missing' -and
            (Test-Path -LiteralPath (Join-Path $data 'restore-info.txt'))) "exit=$exitCode"
        Check "Sumber v$version tidak berubah" ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -eq $sourceHash)
        if ($lastHash -ne 'missing') {
            $newBackups = @(Get-ChildItem -LiteralPath $data -Directory -Filter 'sebelum-restore-*' | Where-Object { $_.FullName -notin $existingBackups })
            Check "Database sebelum restore v$version dicadangkan" ($newBackups.Count -eq 1 -and
                (Get-FileHash -LiteralPath (Join-Path $newBackups[0].FullName 'pos.db') -Algorithm SHA256).Hash -eq $lastHash)
        }
        $lastHash = Database-Hash
    }
    $encryptedKeyFile = Join-Path $FixtureDirectory 'backup.key.terkunci'
    $encryptedKeyPassword = [string]$manifest.encryptedKeyPassword
    $latestSource = Join-Path $FixtureDirectory "valid-v$([int]$manifest.schema).db"
    Check 'Fixture kunci terenkripsi tersedia untuk restore' ((Test-Path -LiteralPath $encryptedKeyFile) -and
        -not [string]::IsNullOrWhiteSpace($encryptedKeyPassword)) $encryptedKeyFile
    $exitCode = Run-Setup $Installer 'restore-encrypted-key-wrong-password' $latestSource `
        -RestoreKey $encryptedKeyFile -RestoreKeyPassword 'Sandi-salah-uji-123'
    Check 'Silent restore kunci terenkripsi dengan kata sandi salah ditolak tanpa mengubah data' ($exitCode -ne 0 -and
        (Database-Hash) -eq $lastHash) "exit=$exitCode"
    $exitCode = Run-Setup $Installer 'restore-encrypted-key' $latestSource `
        -RestoreKey $encryptedKeyFile -RestoreKeyPassword $encryptedKeyPassword
    $encryptedRestoreHash = Database-Hash
    Check 'Silent restore dengan kunci terenkripsi + /RESTOREKEYPASSWORD berhasil' ($exitCode -eq 0 -and
        $encryptedRestoreHash -ne 'missing' -and $encryptedRestoreHash -ne $lastHash -and
        (Test-Path -LiteralPath (Join-Path $data 'restore-info.txt'))) "exit=$exitCode"
    $lastHash = $encryptedRestoreHash
    $exitCode = Run-Setup $Installer 'invalid-with-existing-data' (Join-Path $FixtureDirectory 'not-sqlite.db')
    Check 'Restore invalid mempertahankan data dan binary terpasang' ($exitCode -ne 0 -and (Database-Hash) -eq $lastHash -and
        [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $app 'HeePOS.exe')).FileVersion -eq $installedVersion)
    $exitCode = Run-Setup (Get-UninstallerExecutable) 'uninstall'
    Check 'Uninstall membersihkan binary dan registrasi' ($exitCode -eq 0 -and -not (Test-Path -LiteralPath (Join-Path $app 'HeePOS.exe')) -and -not (Test-Path -LiteralPath $uninstallKey)) "exit=$exitCode"
    Check 'Uninstall mempertahankan data/cadangan' ((Database-Hash) -eq $lastHash -and
        @(Get-ChildItem -LiteralPath $data -Directory -Filter 'sebelum-restore-*').Count -ge 3)
    if ($PreviousInstaller) {
        $exitCode = Run-Setup $PreviousInstaller 'previous-install'
        Check 'Versi asal terpasang tanpa membuka database' ($exitCode -eq 0 -and (Database-Hash) -eq $lastHash)
        $previousVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $app 'HeePOS.exe')).FileVersion
        Check 'Versi asal lebih rendah daripada kandidat' ([version]$previousVersion -lt [version]$installedVersion)
        $exitCode = Run-Setup $Installer 'upgrade'
        Check 'Upgrade binary mempertahankan database' ($exitCode -eq 0 -and (Database-Hash) -eq $lastHash -and
            [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $app 'HeePOS.exe')).FileVersion -eq $installedVersion)
        $uninstaller = Get-UninstallerExecutable
        Check 'Uninstaller tersedia setelah upgrade' ([bool]$uninstaller) $uninstaller
        $exitCode = Run-Setup $uninstaller 'uninstall-after-upgrade'
        Check 'Uninstall sesudah upgrade mempertahankan data' ($exitCode -eq 0 -and (Database-Hash) -eq $lastHash)
    }
}
catch {
    $blocked = $failures -eq 0
    $checks.Add([pscustomobject]@{ name = 'Runner'; status = $(if ($blocked) { 'BLOCKED' } else { 'FAIL' }); detail = $_.Exception.Message })
    Write-Host $_.Exception.Message
}
finally {
    $report = [ordered]@{
        executedAtUtc = [DateTime]::UtcNow.ToString('o'); os = [Environment]::OSVersion.ToString()
        installer = $Installer; sha256 = (Get-FileHash -LiteralPath $Installer -Algorithm SHA256).Hash
        previousInstaller = $PreviousInstaller; dotnetOnPath = [bool](Get-Command dotnet -ErrorAction SilentlyContinue)
        checks = @($checks.ToArray()); failures = $failures; blocked = $blocked
        limitations = @('No application UI/scanner/printer/QRIS tests', 'Binary upgrade only; application migration and updater require separate tests',
            'No physical power loss, full disk or disconnected drive tests', 'Fixtures are synthetic historical schemas')
    }
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'installer-results.json') -Encoding UTF8
    Write-Host "Hasil dan log: $OutputDirectory"
}
if ($blocked) { exit 3 }
if ($failures) { exit 1 }
exit 0
