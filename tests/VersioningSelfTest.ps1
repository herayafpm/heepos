# Uji mandiri pemeriksaan versi dan otomatisasi naik versi pada salinan sementara.
param(
    [string]$Root = (Join-Path $PSScriptRoot '..'),
    [switch]$KeepTemp
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($Root)
$hostExe = (Get-Process -Id $PID).Path

$files = @(
    'Directory.Build.props',
    'src/HeePOS/HeePOS.csproj',
    'tools/PosRestoreTool/PosRestoreTool.csproj',
    'src/HeePOS/Infrastructure/AppInfo.cs',
    'installer/HeePOS.iss',
    'README.md',
    'docs/PENGEMBANGAN.md',
    'installer/README.md',
    'docs/panduan/01-instalasi.md',
    'docs/panduan/14-peringatan-smartscreen.md',
    'docs/panduan/README.md',
    'CHANGELOG.md',
    'update.example.json',
    'tests/ui/RunUiTest.ps1',
    'tests/ui/UiUpgradeTest.ps1',
    'tests/ui/Start-UiSandbox.ps1',
    'tools/CheckVersionConsistency.ps1',
    'tools/BumpRelease.ps1'
)

$temp = Join-Path ([IO.Path]::GetTempPath()) ('heepos-versioning-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $temp 'tools') -Force | Out-Null
$utf8NoBom = [Text.UTF8Encoding]::new($false)

function Invoke-Script([string]$ScriptPath, [string[]]$ScriptArguments) {
    & $hostExe -NoProfile -ExecutionPolicy Bypass -File $ScriptPath @ScriptArguments | Out-Host
    return $LASTEXITCODE
}

function Expect([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw "Uji versi gagal: $Message" }
    Write-Host "PASS  $Message"
}

try {
    foreach ($relative in $files) {
        $source = Join-Path $root $relative
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Berkas sumber tidak ditemukan: $relative" }
        $destination = Join-Path $temp $relative
        $parent = Split-Path -Parent $destination
        if (-not (Test-Path -LiteralPath $parent -PathType Container)) {
            New-Item -ItemType Directory -Path $parent -Force | Out-Null
        }
        Copy-Item -LiteralPath $source -Destination $destination -Force
    }

    $checkScript = Join-Path $temp 'tools\CheckVersionConsistency.ps1'
    $bumpScript = Join-Path $temp 'tools\BumpRelease.ps1'
    $propsPath = Join-Path $temp 'Directory.Build.props'
    $changelogPath = Join-Path $temp 'CHANGELOG.md'
    $readmePath = Join-Path $temp 'README.md'
    $issPath = Join-Path $temp 'installer\HeePOS.iss'
    $examplePath = Join-Path $temp 'update.example.json'
    $uiRunPath = Join-Path $temp 'tests\ui\RunUiTest.ps1'

    [xml]$props = [IO.File]::ReadAllText($propsPath)
    $oldVersion = [string](@($props.Project.PropertyGroup.HeePosVersion | Where-Object { $_ })[0])
    if ($oldVersion -notmatch '^\d+\.\d+\.\d+$') { throw "Versi sumber tidak valid: $oldVersion" }

    # Siapkan bagian "Belum dirilis" bila repository sedang berada tepat setelah rilis.
    $changelog = [IO.File]::ReadAllText($changelogPath)
    if ($changelog -notmatch '(?m)^## Belum dirilis[ \t]*\r?$') {
        $title = [regex]'^# [^\r\n]*(\r?\n)'
        $match = $title.Match($changelog)
        if (-not $match.Success) { throw 'Judul CHANGELOG tidak ditemukan.' }
        $nl = if ($changelog.Contains("`r`n")) { "`r`n" } else { "`n" }
        $insert = $nl + '## Belum dirilis' + $nl + $nl + '- Catatan uji.' + $nl
        $changelog = $changelog.Insert($match.Index + $match.Length, $insert)
        [IO.File]::WriteAllText($changelogPath, $changelog, $utf8NoBom)
    }

    Expect ((Invoke-Script $checkScript @('-Root', $temp)) -eq 0) 'Pemeriksaan versi lulus pada salinan bersih'

    # Drift negatif: installer harus berbeda versi dari sumber dan terdeteksi.
    $issOriginal = [IO.File]::ReadAllText($issPath)
    $drifted = [regex]::Replace($issOriginal, '(#define\s+MyAppVersion\s+")[^"]+(")', '${1}0.0.1${2}')
    [IO.File]::WriteAllText($issPath, $drifted, $utf8NoBom)
    Expect ((Invoke-Script $checkScript @('-Root', $temp)) -ne 0) 'Drift versi installer ditolak'
    [IO.File]::WriteAllText($issPath, $issOriginal, $utf8NoBom)
    Expect ((Invoke-Script $checkScript @('-Root', $temp)) -eq 0) 'Pemeriksaan versi pulih setelah drift diperbaiki'

    # Naikkan versi pada salinan sementara.
    $newVersion = if ($oldVersion -eq '9.8.7') { '9.8.8' } else { '9.8.7' }
    Expect ((Invoke-Script $bumpScript @('-Version', $newVersion, '-Root', $temp, '-ReleaseDate', '1 Januari 2030')) -eq 0) 'BumpRelease berhasil menaikkan versi'
    Expect ([IO.File]::ReadAllText($propsPath).Contains("<HeePosVersion>$newVersion</HeePosVersion>")) 'Directory.Build.props diperbarui'
    Expect ([IO.File]::ReadAllText($issPath).Contains("#define MyAppVersion `"$newVersion`"")) 'Installer .iss diperbarui'
    $readme = [IO.File]::ReadAllText($readmePath)
    Expect ($readme.Contains("![Versi $newVersion]") -and $readme.Contains("versi-$newVersion-7c3aed") -and $readme.Contains("HeePOS-Setup-$newVersion.exe")) 'README diperbarui'
    $example = [IO.File]::ReadAllText($examplePath) | ConvertFrom-Json
    Expect ($example.version -eq $newVersion -and $example.file -eq "HeePOS-Setup-$newVersion.exe") 'update.example.json diperbarui'
    $changelog = [IO.File]::ReadAllText($changelogPath)
    Expect ($changelog.Contains("## [$newVersion] - 1 Januari 2030") -and $changelog -notmatch '(?m)^## Belum dirilis') 'Heading CHANGELOG dipromosikan'
    $uiRun = [IO.File]::ReadAllText($uiRunPath)
    Expect ($uiRun.Contains("[string]`$NewVersion = '$newVersion'") -and $uiRun.Contains("[string]`$OldVersion = '$oldVersion'")) 'Default uji UI diperbarui'
    Expect (@(Get-ChildItem -LiteralPath $temp -Recurse -Filter '*.bump-*.tmp').Count -eq 0) 'Tidak ada berkas sementara tersisa'

    # Idempotensi.
    $propsAfterBump = [IO.File]::ReadAllText($propsPath)
    Expect ((Invoke-Script $bumpScript @('-Version', $newVersion, '-Root', $temp)) -eq 0) 'BumpRelease dengan versi sama idempoten'
    Expect ([IO.File]::ReadAllText($propsPath) -ceq $propsAfterBump) 'BumpRelease idempoten tidak mengubah berkas'

    # Versi tidak valid ditolak tanpa mengubah berkas.
    $changelogBefore = [IO.File]::ReadAllText($changelogPath)
    Expect ((Invoke-Script $bumpScript @('-Version', '1.2', '-Root', $temp)) -ne 0) 'Versi tidak valid ditolak'
    Expect ([IO.File]::ReadAllText($propsPath) -ceq $propsAfterBump -and [IO.File]::ReadAllText($changelogPath) -ceq $changelogBefore) 'Penolakan versi tidak valid tidak mengubah berkas'

    # Rollback transaksional bila pemeriksaan pasca-tulis gagal.
    $changelog = [IO.File]::ReadAllText($changelogPath)
    $title = [regex]'^# [^\r\n]*(\r?\n)'
    $match = $title.Match($changelog)
    $nl = if ($changelog.Contains("`r`n")) { "`r`n" } else { "`n" }
    $insert = $nl + '## Belum dirilis' + $nl + $nl + '- Catatan uji rollback.' + $nl
    $changelog = $changelog.Insert($match.Index + $match.Length, $insert)
    [IO.File]::WriteAllText($changelogPath, $changelog, $utf8NoBom)
    $changelogBefore = $changelog
    $checkOriginal = [IO.File]::ReadAllText($checkScript)
    [IO.File]::WriteAllText($checkScript, 'throw "sabotase uji rollback"', $utf8NoBom)
    $rollbackVersion = if ($newVersion -eq '9.8.8') { '9.8.9' } else { '9.8.8' }
    Expect ((Invoke-Script $bumpScript @('-Version', $rollbackVersion, '-Root', $temp, '-ReleaseDate', '2 Januari 2030')) -ne 0) 'Kegagalan pemeriksaan pasca-tulis menggagalkan bump'
    Expect ([IO.File]::ReadAllText($propsPath).Contains("<HeePosVersion>$newVersion</HeePosVersion>")) 'Directory.Build.props dikembalikan setelah rollback'
    Expect ([IO.File]::ReadAllText($issPath).Contains("#define MyAppVersion `"$newVersion`"")) 'Installer .iss dikembalikan setelah rollback'
    Expect ([IO.File]::ReadAllText($changelogPath) -ceq $changelogBefore) 'CHANGELOG dikembalikan setelah rollback'
    Expect (@(Get-ChildItem -LiteralPath $temp -Recurse -Filter '*.bump-*.tmp').Count -eq 0) 'Tidak ada berkas sementara tersisa setelah rollback'
    [IO.File]::WriteAllText($checkScript, $checkOriginal, $utf8NoBom)
    Expect ((Invoke-Script $checkScript @('-Root', $temp)) -eq 0) 'Pemeriksaan versi konsisten setelah rollback'

    Write-Host 'Semua uji mandiri versi lulus.'
}
finally {
    if ($KeepTemp) {
        Write-Host "Salinan uji disimpan di: $temp"
    }
    elseif (Test-Path -LiteralPath $temp) {
        Remove-Item -LiteralPath $temp -Recurse -Force
    }
}
exit 0
