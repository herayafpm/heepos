# Uji mandiri penandatanganan manifest pembaruan dengan dua kunci (transisi rotasi)
# dan override path kunci lewat HEEPOS_UPDATE_KEY / HEEPOS_UPDATE_KEY_NEXT.
param(
    [switch]$KeepTemp
)
$ErrorActionPreference = 'Stop'

function Expect([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw "Uji rotasi kunci gagal: $Message" }
    Write-Host "PASS  $Message"
}

function New-TestKey([string]$Path) {
    $rsa = [Security.Cryptography.RSA]::Create(2048)
    try {
        [IO.File]::WriteAllText($Path, $rsa.ExportPkcs8PrivateKeyPem(), [Text.UTF8Encoding]::new($false))
        return $rsa.ExportSubjectPublicKeyInfoPem()
    }
    finally { $rsa.Dispose() }
}

function Test-Signature([string]$PublicKeyPem, [byte[]]$Payload, [string]$SignatureBase64) {
    $rsa = [Security.Cryptography.RSA]::Create()
    try {
        $rsa.ImportFromPem($PublicKeyPem)
        return $rsa.VerifyData($Payload, [Convert]::FromBase64String($SignatureBase64),
            [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pss)
    }
    finally { $rsa.Dispose() }
}

$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$signScript = Join-Path $root 'tools\SignUpdate.ps1'
$hostExe = (Get-Process -Id $PID).Path
$temp = Join-Path ([IO.Path]::GetTempPath()) ('heepos-key-rotation-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp -Force | Out-Null
$previousPrimary = [Environment]::GetEnvironmentVariable('HEEPOS_UPDATE_KEY')
$previousSecondary = [Environment]::GetEnvironmentVariable('HEEPOS_UPDATE_KEY_NEXT')
try {
    $key1 = Join-Path $temp 'old.private.pem'
    $key2 = Join-Path $temp 'new.private.pem'
    $pub1 = New-TestKey $key1
    $pub2 = New-TestKey $key2
    $installer = Join-Path $temp 'HeePOS-Setup-9.9.9.exe'
    [IO.File]::WriteAllBytes($installer, [Text.Encoding]::UTF8.GetBytes('synthetic installer for signing test'))
    $output = Join-Path $temp 'package'
    New-Item -ItemType Directory -Path $output -Force | Out-Null

    & $hostExe -NoProfile -ExecutionPolicy Bypass -File $signScript `
        -Installer $installer -Version 9.9.9 -Notes 'uji transisi' `
        -KeyPath $key1 -SecondaryKeyPath $key2 -OutputFolder $output | Out-Host
    Expect ($LASTEXITCODE -eq 0) 'SignUpdate dual-key berhasil'
    $manifestPath = Join-Path $output 'update.json'
    $sig1Path = Join-Path $output 'update.json.sig'
    $sig2Path = Join-Path $output 'update.json.sig2'
    Expect ((Test-Path $manifestPath) -and (Test-Path $sig1Path) -and (Test-Path $sig2Path)) 'Manifest, sig utama, dan sig2 terbentuk'
    $payload = [IO.File]::ReadAllBytes($manifestPath)
    $manifest = [Text.Encoding]::UTF8.GetString($payload) | ConvertFrom-Json
    Expect ($manifest.version -eq '9.9.9' -and $manifest.file -eq 'HeePOS-Setup-9.9.9.exe' -and
        $manifest.notes -eq 'uji transisi' -and $manifest.sha256 -eq (Get-FileHash $installer -Algorithm SHA256).Hash.ToLowerInvariant()) 'Isi manifest dual-key benar'
    $sig1 = [IO.File]::ReadAllText($sig1Path).Trim()
    $sig2 = [IO.File]::ReadAllText($sig2Path).Trim()
    Expect (Test-Signature $pub1 $payload $sig1) 'Signature utama cocok dengan kunci lama'
    Expect (Test-Signature $pub2 $payload $sig2) 'Signature tambahan cocok dengan kunci baru'
    Expect (-not (Test-Signature $pub2 $payload $sig1) -and -not (Test-Signature $pub1 $payload $sig2)) 'Signature tidak saling tertukar kunci'

    # Tanpa kunci tambahan, sig2 lama harus dibersihkan. Variabel lingkungan dari
    # pemanggil (mis. rilis transisi) tidak boleh ikut mengaktifkan mode dual-key.
    [Environment]::SetEnvironmentVariable('HEEPOS_UPDATE_KEY_NEXT', $null)
    & $hostExe -NoProfile -ExecutionPolicy Bypass -File $signScript `
        -Installer $installer -Version 9.9.9 -Notes 'kembali satu kunci' -KeyPath $key1 -OutputFolder $output | Out-Host
    Expect ($LASTEXITCODE -eq 0) 'SignUpdate satu kunci berhasil'
    Expect (-not (Test-Path $sig2Path)) 'sig2 lama dihapus saat hanya kunci utama yang dipakai'

    # Override lewat variabel lingkungan untuk kunci di luar repo.
    $env:HEEPOS_UPDATE_KEY = $key1
    $env:HEEPOS_UPDATE_KEY_NEXT = $key2
    & $hostExe -NoProfile -ExecutionPolicy Bypass -File $signScript `
        -Installer $installer -Version 9.9.9 -Notes 'uji env' -OutputFolder $output | Out-Host
    Expect ($LASTEXITCODE -eq 0) 'SignUpdate memakai HEEPOS_UPDATE_KEY dan HEEPOS_UPDATE_KEY_NEXT'
    $envPayload = [IO.File]::ReadAllBytes($manifestPath)
    Expect ((Test-Signature $pub1 $envPayload ([IO.File]::ReadAllText($sig1Path).Trim())) -and
        (Test-Signature $pub2 $envPayload ([IO.File]::ReadAllText($sig2Path).Trim()))) 'Signature dari variabel lingkungan valid'

    # Kunci yang menunjuk berkas tidak ada harus gagal jelas.
    $env:HEEPOS_UPDATE_KEY = Join-Path $temp 'missing.private.pem'
    & $hostExe -NoProfile -ExecutionPolicy Bypass -File $signScript `
        -Installer $installer -Version 9.9.9 -OutputFolder $output *> $null
    Expect ($LASTEXITCODE -ne 0) 'HEEPOS_UPDATE_KEY yang tidak ada ditolak'

    # Generator kunci baru menolak path di dalam repo dan menghasilkan pasangan kunci di luar repo.
    $newKeyScript = Join-Path $root 'tools\NewUpdateKey.ps1'
    & $hostExe -NoProfile -ExecutionPolicy Bypass -File $newKeyScript `
        -PrivateKeyPath (Join-Path $root 'kunci-bocor.private.pem') *> $null
    Expect ($LASTEXITCODE -ne 0 -and -not (Test-Path -LiteralPath (Join-Path $root 'kunci-bocor.private.pem'))) 'NewUpdateKey menolak kunci privat di dalam folder repo'
    $generatedKey = Join-Path $temp 'generated.private.pem'
    $resourceCopy = Join-Path $temp 'update-public.pem'
    Copy-Item -LiteralPath (Join-Path $root 'src\HeePOS\Resources\update-public.pem') -Destination $resourceCopy -Force
    & $hostExe -NoProfile -ExecutionPolicy Bypass -File $newKeyScript `
        -PrivateKeyPath $generatedKey -AppendPublicKey -PublicKeyResource $resourceCopy | Out-Host
    Expect ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $generatedKey)) 'NewUpdateKey membuat kunci privat di luar repo'
    $resourceBlocks = @([regex]::Matches([IO.File]::ReadAllText($resourceCopy),
        '-----BEGIN PUBLIC KEY-----.*?-----END PUBLIC KEY-----', [Text.RegularExpressions.RegexOptions]::Singleline))
    Expect ($resourceBlocks.Count -ge 2) 'NewUpdateKey menambahkan public key baru tanpa menghapus kunci lama'
    $genRsa = [Security.Cryptography.RSA]::Create()
    try {
        $genRsa.ImportFromPem([IO.File]::ReadAllText($generatedKey))
        $genPub = $genRsa.ExportSubjectPublicKeyInfoPem().Trim()
    } finally { $genRsa.Dispose() }
    Expect ([IO.File]::ReadAllText($resourceCopy).Contains($genPub)) 'Public key yang ditambahkan cocok dengan kunci privat baru'

    Write-Host 'Semua uji rotasi kunci manifest lulus.'
}
finally {
    if ($null -eq $previousPrimary) { [Environment]::SetEnvironmentVariable('HEEPOS_UPDATE_KEY', $null) }
    else { $env:HEEPOS_UPDATE_KEY = $previousPrimary }
    if ($null -eq $previousSecondary) { [Environment]::SetEnvironmentVariable('HEEPOS_UPDATE_KEY_NEXT', $null) }
    else { $env:HEEPOS_UPDATE_KEY_NEXT = $previousSecondary }
    if ($KeepTemp) { Write-Host "Salinan uji disimpan di: $temp" }
    elseif (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
exit 0
