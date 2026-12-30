# Memeriksa kustodian kunci privat pembaruan: berada di luar repo, cocok dengan
# public key yang tertanam di aplikasi, dan memberi peringatan bila ACL belum ketat
# atau kunci lama yang sudah dipensiunkan masih ada.
param(
    [string]$PrivateKeyPath = $env:HEEPOS_UPDATE_KEY,
    [string]$PublicKeyResource = (Join-Path $PSScriptRoot '..\src\HeePOS\Resources\update-public.pem')
)
$ErrorActionPreference = 'Stop'

function Fail([string]$Message) { throw $Message }
function Expect([bool]$Condition, [string]$Message) {
    if (-not $Condition) { Fail "Pemeriksaan kustodian kunci gagal: $Message" }
    Write-Host "PASS  $Message"
}

if ([string]::IsNullOrWhiteSpace($PrivateKeyPath)) {
    Fail 'Atur -PrivateKeyPath atau HEEPOS_UPDATE_KEY ke kunci privat pembaruan di luar repo.'
}
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$privatePath = [IO.Path]::GetFullPath($PrivateKeyPath)
$rootWithSeparator = $root.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
Expect (-not $privatePath.StartsWith($rootWithSeparator, [StringComparison]::OrdinalIgnoreCase)) `
    'Kunci privat pembaruan berada di luar folder repo'
Expect (Test-Path -LiteralPath $privatePath -PathType Leaf) 'Berkas kunci privat pembaruan ditemukan'

$resourcePath = [IO.Path]::GetFullPath($PublicKeyResource)
Expect (Test-Path -LiteralPath $resourcePath -PathType Leaf) 'Resource public key ditemukan'
$blocks = @([regex]::Matches([IO.File]::ReadAllText($resourcePath), '-----BEGIN PUBLIC KEY-----.*?-----END PUBLIC KEY-----',
    [Text.RegularExpressions.RegexOptions]::Singleline) | ForEach-Object { $_.Value.Trim() })
Expect ($blocks.Count -ge 1) 'Resource memuat minimal satu public key'

$rsa = [Security.Cryptography.RSA]::Create()
try {
    $rsa.ImportFromPem([IO.File]::ReadAllText($privatePath))
    $publicPem = $rsa.ExportSubjectPublicKeyInfoPem().Trim()
}
finally { $rsa.Dispose() }

$normalize = { param([string]$pem) ($pem -replace "`r`n", "`n").Trim() }
$fingerprint = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
    [Text.Encoding]::UTF8.GetBytes((& $normalize $publicPem)))).ToLowerInvariant()
$matches = @($blocks | Where-Object {
    $candidate = & $normalize $_
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
        [Text.Encoding]::UTF8.GetBytes($candidate))).ToLowerInvariant() -eq $fingerprint
})
Expect ($matches.Count -ge 1) "Public key kunci privat cocok dengan resource (fingerprint $fingerprint)"
Write-Host "Fingerprint public key (SHA256): $fingerprint"

if ($blocks.Count -gt 1) {
    Write-Warning 'Resource masih memuat lebih dari satu public key (kemungkinan masa transisi rotasi).'
}
$acl = Get-Acl -LiteralPath $privatePath
if (-not $acl.AreAccessRulesProtected) {
    Write-Warning "ACL kunci privat belum mematikan pewarisan. Batasi ke pengguna saat ini: icacls `"$privatePath`" /inheritance:r /grant:r `"$env:USERNAME`":(F)"
}
$oldKey = Join-Path $root 'tools\UpdateKey\update-key.private.pem'
if (Test-Path -LiteralPath $oldKey -PathType Leaf) {
    Write-Warning "Kunci privat pembaruan lama masih ada di $oldKey dan sudah dipensiunkan; hapus/arsipkan terenkripsi setelah cadangan kunci baru dipastikan aman."
}
Write-Host 'Pemeriksaan kustodian kunci selesai. Pastikan cadangan terenkripsi kunci privat disimpan di media/lokasi terpisah.'
