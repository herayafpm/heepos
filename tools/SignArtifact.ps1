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

$pfx = $env:HEEPOS_SIGN_PFX
$thumbprint = $env:HEEPOS_SIGN_CERT_SHA1
if ([string]::IsNullOrWhiteSpace($pfx) -and [string]::IsNullOrWhiteSpace($thumbprint)) {
    Write-Warning "Code signing dilewati: set HEEPOS_SIGN_PFX (+ HEEPOS_SIGN_PFX_PASSWORD) atau HEEPOS_SIGN_CERT_SHA1."
    exit 0
}
if (-not [string]::IsNullOrWhiteSpace($pfx) -and -not (Test-Path -LiteralPath $pfx)) {
    throw "Sertifikat PFX tidak ditemukan: $pfx"
}

$signtool = Resolve-SignTool
if (-not $signtool) {
    throw 'signtool.exe tidak ditemukan. Pasang Windows SDK atau set HEEPOS_SIGNTOOL.'
}

$timestamp = $env:HEEPOS_SIGN_TIMESTAMP
if ([string]::IsNullOrWhiteSpace($timestamp)) { $timestamp = 'http://timestamp.digicert.com' }
$store = $env:HEEPOS_SIGN_STORE
if ([string]::IsNullOrWhiteSpace($store)) { $store = 'My' }

foreach ($file in $Files) {
    if (-not (Test-Path -LiteralPath $file)) { throw "File untuk ditandatangani tidak ditemukan: $file" }
    $fullPath = (Resolve-Path -LiteralPath $file).Path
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

    Write-Host "Menandatangani ${Description}: $fullPath"
    & $signtool @arguments
    if ($LASTEXITCODE -ne 0) {
        throw "signtool gagal menandatangani $fullPath (kode $LASTEXITCODE)."
    }

    if ($env:HEEPOS_SIGN_VERIFY -eq 'true') {
        & $signtool verify /pa /v $fullPath
        if ($LASTEXITCODE -ne 0) { throw "Verifikasi Authenticode gagal: $fullPath" }
    }
}

exit 0
