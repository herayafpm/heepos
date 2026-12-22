# Menaikkan versi rilis HeePOS pada semua berkas yang diperiksa CI secara transaksional.
# Bagian CHANGELOG "## Belum dirilis" dipromosikan menjadi heading versi baru.
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Root = '',
    [string]$ReleaseDate = '',
    [switch]$SkipConsistencyCheck
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Join-Path $PSScriptRoot '..' }
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Versi harus tiga angka (mis. 1.6.0): $Version"
}
$root = [IO.Path]::GetFullPath($Root)
if (-not (Test-Path -LiteralPath $root -PathType Container)) {
    throw "Folder sumber tidak ditemukan: $root"
}
if (-not $ReleaseDate) {
    $culture = [Globalization.CultureInfo]::GetCultureInfo('id-ID')
    $ReleaseDate = (Get-Date).ToString('dd MMMM yyyy', $culture)
}

function Get-RootPath([string]$RelativePath) {
    return [IO.Path]::GetFullPath((Join-Path $root $RelativePath))
}

function Read-ProjectText([string]$RelativePath) {
    $path = Get-RootPath $RelativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Berkas tidak ditemukan: $RelativePath"
    }
    return [IO.File]::ReadAllText($path)
}

function Replace-Required([string]$Text, [string]$Pattern, [string]$Replacement, [string]$RelativePath, [string]$Description) {
    $regex = [regex]::new($Pattern)
    if (-not $regex.IsMatch($Text)) {
        throw "Pola $Description tidak ditemukan di $RelativePath."
    }
    return $regex.Replace($Text, $Replacement)
}

function Replace-Optional([string]$Text, [string]$OldValue, [string]$NewValue) {
    if ($Text.Contains($OldValue)) { return $Text.Replace($OldValue, $NewValue) }
    return $Text
}

function Invoke-ConsistencyCheck {
    $checkScript = Join-Path $PSScriptRoot 'CheckVersionConsistency.ps1'
    $hostExe = (Get-Process -Id $PID).Path
    & $hostExe -NoProfile -ExecutionPolicy Bypass -File $checkScript -Root $root
    return $LASTEXITCODE -eq 0
}

$originals = New-Object 'System.Collections.Generic.Dictionary[string,string]'
$updated = New-Object 'System.Collections.Generic.Dictionary[string,string]'
function Add-Change([string]$RelativePath, [string]$Original, [string]$NewText) {
    if ($NewText -cne $Original) {
        $originals[$RelativePath] = $Original
        $updated[$RelativePath] = $NewText
    }
}

$propsText = Read-ProjectText 'Directory.Build.props'
$propsMatch = [regex]::Match($propsText, '<HeePosVersion>\s*([^<]+?)\s*</HeePosVersion>')
if (-not $propsMatch.Success) { throw 'HeePosVersion tidak ditemukan di Directory.Build.props.' }
$oldVersion = $propsMatch.Groups[1].Value.Trim()
if ($oldVersion -notmatch '^\d+\.\d+\.\d+$') { throw "HeePosVersion tidak valid: $oldVersion" }

if ($Version -eq $oldVersion) {
    if (-not $SkipConsistencyCheck -and -not (Invoke-ConsistencyCheck)) {
        throw "Versi sudah $Version tetapi pemeriksaan konsistensi gagal."
    }
    Write-Host "Versi sudah $Version; tidak ada perubahan."
    exit 0
}

$oldEsc = [regex]::Escape($oldVersion)

# Directory.Build.props
$text = $propsText
$text = Replace-Required $text ('(<HeePosVersion>\s*)' + $oldEsc + '(\s*</HeePosVersion>)') ('${1}' + $Version + '${2}') 'Directory.Build.props' 'HeePosVersion'
Add-Change 'Directory.Build.props' $propsText $text

# installer/HeePOS.iss
$original = Read-ProjectText 'installer/HeePOS.iss'
$text = Replace-Required $original ('(#define\s+MyAppVersion\s+")' + $oldEsc + '(")') ('${1}' + $Version + '${2}') 'installer/HeePOS.iss' 'MyAppVersion'
Add-Change 'installer/HeePOS.iss' $original $text

# README.md
$original = Read-ProjectText 'README.md'
$text = Replace-Required $original ('!\[Versi ' + $oldEsc + '\]') ('![Versi ' + $Version + ']') 'README.md' 'badge versi'
$text = Replace-Required $text ('versi-' + $oldEsc + '-7c3aed') ('versi-' + $Version + '-7c3aed') 'README.md' 'URL badge versi'
$text = Replace-Required $text ('HeePOS-Setup-' + $oldEsc + '\.exe') ('HeePOS-Setup-' + $Version + '.exe') 'README.md' 'nama installer'
$statusPattern = 'Versi ' + $oldEsc + ' sudah dirilis \([^)]*\)'
if ([regex]::IsMatch($text, $statusPattern)) {
    $text = [regex]::Replace($text, $statusPattern, "Versi $Version sudah dirilis ($ReleaseDate)")
}
Add-Change 'README.md' $original $text

# docs/PENGEMBANGAN.md
$original = Read-ProjectText 'docs/PENGEMBANGAN.md'
$text = Replace-Required $original ('Versi \*\*' + $oldEsc + '\*\*') ('Versi **' + $Version + '**') 'docs/PENGEMBANGAN.md' 'versi dokumentasi'
$text = Replace-Required $text ('HeePOS-Setup-' + $oldEsc + '\.exe') ('HeePOS-Setup-' + $Version + '.exe') 'docs/PENGEMBANGAN.md' 'nama installer'
$text = Replace-Required $text ('("version":\s*")' + $oldEsc + '(")') ('${1}' + $Version + '${2}') 'docs/PENGEMBANGAN.md' 'contoh manifest version'
Add-Change 'docs/PENGEMBANGAN.md' $original $text

# installer/README.md
$original = Read-ProjectText 'installer/README.md'
$text = Replace-Required $original ('HeePOS-Setup-' + $oldEsc + '\.exe') ('HeePOS-Setup-' + $Version + '.exe') 'installer/README.md' 'nama installer'
$text = Replace-Optional $text "Aplikasi versi $oldVersion memeriksa" "Aplikasi versi $Version memeriksa"
$text = Replace-Optional $text "Rilis saat ini $oldVersion dengan" "Rilis saat ini $Version dengan"
$text = Replace-Optional $text "Rilis $oldVersion masih memerlukan" "Rilis $Version masih memerlukan"
Add-Change 'installer/README.md' $original $text

# docs/panduan
foreach ($guide in @('docs/panduan/01-instalasi.md', 'docs/panduan/14-peringatan-smartscreen.md')) {
    $original = Read-ProjectText $guide
    $text = Replace-Required $original ('HeePOS-Setup-' + $oldEsc + '\.exe') ('HeePOS-Setup-' + $Version + '.exe') $guide 'nama installer'
    Add-Change $guide $original $text
}
$original = Read-ProjectText 'docs/panduan/README.md'
$text = Replace-Required $original ('Panduan pemakaian HeePOS ' + $oldEsc) ('Panduan pemakaian HeePOS ' + $Version) 'docs/panduan/README.md' 'versi panduan'
Add-Change 'docs/panduan/README.md' $original $text

# update.example.json
$original = Read-ProjectText 'update.example.json'
$text = Replace-Required $original ('("version":\s*")' + $oldEsc + '(")') ('${1}' + $Version + '${2}') 'update.example.json' 'version'
$text = Replace-Required $text ('("file":\s*"HeePOS-Setup-)' + $oldEsc + '(\.exe")') ('${1}' + $Version + '${2}') 'update.example.json' 'file'
try { $parsed = $text | ConvertFrom-Json } catch { throw "update.example.json tidak valid setelah pembaruan: $($_.Exception.Message)" }
if ($parsed.version -ne $Version -or $parsed.file -ne "HeePOS-Setup-$Version.exe") {
    throw 'update.example.json tidak memuat versi/nama installer yang diharapkan.'
}
Add-Change 'update.example.json' $original $text

# tests/ui defaults
foreach ($uiScript in @('tests/ui/RunUiTest.ps1', 'tests/ui/UiUpgradeTest.ps1')) {
    $original = Read-ProjectText $uiScript
    $text = Replace-Required $original ('(\[string\]\$NewVersion\s*=\s*'')' + $oldEsc + '('')') ('${1}' + $Version + '${2}') $uiScript 'NewVersion'
    $text = Replace-Required $text '(\[string\]\$OldVersion\s*=\s*'')[^'']*('')' ('${1}' + $oldVersion + '${2}') $uiScript 'OldVersion'
    Add-Change $uiScript $original $text
}
$original = Read-ProjectText 'tests/ui/Start-UiSandbox.ps1'
$text = Replace-Required $original ('HeePOS-Setup-' + $oldEsc + '\.exe') ('HeePOS-Setup-' + $Version + '.exe') 'tests/ui/Start-UiSandbox.ps1' 'NewInstaller'
$oldInstallerRegex = [regex]'(?m)^(\s*\[string\]\$OldInstaller\s*=\s*.*HeePOS-Setup-)\d+\.\d+\.\d+(\.exe.*)$'
if ($oldInstallerRegex.IsMatch($text)) {
    $text = $oldInstallerRegex.Replace($text, ('${1}' + $oldVersion + '${2}'), 1)
}
Add-Change 'tests/ui/Start-UiSandbox.ps1' $original $text

# CHANGELOG.md: promosikan bagian "Belum dirilis" menjadi heading versi baru.
$original = Read-ProjectText 'CHANGELOG.md'
$unreleased = [regex]'(?m)^## Belum dirilis[ \t]*(?=\r?$)'
$match = $unreleased.Match($original)
if (-not $match.Success) {
    throw "Bagian '## Belum dirilis' tidak ditemukan di CHANGELOG.md; tambahkan catatan rilis terlebih dahulu."
}
$text = $original.Remove($match.Index, $match.Length).Insert($match.Index, "## [$Version] - $ReleaseDate")
Add-Change 'CHANGELOG.md' $original $text

if ($updated.Count -eq 0) {
    Write-Host "Tidak ada berkas yang berubah untuk versi $Version."
    exit 0
}

$temporaryFiles = New-Object 'System.Collections.Generic.List[string]'
$backupFiles = New-Object 'System.Collections.Generic.List[string]'
$writtenPaths = New-Object 'System.Collections.Generic.List[string]'
$utf8NoBom = [Text.UTF8Encoding]::new($false)
try {
    # Tulis semua salinan sementara lebih dulu; berkas asli baru diganti setelah semuanya siap.
    foreach ($relativePath in $updated.Keys) {
        $fullPath = Get-RootPath $relativePath
        $tempPath = $fullPath + '.bump-' + [Guid]::NewGuid().ToString('N') + '.tmp'
        [IO.File]::WriteAllText($tempPath, $updated[$relativePath], $utf8NoBom)
        $temporaryFiles.Add($tempPath)
    }
    $index = 0
    foreach ($relativePath in @($updated.Keys)) {
        $fullPath = Get-RootPath $relativePath
        $tempPath = $temporaryFiles[$index]
        $backupPath = $fullPath + '.bump-bak-' + [Guid]::NewGuid().ToString('N') + '.tmp'
        [IO.File]::Replace($tempPath, $fullPath, $backupPath)
        $backupFiles.Add($backupPath)
        $writtenPaths.Add($relativePath)
        $index++
    }

    if (-not $SkipConsistencyCheck -and -not (Invoke-ConsistencyCheck)) {
        throw 'Pemeriksaan konsistensi versi gagal setelah pembaruan; perubahan dikembalikan.'
    }
}
catch {
    $failure = $_.Exception.Message
    foreach ($relativePath in $writtenPaths) {
        try {
            [IO.File]::WriteAllText((Get-RootPath $relativePath), $originals[$relativePath], $utf8NoBom)
        }
        catch {
            Write-Warning "Gagal mengembalikan ${relativePath}: $($_.Exception.Message)"
        }
    }
    throw $failure
}
finally {
    foreach ($path in @($temporaryFiles) + @($backupFiles)) {
        try { if ($path -and (Test-Path -LiteralPath $path)) { Remove-Item -LiteralPath $path -Force } } catch { }
    }
}

Write-Host "Versi $oldVersion -> $Version diperbarui pada $($updated.Count) berkas:"
foreach ($relativePath in @($updated.Keys | Sort-Object)) {
    Write-Host "  - $relativePath"
}
if (-not $SkipConsistencyCheck) {
    Write-Host "Konsistensi versi $Version lulus."
}
exit 0
