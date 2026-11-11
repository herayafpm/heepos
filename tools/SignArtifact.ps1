[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, ValueFromRemainingArguments = $true)]
    [string[]]$Files,
    [string]$Description = 'HeePOS'
)

$ErrorActionPreference = 'Stop'

function Resolve-SignTool {
    if (-not [string]::IsNullOrWhiteSpace($env:HEEPOS_SIGNTOOL)) {
        if (-not (Test-Path -LiteralPath $env:HEEPOS_SIGNTOOL)) {
            throw "HEEPOS_SIGNTOOL tidak ditemukan: $env:HEEPOS_SIGNTOOL"
        }
        return $env:HEEPOS_SIGNTOOL
    }
    $command = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }

    $roots = @()
    if (-not [string]::IsNullOrWhiteSpace(${env:ProgramFiles(x86)})) {
        $roots += Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ProgramFiles)) {
        $roots += Join-Path $env:ProgramFiles 'Windows Kits\10\bin'
    }
    foreach ($root in $roots) {
        if ([string]::IsNullOrWhiteSpace($root) -or -not (Test-Path -LiteralPath $root)) { continue }
        $candidate = Get-ChildItem -LiteralPath $root -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($candidate) { return $candidate.FullName }
    }
    return $null
}

function Resolve-Certificate {
    if (-not [string]::IsNullOrWhiteSpace($pfx)) {
        if (-not (Test-Path -LiteralPath $pfx)) { throw "Sertifikat PFX tidak ditemukan: $pfx" }
        $password = $env:HEEPOS_SIGN_PFX_PASSWORD
        if ([string]::IsNullOrEmpty($password)) {
            return New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($pfx)
        }
        $secure = ConvertTo-SecureString $password -AsPlainText -Force
        return New-Object System.Security.Cryptography.X509Certificates.X509Certificate2(
            $pfx, $secure, [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable)
    }

    $location = 'CurrentUser'
    if ($env:HEEPOS_SIGN_MACHINE -eq 'true') { $location = 'LocalMachine' }
    $path = "Cert:\$location\$store"
    $wanted = ($thumbprint -replace '\s', '')
    $cert = Get-ChildItem -Path $path -CodeSigningCert -ErrorAction SilentlyContinue |
        Where-Object { $_.Thumbprint -eq $wanted } |
        Select-Object -First 1
    if (-not $cert) {
        throw "Sertifikat code signing dengan thumbprint $wanted tidak ditemukan di $path."
    }
    return $cert
}

$pfx = $env:HEEPOS_SIGN_PFX
$thumbprint = $env:HEEPOS_SIGN_CERT_SHA1
if ([string]::IsNullOrWhiteSpace($pfx) -and [string]::IsNullOrWhiteSpace($thumbprint)) {
    Write-Warning "Code signing dilewati: set HEEPOS_SIGN_PFX (+ HEEPOS_SIGN_PFX_PASSWORD) atau HEEPOS_SIGN_CERT_SHA1."
    exit 0
}
if (-not [string]::IsNullOrWhiteSpace($pfx) -and -not (Test-Path -LiteralPath $pfx)) {
    throw "Sertifikat PFX tidak ditemukan: $pfx"
}

$timestamp = $env:HEEPOS_SIGN_TIMESTAMP
if ([string]::IsNullOrWhiteSpace($timestamp)) { $timestamp = 'http://timestamp.digicert.com' }
$store = $env:HEEPOS_SIGN_STORE
if ([string]::IsNullOrWhiteSpace($store)) { $store = 'My' }
$signtool = Resolve-SignTool

foreach ($file in $Files) {
    if (-not (Test-Path -LiteralPath $file)) { throw "File untuk ditandatangani tidak ditemukan: $file" }
    $fullPath = (Resolve-Path -LiteralPath $file).Path

    if ($signtool) {
        $arguments = @('sign', '/fd', 'SHA256', '/v')
        if ($timestamp -ne 'none') { $arguments += @('/td', 'SHA256', '/tr', $timestamp) }
        if (-not [string]::IsNullOrWhiteSpace($pfx)) {
            $arguments += @('/f', $pfx)
            if (-not [string]::IsNullOrEmpty($env:HEEPOS_SIGN_PFX_PASSWORD)) {
                $arguments += @('/p', $env:HEEPOS_SIGN_PFX_PASSWORD)
            }
        }
        else {
            $arguments += @('/sha1', $thumbprint, '/s', $store)
            if ($env:HEEPOS_SIGN_MACHINE -eq 'true') { $arguments += '/sm' }
        }
        $arguments += $fullPath

        Write-Host "Menandatangani ${Description} dengan signtool: $fullPath"
        & $signtool @arguments
        if ($LASTEXITCODE -ne 0) {
            throw "signtool gagal menandatangani $fullPath (kode $LASTEXITCODE)."
        }
    }
    else {
        $certificate = Resolve-Certificate
        $parameters = @{
            FilePath = $fullPath
            Certificate = $certificate
            HashAlgorithm = 'SHA256'
            Force = $true
        }
        if ($timestamp -ne 'none') { $parameters.TimestampServer = $timestamp }

        Write-Host "Menandatangani ${Description} dengan Set-AuthenticodeSignature: $fullPath"
        $signature = Set-AuthenticodeSignature @parameters
        if ($signature.Status -in @('NotSigned', 'HashMismatch', 'NotSupportedFileFormat')) {
            throw "Tanda tangan Authenticode gagal untuk $fullPath (status $($signature.Status))."
        }
        Write-Host "Status Authenticode: $($signature.Status)"
        if ($signature.Status -ne 'Valid') {
            Write-Warning "Tanda tangan tertanam, tetapi status kepercayaan $($signature.Status). Pasang rantai sertifikat di komputer target."
        }
    }

    if ($env:HEEPOS_SIGN_VERIFY -eq 'true') {
        $verification = Get-AuthenticodeSignature -LiteralPath $fullPath
        if ($verification.Status -in @('NotSigned', 'HashMismatch')) {
            throw "Verifikasi Authenticode gagal: $fullPath ($($verification.Status))"
        }
        Write-Host "Verifikasi Authenticode: $($verification.Status)"
    }
}

exit 0
