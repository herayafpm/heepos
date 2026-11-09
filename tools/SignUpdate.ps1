param(
    [Parameter(Mandatory = $true)][string]$Installer,
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Notes = "",
    [string]$KeyPath = (Join-Path $PSScriptRoot "UpdateKey\update-key.private.pem"),
    [string]$OutputFolder = (Split-Path -Parent $Installer)
)
$ErrorActionPreference = "Stop"
if (-not (Test-Path -LiteralPath $Installer -PathType Leaf)) { throw "Installer tidak ditemukan." }
if (-not (Test-Path -LiteralPath $KeyPath -PathType Leaf)) { throw "Kunci privat pembaruan tidak ditemukan." }
[version]::Parse($Version) | Out-Null
$fileName = [IO.Path]::GetFileName($Installer)
if ([IO.Path]::GetExtension($fileName) -ne '.exe') { throw "Paket harus berupa installer .exe." }
New-Item -ItemType Directory -Path $OutputFolder -Force | Out-Null
if ([IO.Path]::GetFullPath((Join-Path $OutputFolder $fileName)) -ne [IO.Path]::GetFullPath($Installer)) {
    Copy-Item -LiteralPath $Installer -Destination (Join-Path $OutputFolder $fileName)
}
$manifest = [ordered]@{version=$Version;file=$fileName;sha256=(Get-FileHash -LiteralPath $Installer -Algorithm SHA256).Hash.ToLowerInvariant();notes=$Notes}
$payload = [Text.Encoding]::UTF8.GetBytes(($manifest | ConvertTo-Json))
$rsa = [Security.Cryptography.RSA]::Create()
try {
    $rsa.ImportFromPem([IO.File]::ReadAllText($KeyPath))
    $signature = $rsa.SignData($payload,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pss)
    [IO.File]::WriteAllBytes((Join-Path $OutputFolder 'update.json'),$payload)
    [IO.File]::WriteAllText((Join-Path $OutputFolder 'update.json.sig'),[Convert]::ToBase64String($signature))
} finally { $rsa.Dispose() }
Write-Host "Manifest dan tanda tangan pembaruan dibuat di $OutputFolder"
