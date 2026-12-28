# Uji mandiri tools/CheckCoverage.ps1 memakai laporan Cobertura sintetis.
param(
    [string]$Root = (Join-Path $PSScriptRoot '..')
)
$ErrorActionPreference = 'Stop'
$checker = Join-Path ([IO.Path]::GetFullPath($Root)) 'tools\CheckCoverage.ps1'
if (-not (Test-Path -LiteralPath $checker -PathType Leaf)) { throw "Skrip tidak ditemukan: $checker" }
$temp = Join-Path ([IO.Path]::GetTempPath()) ('heepos-coverage-selftest-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp -Force | Out-Null
function New-Report([string]$name, [string]$line, [string]$branch) {
    $path = Join-Path $temp $name
    New-Item -ItemType Directory -Path $path -Force | Out-Null
    $file = Join-Path $path 'coverage.cobertura.xml'
    @"
<?xml version="1.0" encoding="utf-8"?>
<coverage line-rate="$line" branch-rate="$branch" version="1.9" timestamp="0">
  <packages />
</coverage>
"@ | Set-Content -LiteralPath $file -Encoding utf8
    return $path
}
$failures = 0
function Invoke-Check([string]$label, [string[]]$arguments, [int]$expectedExit) {
    $output = & pwsh -NoProfile -File $checker @arguments 2>&1
    $code = $LASTEXITCODE
    if ($code -ne $expectedExit) {
        $script:failures++
        Write-Host "FAIL  $label (exit $code, diharapkan $expectedExit)"
        $output | ForEach-Object { Write-Host "  $_" }
    } else {
        Write-Host "PASS  $label"
    }
}
try {
    $pass = New-Report 'pass' '0.55' '0.40'
    $lowLine = New-Report 'low-line' '0.40' '0.45'
    $lowBranch = New-Report 'low-branch' '0.60' '0.20'
    $missing = Join-Path $temp 'missing'
    Invoke-Check 'Cakupan di atas ambang lulus' @('-ResultsDirectory', $pass, '-MinLine', '50', '-MinBranch', '38') 0
    Invoke-Check 'Cakupan baris di bawah ambang gagal' @('-ResultsDirectory', $lowLine, '-MinLine', '50', '-MinBranch', '38') 1
    Invoke-Check 'Cakupan cabang di bawah ambang gagal' @('-ResultsDirectory', $lowBranch, '-MinLine', '50', '-MinBranch', '38') 1
    Invoke-Check 'Folder tanpa laporan gagal' @('-ResultsDirectory', $missing) 1
}
finally {
    try { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue } catch { }
}
if ($failures -gt 0) {
    Write-Host "$failures uji pemeriksa coverage gagal."
    exit 1
}
Write-Host 'Semua uji pemeriksa coverage lulus.'
exit 0
