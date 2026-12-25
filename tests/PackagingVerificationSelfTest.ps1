# Uji negatif tools/VerifyRelease.ps1 memakai salinan installer di folder sementara.
# Folder paket asli (bawaan installer/output) hanya dibaca; manifest uji tidak pernah
# ditulis ke sana.
param(
    [string]$Root = (Join-Path $PSScriptRoot '..'),
    [string]$PackageDir = '',
    [string]$PublishDir = '',
    [string]$RestoreDir = '',
    [switch]$KeepTemp
)
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSVersion.Major -lt 7) {
    throw 'Jalankan uji ini dengan PowerShell 7 (pwsh) karena VerifyRelease.ps1 memerlukannya.'
}

$root = [IO.Path]::GetFullPath($Root)
if (-not $PackageDir) { $PackageDir = Join-Path $root 'installer\output' }
$PackageDir = [IO.Path]::GetFullPath($PackageDir)
[xml]$props = [IO.File]::ReadAllText((Join-Path $root 'Directory.Build.props'))
$version = [string](@($props.Project.PropertyGroup.HeePosVersion | Where-Object { $_ })[0])
if (-not $version) { throw 'HeePosVersion tidak ditemukan di Directory.Build.props.' }
$installerName = "HeePOS-Setup-$version.exe"
$sourceInstaller = Join-Path $PackageDir $installerName
if (-not (Test-Path -LiteralPath $sourceInstaller -PathType Leaf)) {
    throw "Installer tidak ditemukan: $sourceInstaller"
}

$buildInfoPath = Join-Path $PackageDir 'build-info.json'
if (-not $PublishDir -or -not $RestoreDir) {
    if (-not (Test-Path -LiteralPath $buildInfoPath -PathType Leaf)) {
        throw 'build-info.json tidak ditemukan; berikan -PublishDir dan -RestoreDir secara eksplisit.'
    }
    $buildInfo = [IO.File]::ReadAllText($buildInfoPath) | ConvertFrom-Json
    if (-not $PublishDir) {
        $PublishDir = [string]$buildInfo.publishDir
        if ($PublishDir -and -not [IO.Path]::IsPathRooted($PublishDir)) {
            $PublishDir = Join-Path $root $PublishDir
        }
    }
    if (-not $RestoreDir) {
        $RestoreDir = [string]$buildInfo.restoreDir
        if ($RestoreDir -and -not [IO.Path]::IsPathRooted($RestoreDir)) {
            $RestoreDir = Join-Path $root $RestoreDir
        }
    }
}
if (-not $PublishDir -or -not $RestoreDir) {
    throw 'Folder publish/restore tidak diketahui; periksa build-info.json.'
}
$PublishDir = [IO.Path]::GetFullPath($PublishDir)
$RestoreDir = [IO.Path]::GetFullPath($RestoreDir)
foreach ($dir in @($PublishDir, $RestoreDir)) {
    if (-not (Test-Path -LiteralPath $dir -PathType Container)) {
        throw "Folder input verifikasi tidak ditemukan: $dir"
    }
}

$verifyScript = Join-Path $root 'tools\VerifyRelease.ps1'
if (-not (Test-Path -LiteralPath $verifyScript -PathType Leaf)) {
    throw "Skrip verifikasi tidak ditemukan: $verifyScript"
}
$hostExe = (Get-Process -Id $PID).Path
$temp = Join-Path ([IO.Path]::GetTempPath()) ('heepos-package-negative-' + [Guid]::NewGuid().ToString('N'))
$tempPackage = Join-Path $temp 'package'
New-Item -ItemType Directory -Path $tempPackage -Force | Out-Null
$utf8NoBom = [Text.UTF8Encoding]::new($false)
$manifestPath = Join-Path $tempPackage 'update.json'
$signaturePath = Join-Path $tempPackage 'update.json.sig'

function Invoke-Verify([string[]]$ScriptArguments) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $hostExe -NoProfile -ExecutionPolicy Bypass -File $verifyScript @ScriptArguments 2>&1
        $code = $LASTEXITCODE
        return [pscustomobject]@{
            ExitCode = $code
            Output = (@($output | ForEach-Object { [string]$_ }) -join "`n")
        }
    }
    finally { $ErrorActionPreference = $previous }
}

function Expect([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw "Uji verifikasi paket gagal: $Message" }
    Write-Host "PASS  $Message"
}

try {
    Copy-Item -LiteralPath $sourceInstaller -Destination (Join-Path $tempPackage $installerName) -Force
    $baseArgs = @('-PackageDir', $tempPackage, '-PublishDir', $PublishDir, '-RestoreDir', $RestoreDir)
    $allowArgs = @($baseArgs) + @('-AllowUnsignedManifest')

    # Mode default harus menolak paket tanpa manifest dan signature.
    $result = Invoke-Verify $baseArgs
    Expect ($result.ExitCode -ne 0 -and
        $result.Output -match 'update\.json dan update\.json\.sig tidak ditemukan') 'Mode default menolak paket tanpa manifest'

    # Kontrol positif: salinan paket lolos hanya dengan opsi paket uji.
    $result = Invoke-Verify $allowArgs
    Expect ($result.ExitCode -eq 0 -and
        $result.Output -match 'Paket tanpa update\.json/update\.json\.sig \(mode -AllowUnsignedManifest\)' -and
        $result.Output -match 'Verifikasi paket .* selesai') 'Salinan paket lolos dengan -AllowUnsignedManifest'

    # Gate produksi: paket unsigned harus ditolak bila -RequireSigned diminta.
    $sourceSignature = Get-AuthenticodeSignature -LiteralPath $sourceInstaller
    if (([string]$sourceSignature.Status) -ne 'Valid') {
        $result = Invoke-Verify ($allowArgs + @('-RequireSigned'))
        Expect ($result.ExitCode -ne 0 -and
            $result.Output -match 'Authenticode installer valid \(wajib\)') 'Mode -RequireSigned menolak installer unsigned'
    }

    $hash = (Get-FileHash -LiteralPath (Join-Path $tempPackage $installerName) -Algorithm SHA256).Hash.ToLowerInvariant()
    $manifest = [ordered]@{
        version = $version
        file = $installerName
        sha256 = $hash
        notes = 'uji negatif verifikasi paket'
    } | ConvertTo-Json
    $invalidSignature = New-Object 'byte[]' 64
    $invalidSignatureText = [Convert]::ToBase64String($invalidSignature)

    # Hanya manifest: tetap ditolak walau memakai opsi paket uji.
    [IO.File]::WriteAllText($manifestPath, $manifest, $utf8NoBom)
    $result = Invoke-Verify $allowArgs
    Expect ($result.ExitCode -ne 0 -and
        $result.Output -match 'Manifest pembaruan dan signature tersedia') 'Manifest tanpa signature ditolak'

    # Hanya signature: tetap ditolak walau memakai opsi paket uji.
    Remove-Item -LiteralPath $manifestPath -Force
    [IO.File]::WriteAllText($signaturePath, $invalidSignatureText, $utf8NoBom)
    $result = Invoke-Verify $allowArgs
    Expect ($result.ExitCode -ne 0 -and
        $result.Output -match 'Manifest pembaruan dan signature tersedia') 'Signature tanpa manifest ditolak'

    # Manifest dan signature sama-sama ada tetapi signature tidak valid.
    [IO.File]::WriteAllText($manifestPath, $manifest, $utf8NoBom)
    $result = Invoke-Verify $allowArgs
    Expect ($result.ExitCode -ne 0 -and
        $result.Output -match 'Signature manifest dengan public key embedded aplikasi') 'Signature tidak valid ditolak'

    Write-Host 'Semua uji negatif verifikasi paket lulus.'
}
finally {
    if ($KeepTemp) {
        Write-Host "Salinan uji disimpan di: $temp"
    }
    elseif (Test-Path -LiteralPath $temp) {
        Remove-Item -LiteralPath $temp -Recurse -Force
    }
}
exit 0
