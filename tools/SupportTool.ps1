# Alat bantuan pembuat aplikasi (versi PowerShell 7).
# Berguna jika Smart App Control memblokir PosSupportTool.exe yang belum ditandatangani.
# Kunci privat wajib disimpan di luar folder repo, mis. %APPDATA%\HeePOS\SupportKey.
#
# Contoh:
#   pwsh -File tools/SupportTool.ps1 -Command init -KeyDir "$env:APPDATA\HeePOS\SupportKey"
#   pwsh -File tools/SupportTool.ps1 -Command issue -KeyDir "$env:APPDATA\HeePOS\SupportKey" -Request "<kode permintaan>"

param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("init", "issue")]
    [string]$Command,

    [string]$KeyDir = (Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::ApplicationData)) "HeePOS\SupportKey"),

    [string]$Request,

    [int]$Hours = 24
)

$ErrorActionPreference = "Stop"
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\', '/')

function Resolve-KeyDirectory([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { throw "Folder kunci wajib diisi." }
    return [IO.Path]::GetFullPath($Path)
}

function Test-InsideRepository([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    $separator = [IO.Path]::DirectorySeparatorChar
    if ($full.Equals($repoRoot, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    return $full.StartsWith($repoRoot + $separator, [StringComparison]::OrdinalIgnoreCase)
}

function Restrict-PrivateKeyAcl([string]$Path) {
    try {
        $identity = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
        & icacls.exe $Path /inheritance:r /grant:r "${identity}:(F)" | Out-Null
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "ACL kunci privat tidak dapat dibatasi otomatis (exit $LASTEXITCODE)."
        }
    }
    catch {
        Write-Warning "ACL kunci privat tidak dapat dibatasi: $($_.Exception.Message)"
    }
}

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
    $resolvedKeyDir = Resolve-KeyDirectory $KeyDir
    if (Test-InsideRepository $resolvedKeyDir) {
        throw "Folder kunci privat tidak boleh berada di dalam folder repo: $resolvedKeyDir"
    }
    $privatePath = Join-Path $resolvedKeyDir "support-key.private.pem"
    $publicPath = Join-Path $resolvedKeyDir "support-public.pem"
    if ((Test-Path -LiteralPath $privatePath) -or (Test-Path -LiteralPath $publicPath)) {
        throw "Kunci sudah ada dan tidak akan ditimpa: $resolvedKeyDir"
    }
    New-Item -ItemType Directory -Force -Path $resolvedKeyDir | Out-Null
    $rsa = [System.Security.Cryptography.RSA]::Create(2048)
    try {
        $privatePem = $rsa.ExportPkcs8PrivateKeyPem()
        $publicPem = $rsa.ExportSubjectPublicKeyInfoPem()
    }
    finally { $rsa.Dispose() }
    $utf8 = [Text.UTF8Encoding]::new($false)
    $privateStream = [IO.File]::Open($privatePath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $bytes = $utf8.GetBytes($privatePem)
        $privateStream.Write($bytes, 0, $bytes.Length)
    }
    finally { $privateStream.Dispose() }
    Restrict-PrivateKeyAcl $privatePath
    $publicStream = [IO.File]::Open($publicPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $bytes = $utf8.GetBytes($publicPem)
        $publicStream.Write($bytes, 0, $bytes.Length)
    }
    finally { $publicStream.Dispose() }
    Write-Host "Kunci dibuat:"
    Write-Host "  Privat : $privatePath"
    Write-Host "  Publik : $publicPath"
    Write-Host ""
    Write-Host "Salin support-public.pem ke folder Resources aplikasi."
    Write-Host "JANGAN pernah membagikan atau menyimpan kunci privat di folder repo."
    Write-Host "Cadangkan kunci privat ke penyimpanan terenkripsi terpisah."
    exit 0
}

if (-not $Request) { throw "Parameter -Request wajib diisi untuk perintah issue." }

$resolvedKeyDir = Resolve-KeyDirectory $KeyDir
if (Test-InsideRepository $resolvedKeyDir) {
    throw "Folder kunci privat tidak boleh berada di dalam folder repo: $resolvedKeyDir"
}
$privateKeyPath = Join-Path $resolvedKeyDir "support-key.private.pem"
if (-not (Test-Path -LiteralPath $privateKeyPath)) { throw "Kunci privat tidak ditemukan: $privateKeyPath" }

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
try {
    $rsa.ImportFromPem([System.IO.File]::ReadAllText($privateKeyPath))
    $signature = $rsa.SignData($payloadBytes, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.RSASignaturePadding]::Pss)
}
finally { $rsa.Dispose() }

$token = (ConvertTo-Base64Url $payloadBytes) + "." + (ConvertTo-Base64Url $signature)
Write-Host ""
Write-Host "TOKEN RESET (kirimkan ke pemilik):"
Write-Host ""
Write-Host $token
Write-Host ""
