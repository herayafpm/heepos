# Membuat pasangan kunci RSA-PSS 3072-bit baru untuk rotasi manifest pembaruan.
# Kunci privat wajib berada di luar folder repo; opsi -AppendPublicKey menambahkan
# blok PUBLIC KEY baru ke resource update-public.pem (kunci lama tetap dipertahankan).
param(
    [Parameter(Mandatory = $true)][string]$PrivateKeyPath,
    [switch]$AppendPublicKey,
    [string]$PublicKeyResource = (Join-Path $PSScriptRoot '..\src\HeePOS\Resources\update-public.pem')
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$privatePath = [IO.Path]::GetFullPath($PrivateKeyPath)
$rootWithSeparator = $root.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
if ($privatePath.StartsWith($rootWithSeparator, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Kunci privat baru tidak boleh disimpan di dalam folder repo: $privatePath"
}
if (Test-Path -LiteralPath $privatePath) {
    throw "Berkas kunci privat sudah ada dan tidak akan ditimpa: $privatePath"
}
$directory = Split-Path -Parent $privatePath
if ($directory) { New-Item -ItemType Directory -Force -Path $directory | Out-Null }

$rsa = [Security.Cryptography.RSA]::Create(3072)
try {
    $privatePem = $rsa.ExportPkcs8PrivateKeyPem()
    $publicPem = $rsa.ExportSubjectPublicKeyInfoPem().Trim()
} finally { $rsa.Dispose() }

[IO.File]::WriteAllText($privatePath, $privatePem, [Text.UTF8Encoding]::new($false))
try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    & icacls.exe $privatePath /inheritance:r /grant:r "${identity}:(F)" | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Warning "ACL kunci privat tidak dapat dibatasi otomatis (exit $LASTEXITCODE)." }
}
catch { Write-Warning "ACL kunci privat tidak dapat dibatasi: $($_.Exception.Message)" }

$fingerprint = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
    [Text.Encoding]::UTF8.GetBytes($publicPem))).ToLowerInvariant()
Write-Host "Kunci privat baru dibuat: $privatePath"
Write-Host "Fingerprint public key (SHA256): $fingerprint"
Write-Host 'Cadangkan kunci privat ini ke penyimpanan terenkripsi terpisah SEBELUM dipakai untuk rilis.'

if ($AppendPublicKey) {
    $resourcePath = [IO.Path]::GetFullPath($PublicKeyResource)
    if (-not (Test-Path -LiteralPath $resourcePath -PathType Leaf)) {
        throw "Resource public key tidak ditemukan: $resourcePath"
    }
    $existing = [IO.File]::ReadAllText($resourcePath)
    $pattern = '-----BEGIN PUBLIC KEY-----.*?-----END PUBLIC KEY-----'
    $blocks = @([regex]::Matches($existing, $pattern, [Text.RegularExpressions.RegexOptions]::Singleline) |
        ForEach-Object { $_.Value.Trim() })
    if ($blocks -contains $publicPem) {
        Write-Host 'Public key baru sudah ada di resource; tidak ada perubahan.'
    }
    else {
        $updated = ($existing.TrimEnd() + "`n" + $publicPem + "`n")
        [IO.File]::WriteAllText($resourcePath, $updated, [Text.UTF8Encoding]::new($false))
        Write-Host "Public key baru ditambahkan ke: $resourcePath"
    }
    Write-Host 'Langkah rotasi: tanda tangani rilis transisi dengan HEEPOS_UPDATE_KEY (kunci lama) dan HEEPOS_UPDATE_KEY_NEXT (kunci baru), lalu rilis.'
}