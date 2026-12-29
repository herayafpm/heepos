param(
    [Parameter(Mandatory = $true)][string]$Installer,
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Notes = "",
    [string]$KeyPath = "",
    [string]$SecondaryKeyPath = "",
    [string]$OutputFolder = (Split-Path -Parent $Installer)
)
$ErrorActionPreference = "Stop"

function Resolve-KeyPath([string]$Explicit, [string]$EnvironmentVariable, [string]$Default) {
    if (-not [string]::IsNullOrWhiteSpace($Explicit)) { return $Explicit }
    $fromEnvironment = [Environment]::GetEnvironmentVariable($EnvironmentVariable)
    if (-not [string]::IsNullOrWhiteSpace($fromEnvironment)) { return $fromEnvironment }
    return $Default
}

function Get-SignatureBase64([byte[]]$Payload, [string]$Path) {
    $rsa = [Security.Cryptography.RSA]::Create()
    try {
        $rsa.ImportFromPem([IO.File]::ReadAllText($Path))
        $signature = $rsa.SignData($Payload, [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.RSASignaturePadding]::Pss)
        return [Convert]::ToBase64String($signature)
    }
    finally { $rsa.Dispose() }
}

if (-not (Test-Path -LiteralPath $Installer -PathType Leaf)) { throw "Installer tidak ditemukan." }
$primaryPath = Resolve-KeyPath $KeyPath 'HEEPOS_UPDATE_KEY' (Join-Path $PSScriptRoot "UpdateKey\update-key.private.pem")
$secondaryPath = Resolve-KeyPath $SecondaryKeyPath 'HEEPOS_UPDATE_KEY_NEXT' ''
if (-not (Test-Path -LiteralPath $primaryPath -PathType Leaf)) {
    throw "Kunci privat pembaruan tidak ditemukan: $primaryPath. Atur HEEPOS_UPDATE_KEY atau sediakan tools/UpdateKey/update-key.private.pem."
}
if ($secondaryPath -and -not (Test-Path -LiteralPath $secondaryPath -PathType Leaf)) {
    throw "Kunci privat pembaruan tambahan tidak ditemukan: $secondaryPath"
}
[version]::Parse($Version) | Out-Null
$fileName = [IO.Path]::GetFileName($Installer)
if ([IO.Path]::GetExtension($fileName) -ne '.exe') { throw "Paket harus berupa installer .exe." }
New-Item -ItemType Directory -Path $OutputFolder -Force | Out-Null
if ([IO.Path]::GetFullPath((Join-Path $OutputFolder $fileName)) -ne [IO.Path]::GetFullPath($Installer)) {
    Copy-Item -LiteralPath $Installer -Destination (Join-Path $OutputFolder $fileName)
}
$manifest = [ordered]@{
    version = $Version
    file = $fileName
    sha256 = (Get-FileHash -LiteralPath $Installer -Algorithm SHA256).Hash.ToLowerInvariant()
    notes = $Notes
}
$payload = [Text.Encoding]::UTF8.GetBytes(($manifest | ConvertTo-Json))
[IO.File]::WriteAllBytes((Join-Path $OutputFolder 'update.json'), $payload)
[IO.File]::WriteAllText((Join-Path $OutputFolder 'update.json.sig'), (Get-SignatureBase64 $payload $primaryPath))
$sig2Path = Join-Path $OutputFolder 'update.json.sig2'
$sameKey = $secondaryPath -and
    [string]::Equals([IO.Path]::GetFullPath($secondaryPath), [IO.Path]::GetFullPath($primaryPath), [StringComparison]::OrdinalIgnoreCase)
if ($secondaryPath -and -not $sameKey) {
    [IO.File]::WriteAllText($sig2Path, (Get-SignatureBase64 $payload $secondaryPath))
    Write-Host "Manifest dan tanda tangan pembaruan (utama + tambahan) dibuat di $OutputFolder"
}
else {
    if (Test-Path -LiteralPath $sig2Path) { Remove-Item -LiteralPath $sig2Path -Force }
    Write-Host "Manifest dan tanda tangan pembaruan dibuat di $OutputFolder"
}
