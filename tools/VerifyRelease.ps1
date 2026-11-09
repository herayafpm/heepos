# Requires PowerShell 7 (.NET RSA-PSS and PEM support).
param(
    [string]$PublishDir,
    [string]$RestoreDir,
    [string]$PackageDir = (Join-Path $PSScriptRoot '../installer/output'),
    [string]$ReportPath
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
[xml]$project = Get-Content -LiteralPath (Join-Path $root 'src/HeePOS/HeePOS.csproj') -Raw
$version = [string](@($project.Project.PropertyGroup.Version | Where-Object { $_ })[0])
$expectedAssemblyVersion = "$version.0"
$buildInfoPath = Join-Path $PackageDir 'build-info.json'
if (Test-Path -LiteralPath $buildInfoPath) {
    $buildInfo = Get-Content -LiteralPath $buildInfoPath -Raw | ConvertFrom-Json
    if ($buildInfo.version -ne $version) { throw 'Build info berbeda versi dari source.' }
    if (-not $PublishDir) { $PublishDir = $buildInfo.publishDir }
    if (-not $RestoreDir) { $RestoreDir = $buildInfo.restoreDir }
}
if (-not $PublishDir) { $PublishDir = Join-Path $root 'publish' }
if (-not $RestoreDir) { $RestoreDir = Join-Path $root 'installer/restore-engine' }
$schemaSource = Get-Content -LiteralPath (Join-Path $root 'src/HeePOS/Data/Db.cs') -Raw
$match = [regex]::Match($schemaSource, 'CurrentSchemaVersion\s*=\s*(\d+)')
if (-not $match.Success) { throw 'Versi skema source tidak ditemukan.' }
$expectedSchema = [int]$match.Groups[1].Value
if (-not ('HeePosReleaseMetadata' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'ReleaseMetadata.cs') }
$checks = [Collections.Generic.List[string]]::new()
function Check([string]$Name, [bool]$Passed) {
    if (-not $Passed) { throw "Verifikasi rilis gagal: $Name" }
    $checks.Add($Name)
    Write-Host "PASS  $Name"
}
$app = Join-Path $PublishDir 'HeePOS.dll'
$helper = Join-Path $RestoreDir 'PosRestoreTool.dll'
foreach ($path in @($app, $helper)) {
    Check ("Versi assembly " + [IO.Path]::GetFileName($path)) ([Reflection.AssemblyName]::GetAssemblyName($path).Version.ToString() -eq $expectedAssemblyVersion)
    Check ("Skema " + [IO.Path]::GetFileName($path)) ([int][HeePosReleaseMetadata]::Constant($path, 'HeePOS.Data', 'Db', 'CurrentSchemaVersion') -eq $expectedSchema)
}
Check 'Versi AppInfo hasil publish' ([HeePosReleaseMetadata]::Constant($app, 'HeePOS.Infrastructure', 'AppInfo', 'Version') -eq $version)
$appProductVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($app).ProductVersion
$helperProductVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($helper).ProductVersion
Check 'Revisi build aplikasi dan helper konsisten' ($appProductVersion -ceq $helperProductVersion)
Check 'Changelog embedded sesuai versi' ([HeePosReleaseMetadata]::Resource($app, 'HeePOS.CHANGELOG.md').Contains("## [$version]"))
foreach ($pair in @(@($PublishDir, 'HeePOS'), @($RestoreDir, 'PosRestoreTool'))) {
    $folder, $name = $pair
    Check ("Versi executable $name") ([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $folder "$name.exe")).FileVersion -eq $expectedAssemblyVersion)
    $runtime = Get-Content -LiteralPath (Join-Path $folder "$name.runtimeconfig.json") -Raw | ConvertFrom-Json
    Check ("Runtime self-contained $name") (@($runtime.runtimeOptions.includedFrameworks).Count -gt 0 -and (Test-Path -LiteralPath (Join-Path $folder 'coreclr.dll')))
    $deps = Get-Content -LiteralPath (Join-Path $folder "$name.deps.json") -Raw | ConvertFrom-Json
    Check ("Target Windows x64 $name") ($deps.runtimeTarget.name.EndsWith('/win-x64'))
    $files = @(Get-ChildItem -LiteralPath $folder -Recurse -File)
    Check ("Tidak ada data toko/kunci privat di $name") (@($files | Where-Object { $_.Name -match '(?i)\.private\.pem$|^pos\.db(?:-|$)' }).Count -eq 0)
}
$manifestPath = Join-Path $PackageDir 'update.json'
$payload = [IO.File]::ReadAllBytes($manifestPath)
$signature = [Convert]::FromBase64String([IO.File]::ReadAllText((Join-Path $PackageDir 'update.json.sig')).Trim())
$rsa = [Security.Cryptography.RSA]::Create()
try {
    $rsa.ImportFromPem([HeePosReleaseMetadata]::Resource($app, 'HeePOS.UpdatePublicKey'))
    Check 'Signature manifest dengan public key embedded aplikasi' ($rsa.VerifyData($payload, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pss))
} finally { $rsa.Dispose() }
$manifest = [Text.Encoding]::UTF8.GetString($payload) | ConvertFrom-Json
$file = "HeePOS-Setup-$version.exe"
Check 'Versi dan nama paket manifest' ($manifest.version -eq $version -and $manifest.file -ceq $file)
$installer = Join-Path $PackageDir $file
$installerVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($installer)
$numericInstallerVersion = '{0}.{1}.{2}.{3}' -f $installerVersion.FileMajorPart, $installerVersion.FileMinorPart, $installerVersion.FileBuildPart, $installerVersion.FilePrivatePart
Check 'Versi executable installer' ($numericInstallerVersion -eq $expectedAssemblyVersion)
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
Check 'SHA256 installer cocok manifest' ($hash -ceq $manifest.sha256)
$checksum = Get-Content -LiteralPath (Join-Path $root 'SHA256SUMS.txt') -Raw
Check 'SHA256SUMS.txt cocok paket' ($checksum.Trim() -ceq "$hash  installer\output\$file")
$authenticode = Get-AuthenticodeSignature -LiteralPath $installer
$report = [ordered]@{
    version = $version; schema = $expectedSchema; installer = [IO.Path]::GetFullPath($installer)
    sha256 = $hash; sizeBytes = (Get-Item -LiteralPath $installer).Length
    appProductVersion = $appProductVersion; helperProductVersion = $helperProductVersion
    publishDir = [IO.Path]::GetFullPath($PublishDir); restoreDir = [IO.Path]::GetFullPath($RestoreDir)
    authenticode = [string]$authenticode.Status; checks = @($checks)
    limitations = @('Belum diuji install/upgrade/uninstall pada VM bersih.', 'Belum diuji perangkat toko atau pemutusan listrik fisik.', 'Signature manifest terpisah dari Authenticode Windows.')
}
if ($ReportPath) {
    [IO.File]::WriteAllText([IO.Path]::GetFullPath($ReportPath), ($report | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
}
Write-Host "Verifikasi paket $version / skema $expectedSchema selesai: $($checks.Count) pemeriksaan. Authenticode: $($authenticode.Status)."
