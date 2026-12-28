# Memeriksa ambang cakupan baris dan cabang dari laporan Cobertura.
param(
    [string]$CoverageFile = '',
    [string]$ResultsDirectory = '',
    [double]$MinLine = 50,
    [double]$MinBranch = 38
)
$ErrorActionPreference = 'Stop'

if (-not $CoverageFile) {
    if (-not $ResultsDirectory) {
        throw 'Berikan -CoverageFile atau -ResultsDirectory.'
    }
    if (-not (Test-Path -LiteralPath $ResultsDirectory -PathType Container)) {
        throw "Folder hasil coverage tidak ditemukan: $ResultsDirectory"
    }
    $found = Get-ChildItem -LiteralPath $ResultsDirectory -Recurse -File -Filter 'coverage.cobertura.xml' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if (-not $found) { throw "Berkas coverage.cobertura.xml tidak ditemukan di $ResultsDirectory." }
    $CoverageFile = $found.FullName
}
$CoverageFile = [IO.Path]::GetFullPath($CoverageFile)
if (-not (Test-Path -LiteralPath $CoverageFile -PathType Leaf)) {
    throw "Berkas coverage tidak ditemukan: $CoverageFile"
}
if ($MinLine -lt 0 -or $MinLine -gt 100 -or $MinBranch -lt 0 -or $MinBranch -gt 100) {
    throw 'Ambang coverage harus 0-100.'
}

[xml]$xml = [IO.File]::ReadAllText($CoverageFile)
$coverage = $xml.coverage
if (-not $coverage) { throw 'Format Cobertura tidak valid: elemen coverage tidak ada.' }
$lineRate = [double]::Parse([string]$coverage.'line-rate', [Globalization.CultureInfo]::InvariantCulture)
$branchRate = [double]::Parse([string]$coverage.'branch-rate', [Globalization.CultureInfo]::InvariantCulture)
$line = [math]::Round($lineRate * 100, 2)
$branch = [math]::Round($branchRate * 100, 2)
Write-Host ("Cakupan unit test: baris {0}% (minimal {1}%), cabang {2}% (minimal {3}%)" -f $line, $MinLine, $branch, $MinBranch)
if ($env:GITHUB_STEP_SUMMARY) {
    "- Ambang coverage: baris $line% >= $MinLine%, cabang $branch% >= $MinBranch%" |
        Out-File -FilePath $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8
}
$failed = $false
if ($line -lt $MinLine) { Write-Host "FAIL  Cakupan baris $line% di bawah ambang $MinLine%."; $failed = $true }
if ($branch -lt $MinBranch) { Write-Host "FAIL  Cakupan cabang $branch% di bawah ambang $MinBranch%."; $failed = $true }
if ($failed) { exit 1 }
Write-Host 'PASS  Ambang cakupan terpenuhi.'
exit 0
