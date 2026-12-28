# Uji mandiri tools/CheckSecrets.ps1 dengan kredensial sintetis di folder sementara.
param(
    [string]$Root = (Join-Path $PSScriptRoot '..')
)
$ErrorActionPreference = 'Stop'
$checker = Join-Path ([IO.Path]::GetFullPath($Root)) 'tools\CheckSecrets.ps1'
if (-not (Test-Path -LiteralPath $checker -PathType Leaf)) { throw "Skrip tidak ditemukan: $checker" }
$temp = Join-Path ([IO.Path]::GetTempPath()) ('heepos-secret-scan-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp -Force | Out-Null
$failures = 0
function Invoke-Scan([string]$label, [int]$expectedExit, [string]$expectedText = '') {
    $output = & pwsh -NoProfile -File $checker -Root $temp 2>&1
    $code = $LASTEXITCODE
    $text = ($output | ForEach-Object { [string]$_ }) -join "`n"
    if ($code -ne $expectedExit -or ($expectedText -and $text -notmatch $expectedText)) {
        $script:failures++
        Write-Host "FAIL  $label (exit $code, diharapkan $expectedExit)"
        Write-Host $text
    } else {
        Write-Host "PASS  $label"
    }
}
try {
    Set-Content -LiteralPath (Join-Path $temp 'README.md') -Value 'Dokumen contoh biasa tanpa kredensial.' -Encoding UTF8
    Invoke-Scan 'File bersih lulus' 0
    $token = 'ghp' + '_' + ('A' * 36)
    Set-Content -LiteralPath (Join-Path $temp 'config.txt') -Value "token=$token" -Encoding UTF8
    Invoke-Scan 'Token GitHub terdeteksi' 1 'github-token'
    Remove-Item -LiteralPath (Join-Path $temp 'config.txt') -Force
    $key = '-----BEGIN ' + 'PRIVATE KEY-----' + "`n" + ('A' * 64) + "`n" + '-----END ' + 'PRIVATE KEY-----'
    Set-Content -LiteralPath (Join-Path $temp 'kunci.txt') -Value $key -Encoding UTF8
    Invoke-Scan 'Blok private key terdeteksi' 1 'private-key-block'
    Remove-Item -LiteralPath (Join-Path $temp 'kunci.txt') -Force
    Set-Content -LiteralPath (Join-Path $temp 'sertifikat.pfx') -Value 'bukan pfx asli' -Encoding UTF8
    Invoke-Scan 'Nama berkas sertifikat terdeteksi' 1 'nama berkas sensitif'
}
finally {
    try { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue } catch { }
}
if ($failures -gt 0) {
    Write-Host "$failures uji pemindai rahasia gagal."
    exit 1
}
Write-Host 'Semua uji pemindai rahasia lulus.'
exit 0
