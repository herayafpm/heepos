# Uji mandiri generator SBOM CycloneDX dari packages.lock.json.
param(
    [string]$Root = (Join-Path $PSScriptRoot '..')
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($Root)
$script = Join-Path $root 'tools\New-ReleaseSbom.ps1'
if (-not (Test-Path -LiteralPath $script -PathType Leaf)) { throw "Skrip SBOM tidak ditemukan: $script" }
$hostExe = (Get-Process -Id $PID).Path
$temp = Join-Path ([IO.Path]::GetTempPath()) ('heepos-sbom-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp -Force | Out-Null
$failures = 0
function Expect([bool]$Condition, [string]$Message) {
    if ($Condition) { Write-Host "PASS  $Message" }
    else { $script:failures++; Write-Host "FAIL  $Message" }
}
try {
    $out = Join-Path $temp 'sbom.cdx.json'
    & $hostExe -NoProfile -ExecutionPolicy Bypass -File $script -Root $root -OutputPath $out -Commit '0123456789abcdef' | Out-Host
    Expect ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $out)) 'Generator SBOM berhasil membuat berkas'
    $text = [IO.File]::ReadAllText($out)
    $bom = $text | ConvertFrom-Json
    Expect ($bom.bomFormat -eq 'CycloneDX' -and $bom.specVersion -eq '1.5') 'Format CycloneDX 1.5'
    [xml]$props = [IO.File]::ReadAllText((Join-Path $root 'Directory.Build.props'))
    $version = [string](@($props.Project.PropertyGroup.HeePosVersion | Where-Object { $_ })[0])
    Expect ($bom.metadata.component.name -eq 'HeePOS' -and $bom.metadata.component.version -eq $version) 'Metadata komponen aplikasi dan versi sesuai'
    Expect ([string](@($bom.metadata.component.properties | Where-Object name -eq 'heepos:commit')[0].value) -eq '0123456789abcdef') 'Commit tercatat di metadata'
    $components = @($bom.components)
    Expect ($components.Count -ge 20) "Komponen NuGet terkumpul ($($components.Count))"
    Expect (@($components | Where-Object { $_.name -eq 'ClosedXML' -and $_.version -eq '0.105.1' }).Count -eq 1) 'ClosedXML 0.105.1 tercantum'
    Expect (@($components | Where-Object { $_.name -eq 'QRCoder' -and $_.version -eq '1.10.0' }).Count -eq 1) 'QRCoder 1.10.0 tercantum'
    Expect (@($components | Where-Object { $_.purl -notmatch '^pkg:nuget/.+@.+$' }).Count -eq 0) 'Semua komponen memiliki purl NuGet'
    $directCount = @($components | Where-Object { @($_.properties | Where-Object { $_.name -eq 'heepos:dependency-type' -and $_.value -eq 'Direct' }).Count -gt 0 }).Count
    $transitiveCount = @($components | Where-Object { @($_.properties | Where-Object { $_.name -eq 'heepos:dependency-type' -and $_.value -eq 'Transitive' }).Count -gt 0 }).Count
    Expect ($directCount -ge 5) 'Dependensi langsung ditandai'
    Expect ($transitiveCount -ge 5) 'Dependensi transitif ditandai'
    Expect ($text -notmatch 'BEGIN (RSA |EC |OPENSSH )?PRIVATE KEY') 'SBOM tidak memuat kunci privat'
}
finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($failures -gt 0) {
    Write-Host "$failures uji SBOM gagal."
    exit 1
}
Write-Host 'Semua uji SBOM rilis lulus.'
exit 0
