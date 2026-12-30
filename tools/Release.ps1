# Otomasi rilis HeePOS: preflight, bump versi, verifikasi lokal, build installer,
# QA Windows Sandbox, PR + merge, tag, GitHub Release, dan verifikasi aset.
# Jalankan dari working tree bersih di branch main. Gunakan -DryRun untuk preflight saja.
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$ReleaseDate = '',
    [string]$UpdateNotes = '',
    [string]$Repository = 'herayafpm/heepos',
    [switch]$RequireSigned,
    [switch]$SkipSandboxQa,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$pwsh = (Get-Command pwsh -ErrorAction Stop).Source
$gitExe = $null
$ghExe = $null

function Step([string]$Message) { Write-Host "`n== $Message" -ForegroundColor Cyan }
function Fail([string]$Message) { throw $Message }
function Quote-Ps([string]$Text) { return "'" + $Text.Replace("'", "''") + "'" }
function Run-External([string]$Label, [string]$File, [string[]]$Arguments) {
    $executable = $File
    if (-not [IO.Path]::IsPathRooted($File) -and -not (Test-Path -LiteralPath $File -PathType Leaf)) {
        $command = Get-Command $File -CommandType Application -ErrorAction Stop | Select-Object -First 1
        $executable = $command.Source
    }
    Write-Host "> $executable $($Arguments -join ' ')"
    & $executable @Arguments
    if ($LASTEXITCODE -ne 0) { Fail "$Label gagal (exit $LASTEXITCODE)." }
}
function Git([string]$Label, [string[]]$Arguments) {
    Run-External "git $Label" $gitExe (@('-C', $root) + $Arguments)
}
function Git-Out([string]$Label, [string[]]$Arguments) {
    $output = & $gitExe -C $root @Arguments 2>$null
    if ($LASTEXITCODE -ne 0) { Fail "git $Label gagal (exit $LASTEXITCODE)." }
    return (($output | ForEach-Object { [string]$_ }) -join "`n").Trim()
}
function Run-Pwsh([string]$Label, [string]$Script, [string[]]$Arguments = @(), [switch]$Sta) {
    $argsList = @('-NoProfile')
    if ($Sta) { $argsList += '-STA' }
    $argsList += @('-File', $Script)
    $argsList += $Arguments
    $isSandbox = $Script -match '(?i)[\\/]tests[\\/]ui[\\/]Start-.*Sandbox\.ps1$'
    $attempts = if ($isSandbox) { 2 } else { 1 }
    for ($attempt = 1; $attempt -le $attempts; $attempt++) {
        Write-Host "> $pwsh $($argsList -join ' ')"
        & $pwsh @argsList
        $exitCode = $LASTEXITCODE
        if ($exitCode -eq 0) { return }
        if ($isSandbox -and $exitCode -eq 2 -and $attempt -lt $attempts) {
            Write-Warning "$Label timeout Windows Sandbox (exit 2); reset host dan ulangi sekali."
            Reset-SandboxHost
            Start-Sleep -Seconds 5
            continue
        }
        Fail "$Label gagal (exit $exitCode)."
    }
}
function Run-PwshCommand([string]$Label, [string]$Command) {
    Run-External $Label $pwsh @('-NoProfile', '-Command', $Command)
}
function Reset-SandboxHost {
    # Windows Sandbox kadang belum selesai shutdown saat sesi berikutnya dimulai;
    # hentikan sisa proses remote session dan beri jeda agar guest baru bersih.
    foreach ($sandboxProcess in @(Get-Process -Name 'WindowsSandbox*' -ErrorAction SilentlyContinue)) {
        try { Stop-Process -Id $sandboxProcess.Id -Force -ErrorAction SilentlyContinue } catch { }
    }
    Start-Sleep -Seconds 3
}
function Read-QaSummary([string]$Name, [string]$ResultDirectory, [string]$ResultFile) {
    $path = Join-Path $ResultDirectory $ResultFile
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        return [ordered]@{ name = $Name; result = 'missing'; resultFile = $path }
    }
    $data = [IO.File]::ReadAllText($path) | ConvertFrom-Json
    if ($data.PSObject.Properties.Name -contains 'totalChecks') {
        return [ordered]@{
            name = $Name; resultFile = [IO.Path]::GetFileName($path)
            passed = [int]$data.passed; total = [int]$data.totalChecks
            failures = [int]$data.failures; fatal = [string]$data.fatal
            checks = @($data.checks)
        }
    }
    $checks = @($data.checks)
    $failures = if ($data.PSObject.Properties.Name -contains 'failures') { [int]$data.failures } else { 0 }
    return [ordered]@{
        name = $Name; resultFile = [IO.Path]::GetFileName($path)
        passed = [Math]::Max(0, $checks.Count - $failures); total = $checks.Count
        failures = $failures; blocked = [bool]($data.PSObject.Properties.Name -contains 'blocked' -and $data.blocked)
        checks = $checks
    }
}

if ($Version -notmatch '^\d+\.\d+\.\d+$') { Fail "Versi harus tiga angka (mis. 1.15.0): $Version" }
if (-not $ReleaseDate) {
    $ReleaseDate = (Get-Date).ToString('dd MMMM yyyy', [Globalization.CultureInfo]::GetCultureInfo('id-ID'))
}
if ($Repository -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$') { Fail "Repositori tidak valid: $Repository" }
foreach ($tool in @('pwsh', 'git', 'dotnet', 'gh')) {
    if (-not (Get-Command $tool -CommandType Application -ErrorAction SilentlyContinue)) { Fail "Alat wajib tidak ditemukan: $tool" }
}
$gitExe = (Get-Command git -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$ghExe = (Get-Command gh -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
if (-not [string]::IsNullOrWhiteSpace($env:HEEPOS_DATA)) {
    Write-Warning 'HEEPOS_DATA diatur; skrip ini berjalan pada repo lokal dan tidak memakai variabel tersebut.'
}

Step 'Preflight rilis'
$branch = Git-Out 'branch' @('branch', '--show-current')
if ($branch -ne 'main') { Fail "Jalankan skrip dari branch main (sekarang: '$branch')." }
$dirty = Git-Out 'status' @('status', '--porcelain')
if ($dirty) { Fail "Working tree tidak bersih. Commit/stash dulu:`n$dirty" }
Git 'ambil origin' @('fetch', 'origin', '--prune')
$headCommit = Git-Out 'HEAD' @('rev-parse', 'HEAD')
$originMainCommit = Git-Out 'origin/main' @('rev-parse', 'origin/main')
if ($headCommit -ne $originMainCommit) {
    Fail "main lokal ($headCommit) belum sama dengan origin/main ($originMainCommit). Jalankan git pull --ff-only origin main dulu."
}
[xml]$props = [IO.File]::ReadAllText((Join-Path $root 'Directory.Build.props'))
$currentVersion = [string](@($props.Project.PropertyGroup.HeePosVersion | Where-Object { $_ })[0])
if ([version]$Version -le [version]$currentVersion) {
    Fail "Versi $Version harus lebih tinggi dari versi saat ini $currentVersion."
}
$changelogPath = Join-Path $root 'CHANGELOG.md'
$changelog = [IO.File]::ReadAllText($changelogPath)
if ($changelog -notmatch '(?m)^## Belum dirilis\s*$') {
    Fail "Bagian '## Belum dirilis' tidak ditemukan di CHANGELOG.md."
}
$updateKeyOverride = [Environment]::GetEnvironmentVariable('HEEPOS_UPDATE_KEY')
$updateKey = if (-not [string]::IsNullOrWhiteSpace($updateKeyOverride)) { $updateKeyOverride }
    else { Join-Path $root 'tools\UpdateKey\update-key.private.pem' }
if (-not (Test-Path -LiteralPath $updateKey -PathType Leaf)) {
    Fail "Kunci privat manifest pembaruan tidak ditemukan: $updateKey. Atur HEEPOS_UPDATE_KEY ke kunci privat pembaruan di luar repo."
}
$updateKeyNext = [Environment]::GetEnvironmentVariable('HEEPOS_UPDATE_KEY_NEXT')
if (-not [string]::IsNullOrWhiteSpace($updateKeyNext) -and -not (Test-Path -LiteralPath $updateKeyNext -PathType Leaf)) {
    Fail "Kunci privat manifest pembaruan tambahan (HEEPOS_UPDATE_KEY_NEXT) tidak ditemukan: $updateKeyNext"
}
if ($RequireSigned) {
    $hasPfx = -not [string]::IsNullOrWhiteSpace($env:HEEPOS_SIGN_PFX)
    $hasThumb = -not [string]::IsNullOrWhiteSpace($env:HEEPOS_SIGN_CERT_SHA1)
    if (-not $hasPfx -and -not $hasThumb) {
        Fail 'Mode -RequireSigned memerlukan HEEPOS_SIGN_PFX atau HEEPOS_SIGN_CERT_SHA1.'
    }
}
$sandboxExe = Join-Path $env:SystemRoot 'System32\WindowsSandbox.exe'
if (-not $SkipSandboxQa -and -not (Test-Path -LiteralPath $sandboxExe)) {
    Fail 'WindowsSandbox.exe tidak ditemukan. Jalankan di Windows dengan Windows Sandbox atau pakai -SkipSandboxQa.'
}
$auth = & $ghExe auth status 2>&1
if ($LASTEXITCODE -ne 0) { Fail "gh belum terautentikasi: $($auth -join ' ')" }
$releaseBranch = "release/v$Version"
if (Git-Out 'cek branch' @('branch', '--list', $releaseBranch)) { Fail "Branch $releaseBranch sudah ada." }
if (Git-Out 'cek tag' @('tag', '--list', "v$Version")) { Fail "Tag v$Version sudah ada." }
Write-Host "Repo=$Repository versi=$currentVersion -> $Version tanggal=$ReleaseDate"
Write-Host "Branch rilis=$releaseBranch; RequireSigned=$RequireSigned; SkipSandboxQa=$SkipSandboxQa"

if ($DryRun) {
    Step 'DryRun: rencana langkah (tidak ada perubahan dibuat)'
    @(
        "Buat branch $releaseBranch dari main",
        "BumpRelease ke $Version ($ReleaseDate)",
        'Jalankan CheckPowerShellScripts, CheckVersionConsistency, CheckSecrets + self-test, CoverageCheckSelfTest, VersioningSelfTest, UpdateKeyRotationSelfTest, SbomSelfTest',
        'Restore locked, build Release -warnaserror, xUnit + coverage, smoke test, PowerLossTest, matriks restore',
        'Commit kode rilis + build installer (manifest bertanda tangan)',
        'QA Windows Sandbox (installer/upgrade, update aplikasi mode folder, wizard upgrade UI Advanced/OpenApp/Clean, restore wizard, backup/restore + kunci, LAN host/terminal, PIN/idle, dasbor web, ekspor laporan) + arsip ringkasan QA (retry sekali otomatis bila sandbox timeout exit 2)',
        'Commit metadata SHA256SUMS',
        "Push branch, buat PR, tunggu checks, merge PR, pull main",
        "Buat & push tag v$Version",
        'Buat GitHub Release dan unggah installer, update.json, update.json.sig, SHA256SUMS.txt, SBOM, qa-summary-*.json/.md',
        'Unduh ulang aset rilis dan verifikasi checksum + VerifyRelease.ps1 + SBOM',
        'QA pasca-rilis update dalam aplikasi 1.x -> versi baru dari GitHub Releases di Windows Sandbox'
    ) | ForEach-Object { Write-Host "  - $_" }
    Write-Host 'DryRun selesai: preflight lulus.'
    exit 0
}

$tempRoot = Join-Path $env:TEMP ("heepos-release-$Version-" + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($tempRoot) | Out-Null
$fixturesRoot = Join-Path $tempRoot 'fixtures-root'
$coverageDir = Join-Path $tempRoot 'coverage'
$sandboxResults = Join-Path $tempRoot 'sandbox'
$qaSummaryJsonPath = $null
$qaSummaryMdPath = $null
$qaExpectedQaBlocks = 7
$sbomPath = $null
try {
    Step 'Buat branch rilis dan bump versi'
    Git 'buat branch' @('switch', '-c', $releaseBranch)
    $bumpArgs = @('-Version', $Version, '-ReleaseDate', $ReleaseDate)
    Run-Pwsh 'BumpRelease' (Join-Path $root 'tools\BumpRelease.ps1') $bumpArgs

    Step 'Pemeriksaan statis dan keamanan'
    Run-Pwsh 'CheckPowerShellScripts' (Join-Path $root 'tools\CheckPowerShellScripts.ps1')
    Run-Pwsh 'CheckVersionConsistency' (Join-Path $root 'tools\CheckVersionConsistency.ps1')
    Run-Pwsh 'CheckSecrets' (Join-Path $root 'tools\CheckSecrets.ps1')
    Run-Pwsh 'SecretScanSelfTest' (Join-Path $root 'tests\SecretScanSelfTest.ps1')
    Run-Pwsh 'CoverageCheckSelfTest' (Join-Path $root 'tests\CoverageCheckSelfTest.ps1')
    Run-Pwsh 'VersioningSelfTest' (Join-Path $root 'tests\VersioningSelfTest.ps1')
    Run-Pwsh 'UpdateKeyRotationSelfTest' (Join-Path $root 'tests\UpdateKeyRotationSelfTest.ps1')
    Run-Pwsh 'SbomSelfTest' (Join-Path $root 'tests\SbomSelfTest.ps1')

    Step 'Build dan pengujian lokal'
    Run-External 'Restore locked' 'dotnet' @('restore', (Join-Path $root 'HeePOS.slnx'), '--locked-mode', '--nologo')
    Run-External 'Build Release' 'dotnet' @('build', (Join-Path $root 'HeePOS.slnx'), '--configuration', 'Release', '--no-restore', '--nologo', '-warnaserror')
    Run-Pwsh 'SupportKeySafetySelfTest' (Join-Path $root 'tests\SupportKeySafetySelfTest.ps1') @(
        '-PosSupportToolExe', (Join-Path $root 'tools\PosSupportTool\bin\Release\net10.0\PosSupportTool.exe'))
    Run-Pwsh 'xUnit + coverage' (Join-Path $root 'tests\RunUnitTests.ps1') @('-Configuration', 'Release', '-ResultsDirectory', $coverageDir)
    Run-Pwsh 'CheckCoverage' (Join-Path $root 'tools\CheckCoverage.ps1') @('-ResultsDirectory', $coverageDir, '-MinLine', '50', '-MinBranch', '38')
    Run-Pwsh 'Smoke test' (Join-Path $root 'tests\RunSmokeTest.ps1') @('-Configuration', 'Release', '-NoBuild') -Sta
    Run-Pwsh 'PowerLossTest' (Join-Path $root 'tests\PowerLossTest.ps1') @('-PublishDir', (Join-Path $root 'tests\SmokeTest\bin\Release\net10.0-windows'))
    $restoreCommand = "& $(Quote-Ps (Join-Path $root 'tests\RunSmokeTest.ps1')) -Configuration Release -NoBuild -TestArguments @('--release-restore', $(Quote-Ps $fixturesRoot))"
    Run-PwshCommand 'Matriks restore' $restoreCommand

    Step 'Commit kode rilis'
    Git 'add kode' @('add', '-A')
    $staged = Git-Out 'diff staged' @('diff', '--cached', '--name-only')
    if (-not $staged) { Fail 'Tidak ada perubahan yang di-commit setelah bump.' }
    Git 'commit rilis' @('commit', '-m', "Release $Version")
    $codeCommit = Git-Out 'commit kode' @('rev-parse', 'HEAD')

    Step 'Build installer dan verifikasi paket'
    $buildArgs = @()
    if ($UpdateNotes) { $buildArgs += @('-UpdateNotes', $UpdateNotes) }
    if ($RequireSigned) { $buildArgs += '-RequireSigned' }
    Run-Pwsh 'Build installer' (Join-Path $root 'build-installer.ps1') $buildArgs
    $installerPath = Join-Path $root "installer\output\HeePOS-Setup-$Version.exe"
    $verificationPath = Join-Path $root "installer\output\verification-$Version.json"
    if (-not (Test-Path -LiteralPath $installerPath)) { Fail "Installer tidak ditemukan: $installerPath" }
    if (-not (Test-Path -LiteralPath $verificationPath)) { Fail "Laporan verifikasi tidak ditemukan: $verificationPath" }
    $verification = [IO.File]::ReadAllText($verificationPath) | ConvertFrom-Json
    if (-not $verification.manifestSigned) { Fail 'Manifest pembaruan tidak bertanda tangan.' }
    if ($RequireSigned -and ([string]$verification.authenticode -ne 'Valid' -or
            [string]$verification.authenticodeApp -ne 'Valid' -or [string]$verification.authenticodeHelper -ne 'Valid')) {
        Fail 'Authenticode paket tidak Valid padahal mode -RequireSigned dipakai.'
    }
    $sbomPath = Join-Path $tempRoot "sbom-$Version.cdx.json"
    Run-Pwsh 'Generate SBOM' (Join-Path $root 'tools\New-ReleaseSbom.ps1') @(
        '-OutputPath', $sbomPath, '-Commit', $codeCommit)
    if (-not (Test-Path -LiteralPath $sbomPath -PathType Leaf)) { Fail "SBOM rilis tidak ditemukan: $sbomPath" }

    if (-not $SkipSandboxQa) {
        Step 'QA Windows Sandbox (installer/upgrade, update aplikasi mode folder, restore wizard, backup/restore + kunci, LAN, PIN/idle, dasbor, ekspor laporan)'
        $previous = $null
        $candidates = @(Get-ChildItem -LiteralPath (Join-Path $root 'installer\output') -Filter 'HeePOS-Setup-*.exe' -File |
            Where-Object { $_.Name -ne "HeePOS-Setup-$Version.exe" })
        if ($candidates.Count -gt 0) {
            $previous = ($candidates | Sort-Object {
                try { [version]([Diagnostics.FileVersionInfo]::GetVersionInfo($_.FullName).FileVersion) } catch { [version]'0.0.0.0' }
            } -Descending | Select-Object -First 1).FullName
        }
        $installerArgs = @(
            '-Installer', $installerPath,
            '-FixtureDirectory', (Join-Path $fixturesRoot 'fixtures'),
            '-OutputDirectory', (Join-Path $sandboxResults 'installer'),
            '-TimeoutSeconds', '560'
        )
        if ($previous) { $installerArgs += @('-PreviousInstaller', $previous) }
        Reset-SandboxHost
        Run-Pwsh 'QA installer sandbox' (Join-Path $root 'tests\ui\Start-InstallerSandbox.ps1') $installerArgs
        if ($previous) {
            Reset-SandboxHost
            Run-Pwsh 'QA update aplikasi mode folder' (Join-Path $root 'tests\ui\Start-AppUpdateSandbox.ps1') @(
                '-OldInstaller', $previous,
                '-NewVersion', $Version,
                '-SourceMode', 'Folder',
                '-LocalPackageDirectory', (Join-Path $root 'installer\output'),
                '-OutputDirectory', (Join-Path $sandboxResults 'appupdate-folder'),
                '-TimeoutSeconds', '560'
            )
            $qaExpectedQaBlocks++
            foreach ($upgradeMode in @('Advanced', 'OpenApp', 'Clean')) {
                Reset-SandboxHost
                Run-Pwsh "QA UI upgrade wizard $upgradeMode" (Join-Path $root 'tests\ui\Start-UiSandbox.ps1') @(
                    '-Mode', $upgradeMode,
                    '-NewInstaller', $installerPath,
                    '-OldInstaller', $previous,
                    '-OutputDirectory', (Join-Path $sandboxResults 'upgrade'),
                    '-TimeoutSeconds', '560'
                )
                $qaExpectedQaBlocks++
            }
        }
        Reset-SandboxHost
        Run-Pwsh 'QA UI wizard restore installer' (Join-Path $root 'tests\ui\Start-InstallerRestoreSandbox.ps1') @(
            '-Installer', $installerPath,
            '-FixtureDirectory', (Join-Path $fixturesRoot 'fixtures'),
            '-OutputDirectory', (Join-Path $sandboxResults 'installer-restore'),
            '-TimeoutSeconds', '540'
        )
        Reset-SandboxHost
        Run-Pwsh 'QA UI backup + restore + kunci' (Join-Path $root 'tests\ui\Start-BackupRestoreSandbox.ps1') @(
            '-Installer', $installerPath,
            '-FixtureDirectory', (Join-Path $fixturesRoot 'fixtures'),
            '-OutputDirectory', (Join-Path $sandboxResults 'backup-restore'),
            '-TimeoutSeconds', '540'
        )
        Reset-SandboxHost
        Run-Pwsh 'QA UI LAN host + terminal' (Join-Path $root 'tests\ui\Start-LanSyncSandbox.ps1') @(
            '-Installer', $installerPath,
            '-OutputDirectory', (Join-Path $sandboxResults 'lan-sync'),
            '-TimeoutSeconds', '540'
        )
        Reset-SandboxHost
        Run-Pwsh 'QA UI PIN step-up + kunci idle' (Join-Path $root 'tests\ui\Start-AuditUxSandbox.ps1') @(
            '-Installer', $installerPath,
            '-OutputDirectory', (Join-Path $sandboxResults 'audit-ux'),
            '-TimeoutSeconds', '540'
        )
        Reset-SandboxHost
        Run-Pwsh 'QA UI dasbor web LAN' (Join-Path $root 'tests\ui\Start-DashboardSandbox.ps1') @(
            '-Installer', $installerPath,
            '-OutputDirectory', (Join-Path $sandboxResults 'dashboard'),
            '-TimeoutSeconds', '540'
        )
        Reset-SandboxHost
        Run-Pwsh 'QA UI ekspor laporan' (Join-Path $root 'tests\ui\Start-ReportExportSandbox.ps1') @(
            '-Installer', $installerPath,
            '-OutputDirectory', (Join-Path $sandboxResults 'report-export'),
            '-TimeoutSeconds', '540'
        )
        Reset-SandboxHost

        Step 'Arsipkan ringkasan QA Windows Sandbox'
        $qaSummaries = @(
            Read-QaSummary 'installer-upgrade' (Join-Path $sandboxResults 'installer') 'installer-results.json'
            Read-QaSummary 'installer-restore' (Join-Path $sandboxResults 'installer-restore') 'ui-checks.json'
            Read-QaSummary 'backup-restore-key' (Join-Path $sandboxResults 'backup-restore') 'ui-checks.json'
            Read-QaSummary 'lan-sync' (Join-Path $sandboxResults 'lan-sync') 'ui-checks.json'
            Read-QaSummary 'audit-ux' (Join-Path $sandboxResults 'audit-ux') 'ui-checks.json'
            Read-QaSummary 'dashboard' (Join-Path $sandboxResults 'dashboard') 'ui-checks.json'
            Read-QaSummary 'report-export' (Join-Path $sandboxResults 'report-export') 'ui-checks.json'
        )
        if ($previous) {
            $qaSummaries += Read-QaSummary 'app-update-folder' (Join-Path $sandboxResults 'appupdate-folder') 'ui-checks.json'
            foreach ($upgradeMode in @('Advanced', 'OpenApp', 'Clean')) {
                $qaSummaries += Read-QaSummary ("upgrade-" + $upgradeMode.ToLowerInvariant()) `
                    (Join-Path $sandboxResults "upgrade\$upgradeMode") 'ui-checks.json'
            }
        }
        foreach ($summary in $qaSummaries) {
            if ($summary.Contains('result') -and $summary.result -eq 'missing') {
                Fail "Hasil QA $($summary.name) tidak ditemukan: $($summary.resultFile)"
            }
            $summaryFailures = if ($summary.Contains('failures')) { [int]$summary.failures } else { 0 }
            $summaryBlocked = $summary.Contains('blocked') -and [bool]$summary.blocked
            if ($summaryFailures -gt 0 -or $summaryBlocked) {
                Fail "Hasil QA $($summary.name) tidak lulus: failures=$summaryFailures blocked=$summaryBlocked."
            }
        }
        $qaSummary = [ordered]@{
            version = $Version; date = (Get-Date).ToString('o'); installerSha256 = $verification.sha256
            schema = $verification.schema; results = $qaSummaries
        }
        $qaSummaryJsonPath = Join-Path $tempRoot "qa-summary-$Version.json"
        $qaSummaryMdPath = Join-Path $tempRoot "qa-summary-$Version.md"
        [IO.File]::WriteAllText($qaSummaryJsonPath, ($qaSummary | ConvertTo-Json -Depth 8),
            [Text.UTF8Encoding]::new($false))
        $qaMd = New-Object 'System.Collections.Generic.List[string]'
        $qaMd.Add("# Ringkasan QA Windows Sandbox HeePOS $Version")
        $qaMd.Add('')
        $qaMd.Add("- Installer SHA256: ``$($verification.sha256)``")
        $qaMd.Add("- Skema: $($verification.schema)")
        $qaMd.Add('')
        $qaMd.Add('| QA | Lulus | Total | Gagal |')
        $qaMd.Add('| --- | ---: | ---: | ---: |')
        foreach ($summary in $qaSummaries) {
            $failed = [int]$summary.failures
            if ($summary.Contains('blocked') -and $summary.blocked) { $failed++ }
            $qaMd.Add("| $($summary.name) | $($summary.passed) | $($summary.total) | $failed |")
        }
        $qaMd.Add('')
        [IO.File]::WriteAllText($qaSummaryMdPath, ($qaMd -join "`n"), [Text.UTF8Encoding]::new($false))
        Write-Host "Ringkasan QA ditulis: $qaSummaryJsonPath"
    }

    Step 'Commit metadata rilis'
    Git 'add metadata' @('add', 'SHA256SUMS.txt')
    $metaStatus = Git-Out 'status metadata' @('status', '--porcelain')
    if ($metaStatus) {
        Git 'commit metadata' @('commit', '-m', "Record HeePOS $Version release metadata")
    }
    $metaCommit = Git-Out 'commit metadata' @('rev-parse', 'HEAD')
    Git 'push branch' @('push', '-u', 'origin', $releaseBranch)

    Step 'Pull request dan merge'
    $prBody = "Rilis HeePOS $Version`n`n- Bump versi dan dokumentasi`n- Verifikasi lokal, build installer, QA Windows Sandbox`n- Installer: $(Split-Path $installerPath -Leaf), Authenticode: $($verification.authenticode), manifest bertanda tangan"
    $prOut = & $ghExe pr create --repo $Repository --base main --head $releaseBranch --title "Release $Version" --body $prBody 2>&1
    if ($LASTEXITCODE -ne 0) { Fail "gh pr create gagal: $($prOut -join ' ')" }
    $prUrl = ($prOut | Where-Object { $_ -match '/pull/\d+' } | Select-Object -Last 1)
    if (-not $prUrl -or $prUrl -notmatch '/pull/(\d+)') { Fail "URL PR tidak ditemukan: $($prOut -join ' ')" }
    $prNumber = $Matches[1]
    Write-Host "PR #${prNumber}: $prUrl"
    $checksSeen = $false
    $swChecks = [Diagnostics.Stopwatch]::StartNew()
    while ($swChecks.Elapsed.TotalMinutes -lt 10) {
        $rollup = & $ghExe pr view $prNumber --repo $Repository --json statusCheckRollup 2>$null
        if ($LASTEXITCODE -eq 0 -and $rollup) {
            $parsedRollup = $rollup | ConvertFrom-Json
            if (@($parsedRollup.statusCheckRollup).Count -gt 0) { $checksSeen = $true; break }
        }
        Start-Sleep -Seconds 10
    }
    if (-not $checksSeen) { Fail "Checks CI tidak muncul untuk PR #$prNumber dalam 10 menit." }
    Run-External 'Tunggu checks PR' $ghExe @('pr', 'checks', $prNumber, '--repo', $Repository, '--watch', '--interval', '20')
    Run-External 'Merge PR' $ghExe @('pr', 'merge', $prNumber, '--repo', $Repository, '--merge')
    Git 'switch main' @('switch', 'main')
    Git 'pull main' @('pull', '--ff-only', 'origin', 'main')
    $mergeCommit = Git-Out 'commit merge' @('rev-parse', 'HEAD')
    try {
        $remoteBranch = Git-Out 'cek branch remote' @('ls-remote', '--heads', 'origin', "refs/heads/$releaseBranch")
        if ($remoteBranch) { Git 'hapus branch remote' @('push', 'origin', '--delete', $releaseBranch) }
        Git 'hapus branch lokal' @('branch', '-d', $releaseBranch)
    }
    catch { Write-Warning "Branch rilis $releaseBranch tidak terhapus otomatis: $($_.Exception.Message)" }

    Step 'Tag dan GitHub Release'
    Git 'buat tag' @('tag', '-a', "v$Version", '-m', "HeePOS $Version")
    Git 'push tag' @('push', 'origin', "v$Version")
    $changelogAfter = [IO.File]::ReadAllText($changelogPath)
    $escapedVersion = [regex]::Escape($Version)
    $sectionMatch = [regex]::Match($changelogAfter, "(?s)## \[$escapedVersion\] - [^\r\n]*\r?\n(.*?)(?=\r?\n## \[|\z)")
    $section = if ($sectionMatch.Success) { $sectionMatch.Groups[1].Value.Trim() } else { '' }
    $notesLines = @(
        "# Rilis HeePOS $Version / skema $($verification.schema)",
        '',
        "Tanggal rilis: $ReleaseDate.",
        '',
        $section,
        '',
        '## Paket',
        '',
        "- Installer ``HeePOS-Setup-$Version.exe`` dibangun dari commit kode ``$codeCommit`` (metadata ``$metaCommit``, merge ``$mergeCommit``, tag ``v$Version``).",
        "- Ukuran: $($verification.sizeBytes) byte. SHA256: ``$($verification.sha256)``.",
        "- Versi aplikasi/helper/installer: $Version.0. ``ProductVersion``: ``$($verification.appProductVersion)``.",
        "- ``tools/VerifyRelease.ps1``: **$(@($verification.checks).Count) pemeriksaan lulus**; manifest bertanda tangan; Authenticode: ``$($verification.authenticode)``.",
        "- Manifest ``update.json`` dan ``update.json.sig`` disertakan.",
        "- SBOM CycloneDX 1.5: ``sbom-$Version.cdx.json``.",
        ''
    )
    $sig2Path = Join-Path $root 'installer\output\update.json.sig2'
    if (Test-Path -LiteralPath $sig2Path -PathType Leaf) {
        $notesLines += "- Tanda tangan transisi ``update.json.sig2`` disertakan untuk rotasi kunci."
        $notesLines += ''
    }
    if (-not $SkipSandboxQa) {
        $notesLines += '- QA Windows Sandbox dijalankan sebelum rilis (installer/upgrade, update aplikasi mode folder, wizard restore, backup/restore + kunci, LAN host/terminal, PIN/idle, dasbor web, ekspor laporan).'
        $notesLines += "- Ringkasan bukti QA dilampirkan sebagai ``qa-summary-$Version.json`` dan ``qa-summary-$Version.md``."
        $notesLines += ''
    }
    $notesPath = Join-Path $tempRoot 'release-notes.md'
    [IO.File]::WriteAllText($notesPath, ($notesLines -join "`n"), [Text.UTF8Encoding]::new($false))
    $releaseAssets = @(
        $installerPath,
        (Join-Path $root 'installer\output\update.json'),
        (Join-Path $root 'installer\output\update.json.sig')
    )
    if ($sbomPath -and (Test-Path -LiteralPath $sbomPath -PathType Leaf)) { $releaseAssets += $sbomPath }
    if (Test-Path -LiteralPath $sig2Path -PathType Leaf) { $releaseAssets += $sig2Path }
    if ($qaSummaryJsonPath -and (Test-Path -LiteralPath $qaSummaryJsonPath -PathType Leaf)) {
        $releaseAssets += $qaSummaryJsonPath
        $releaseAssets += $qaSummaryMdPath
    }
    $releaseAssets += (Join-Path $root 'SHA256SUMS.txt')
    $releaseArgs = @(
        'release', 'create', "v$Version", '--repo', $Repository,
        '--title', "HeePOS $Version", '--notes-file', $notesPath
    ) + $releaseAssets
    $releaseOut = & $ghExe @releaseArgs 2>&1
    if ($LASTEXITCODE -ne 0) { Fail "gh release create gagal: $($releaseOut -join ' ')" }
    $releaseUrl = ($releaseOut | Where-Object { $_ -match 'https?://' } | Select-Object -Last 1)
    Write-Host "Release: $releaseUrl"

    Step 'Verifikasi aset rilis yang diunduh'
    $downloadDir = Join-Path $tempRoot 'release-assets'
    [IO.Directory]::CreateDirectory($downloadDir) | Out-Null
    Run-External 'Unduh aset rilis' $ghExe @('release', 'download', "v$Version", '--repo', $Repository, '--dir', $downloadDir)
    $downloadedInstaller = Join-Path $downloadDir "HeePOS-Setup-$Version.exe"
    $downloadHash = (Get-FileHash -LiteralPath $downloadedInstaller -Algorithm SHA256).Hash.ToLowerInvariant()
    $sums = [IO.File]::ReadAllText((Join-Path $downloadDir 'SHA256SUMS.txt'))
    if (-not $sums.Contains($downloadHash)) { Fail 'SHA256 installer unduhan tidak cocok dengan SHA256SUMS.txt.' }
    if ($downloadHash -ne [string]$verification.sha256) { Fail 'SHA256 installer unduhan berbeda dengan hasil verifikasi lokal.' }
    $buildInfo = [IO.File]::ReadAllText((Join-Path $root 'installer\output\build-info.json')) | ConvertFrom-Json
    $verifyArgs = @(
        '-PackageDir', $downloadDir,
        '-PublishDir', [string]$buildInfo.publishDir,
        '-RestoreDir', [string]$buildInfo.restoreDir
    )
    if ($RequireSigned) { $verifyArgs += '-RequireSigned' }
    Run-Pwsh 'VerifyRelease aset unduhan' (Join-Path $root 'tools\VerifyRelease.ps1') $verifyArgs
    if ($qaSummaryJsonPath) {
        $downloadedSummary = Join-Path $downloadDir "qa-summary-$Version.json"
        if (-not (Test-Path -LiteralPath $downloadedSummary -PathType Leaf)) {
            Fail "Aset ringkasan QA tidak ditemukan di rilis: $downloadedSummary"
        }
        $parsedSummary = [IO.File]::ReadAllText($downloadedSummary) | ConvertFrom-Json
        if ($parsedSummary.version -ne $Version -or @($parsedSummary.results).Count -lt $qaExpectedQaBlocks) {
            Fail "Ringkasan QA yang diunduh tidak memuat semua hasil QA sandbox (diharapkan $qaExpectedQaBlocks blok)."
        }
        if ($previous -and @($parsedSummary.results | Where-Object { $_.name -eq 'app-update-folder' }).Count -ne 1) {
            Fail 'Ringkasan QA tidak memuat blok update aplikasi mode folder.'
        }
        Write-Host "Bukti QA rilis terverifikasi: $(@($parsedSummary.results).Count) blok QA."
    }
    $downloadedSbom = Join-Path $downloadDir "sbom-$Version.cdx.json"
    if (-not (Test-Path -LiteralPath $downloadedSbom -PathType Leaf)) {
        Fail "Aset SBOM tidak ditemukan di rilis: $downloadedSbom"
    }
    $parsedSbom = [IO.File]::ReadAllText($downloadedSbom) | ConvertFrom-Json
    if ($parsedSbom.bomFormat -ne 'CycloneDX' -or $parsedSbom.specVersion -ne '1.5' -or
        $parsedSbom.metadata.component.version -ne $Version -or @($parsedSbom.components).Count -lt 1) {
        Fail 'SBOM yang diunduh tidak valid atau versinya tidak sesuai.'
    }
    Write-Host "SBOM rilis terverifikasi: $(@($parsedSbom.components).Count) komponen NuGet."

    if (-not $SkipSandboxQa -and $previous) {
        Step 'QA pasca-rilis update dalam aplikasi dari GitHub Releases'
        Reset-SandboxHost
        Run-Pwsh 'QA pasca-rilis update GitHub' (Join-Path $root 'tests\ui\Start-AppUpdateSandbox.ps1') @(
            '-OldInstaller', $previous,
            '-NewVersion', $Version,
            '-SourceMode', 'GitHub',
            '-OutputDirectory', (Join-Path $sandboxResults 'appupdate-github'),
            '-TimeoutSeconds', '560'
        )
        $postQa = Read-QaSummary 'app-update-github' (Join-Path $sandboxResults 'appupdate-github') 'ui-checks.json'
        if ($postQa.Contains('result') -and $postQa.result -eq 'missing') {
            Fail "Hasil QA pasca-rilis update GitHub tidak ditemukan: $($postQa.resultFile)"
        }
        if ([int]$postQa.failures -gt 0 -or [int]$postQa.passed -lt [int]$postQa.total -or [int]$postQa.total -le 0) {
            Fail "QA pasca-rilis update GitHub gagal: passed=$($postQa.passed)/$($postQa.total) failures=$($postQa.failures)."
        }
        Write-Host "QA pasca-rilis update GitHub lulus: $($postQa.passed)/$($postQa.total) pemeriksaan."
    }

    Write-Host ''
    Write-Host "Rilis $Version selesai: $releaseUrl" -ForegroundColor Green
    Write-Host "Tag v$Version memicu workflow installer-qa.yml; periksa halaman Actions repositori."
}
finally {
    try { if (Test-Path -LiteralPath $tempRoot) { Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue } } catch { }
}
