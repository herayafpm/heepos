# Memastikan versi rilis tunggal (Directory.Build.props) dan dokumen kunci tidak drift.
param(
    [string]$Root = (Join-Path $PSScriptRoot '..')
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($Root)

function Read-Text([string]$RelativePath) {
    $path = Join-Path $root $RelativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Berkas tidak ditemukan: $RelativePath" }
    return [IO.File]::ReadAllText($path)
}

[xml]$props = Read-Text 'Directory.Build.props'
$version = [string](@($props.Project.PropertyGroup.HeePosVersion | Where-Object { $_ })[0])
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "HeePosVersion harus tiga angka (mis. 1.5.4): $version" }

$failures = New-Object 'System.Collections.Generic.List[string]'
function Check([string]$Name, [bool]$Passed, [string]$Detail = '') {
    if ($Passed) { Write-Host "PASS  $Name" }
    else {
        $failures.Add($Name)
        Write-Host "FAIL  $Name  $Detail"
    }
}

foreach ($project in @('src/HeePOS/HeePOS.csproj', 'tools/PosRestoreTool/PosRestoreTool.csproj')) {
    $text = Read-Text $project
    Check "$project tidak menulis versi manual" ($text -notmatch '<(Version|FileVersion|AssemblyVersion)>')
}
Check 'AppInfo.cs tidak menulis versi manual' ((Read-Text 'src/HeePOS/Infrastructure/AppInfo.cs') -notmatch 'const\s+string\s+Version\s*=')

Check 'installer/HeePOS.iss versi bawaan cocok' ((Read-Text 'installer/HeePOS.iss') -match ('#define\s+MyAppVersion\s+"' + [regex]::Escape($version) + '"'))
Check 'README.md badge versi cocok' ((Read-Text 'README.md') -match ('Versi ' + [regex]::Escape($version)))
Check 'README.md nama installer cocok' ((Read-Text 'README.md').Contains("HeePOS-Setup-$version.exe"))
Check 'docs/PENGEMBANGAN.md versi cocok' ((Read-Text 'docs/PENGEMBANGAN.md').Contains("Versi **$version**"))
Check 'docs/PENGEMBANGAN.md nama installer cocok' ((Read-Text 'docs/PENGEMBANGAN.md').Contains("HeePOS-Setup-$version.exe"))
Check 'installer/README.md nama installer cocok' ((Read-Text 'installer/README.md').Contains("HeePOS-Setup-$version.exe"))
Check 'docs/panduan/01-instalasi.md nama installer cocok' ((Read-Text 'docs/panduan/01-instalasi.md').Contains("HeePOS-Setup-$version.exe"))
Check 'docs/panduan/14-peringatan-smartscreen.md nama installer cocok' ((Read-Text 'docs/panduan/14-peringatan-smartscreen.md').Contains("HeePOS-Setup-$version.exe"))
Check 'docs/panduan/README.md versi cocok' ((Read-Text 'docs/panduan/README.md').Contains("HeePOS $version"))

$changelog = Read-Text 'CHANGELOG.md'
$heading = [regex]::Match($changelog, '(?m)^##\s+\[([^\]]+)\]')
Check 'CHANGELOG entri rilis terbaru cocok' ($heading.Success -and $heading.Groups[1].Value -eq $version) ("heading=" + $heading.Groups[1].Value)

$example = (Read-Text 'update.example.json') | ConvertFrom-Json
Check 'update.example.json versi cocok' ($example.version -eq $version) ("versi=" + $example.version)
Check 'update.example.json nama file cocok' ($example.file -eq "HeePOS-Setup-$version.exe") ("file=" + $example.file)

foreach ($script in @('tests/ui/RunUiTest.ps1', 'tests/ui/UiUpgradeTest.ps1')) {
    Check "$script versi baru bawaan cocok" ((Read-Text $script) -match ("\[string\]\`$NewVersion\s*=\s*'" + [regex]::Escape($version) + "'"))
}
Check 'tests/ui/Start-UiSandbox.ps1 installer baru bawaan cocok' ((Read-Text 'tests/ui/Start-UiSandbox.ps1').Contains("HeePOS-Setup-$version.exe"))

if ($failures.Count -gt 0) {
    throw ("Pemeriksaan konsistensi versi gagal ({0}): {1}" -f $failures.Count, ($failures -join '; '))
}
Write-Host "Konsistensi versi $version dan dokumentasi kunci lulus."
exit 0
