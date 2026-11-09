# Alat bantuan pembuat aplikasi (versi PowerShell 7).
# Berguna jika Smart App Control memblokir PosSupportTool.exe yang belum ditandatangani.
#
# Contoh:
#   pwsh -File tools/SupportTool.ps1 -Command init
#   pwsh -File tools/SupportTool.ps1 -Command issue -Request "<kode permintaan>"

param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("init", "issue")]
    [string]$Command,

    [string]$KeyDir = (Join-Path $PSScriptRoot "SupportKey"),

    [string]$Request,

    [int]$Hours = 24
)

$ErrorActionPreference = "Stop"

function ConvertTo-Base64Url([byte[]]$Bytes) {
    return [Convert]::ToBase64String($Bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

function ConvertFrom-Base64Url([string]$Text) {
    $s = $Text.Replace('-', '+').Replace('_', '/')
    switch ($s.Length % 4) {
        2 { $s += '==' }
        3 { $s += '=' }
    }
    [byte[]]$bytes = [Convert]::FromBase64String($s)
    return ,$bytes
}

if ($Command -eq "init") {
    New-Item -ItemType Directory -Force -Path $KeyDir | Out-Null
    $rsa = [System.Security.Cryptography.RSA]::Create(2048)
    $privatePath = Join-Path $KeyDir "support-key.private.pem"
    $publicPath = Join-Path $KeyDir "support-public.pem"
    [System.IO.File]::WriteAllText($privatePath, $rsa.ExportPkcs8PrivateKeyPem())
    [System.IO.File]::WriteAllText($publicPath, $rsa.ExportSubjectPublicKeyInfoPem())
    $rsa.Dispose()
    Write-Host "Kunci dibuat:"
    Write-Host "  Privat : $privatePath"
    Write-Host "  Publik : $publicPath"
    Write-Host ""
    Write-Host "Salin support-public.pem ke folder Resources aplikasi."
    Write-Host "JANGAN pernah membagikan kunci privat."
    exit 0
}

if (-not $Request) { throw "Parameter -Request wajib diisi untuk perintah issue." }

$privateKeyPath = Join-Path $KeyDir "support-key.private.pem"
if (-not (Test-Path $privateKeyPath)) { throw "Kunci privat tidak ditemukan: $privateKeyPath" }

$requestBytes = ConvertFrom-Base64Url $Request.Trim()
$requestJson = [System.Text.Encoding]::UTF8.GetString($requestBytes)
$requestDoc = [System.Text.Json.JsonDocument]::Parse($requestJson)
$installId = $requestDoc.RootElement.GetProperty("installId").GetString()
$nonce = $requestDoc.RootElement.GetProperty("nonce").GetString()
if (-not $installId -or -not $nonce) { throw "Kode permintaan tidak memuat data instalasi." }

$exp = [DateTimeOffset]::UtcNow.AddHours([Math]::Clamp($Hours, 1, 168)).ToUnixTimeSeconds()
$payload = [ordered]@{ installId = $installId; nonce = $nonce; exp = $exp }
$payloadBytes = [System.Text.Encoding]::UTF8.GetBytes(($payload | ConvertTo-Json -Compress))

$rsa = [System.Security.Cryptography.RSA]::Create()
$rsa.ImportFromPem([System.IO.File]::ReadAllText($privateKeyPath))
$signature = $rsa.SignData($payloadBytes, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
    [System.Security.Cryptography.RSASignaturePadding]::Pss)
$rsa.Dispose()

$token = (ConvertTo-Base64Url $payloadBytes) + "." + (ConvertTo-Base64Url $signature)
Write-Host ""
Write-Host "TOKEN RESET (kirimkan ke pemilik):"
Write-Host ""
Write-Host $token
Write-Host ""
