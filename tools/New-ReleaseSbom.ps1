# Membuat SBOM CycloneDX 1.5 dari packages.lock.json proyek pada repo.
# Berguna sebagai lampiran rilis/bukti rantai pasok; tidak mengubah berkas sumber.
param(
    [string]$Root = (Join-Path $PSScriptRoot '..'),
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [string]$Commit = '',
    [string]$Timestamp = ''
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($Root)
if (-not (Test-Path -LiteralPath $root -PathType Container)) { throw "Folder sumber tidak ditemukan: $root" }
$outputPath = [IO.Path]::GetFullPath($OutputPath)
$utf8 = [Text.UTF8Encoding]::new($false)

$propsPath = Join-Path $root 'Directory.Build.props'
if (-not (Test-Path -LiteralPath $propsPath -PathType Leaf)) { throw "Directory.Build.props tidak ditemukan: $propsPath" }
[xml]$props = [IO.File]::ReadAllText($propsPath)
$version = [string](@($props.Project.PropertyGroup.HeePosVersion | Where-Object { $_ }) | Select-Object -First 1)
if (-not $version) { throw 'HeePosVersion tidak ditemukan di Directory.Build.props.' }
$dbText = [IO.File]::ReadAllText((Join-Path $root 'src\HeePOS\Data\Db.cs'))
$schemaMatch = [regex]::Match($dbText, 'CurrentSchemaVersion\s*=\s*(\d+)')
$schema = if ($schemaMatch.Success) { [int]$schemaMatch.Groups[1].Value } else { 0 }
if (-not $Commit) {
    try { $Commit = (& git -C $root rev-parse HEAD 2>$null | Select-Object -First 1).Trim() } catch { $Commit = '' }
}
if (-not $Timestamp) { $Timestamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') }

$excluded = '(^|/)(bin|obj|publish|build-stage|output|packages|\.git|TestResults|hasil)(/|$)'
$lockFiles = @(Get-ChildItem -LiteralPath $root -Recurse -File -Filter 'packages.lock.json' |
    Where-Object {
        $relative = $_.FullName.Substring($root.Length).TrimStart('\', '/').Replace('\', '/')
        $relative -notmatch $excluded
    } | Sort-Object FullName)
if ($lockFiles.Count -eq 0) { throw "Tidak ada packages.lock.json ditemukan di $root." }

$components = [ordered]@{}
$projectNames = New-Object 'System.Collections.Generic.List[string]'
foreach ($lockFile in $lockFiles) {
    $relativeLock = $lockFile.FullName.Substring($root.Length).TrimStart('\', '/').Replace('\', '/')
    $project = $relativeLock -replace '/?packages\.lock\.json$', ''
    if (-not $project) { $project = '.' }
    $projectNames.Add($project)
    $lock = [IO.File]::ReadAllText($lockFile.FullName) | ConvertFrom-Json -AsHashtable
    if (-not $lock.ContainsKey('dependencies') -or $null -eq $lock.dependencies) { continue }
    foreach ($tfm in $lock.dependencies.Keys) {
        $packages = $lock.dependencies[$tfm]
        if ($null -eq $packages) { continue }
        foreach ($name in $packages.Keys) {
            $info = $packages[$name]
            if ($null -eq $info) { continue }
            $resolved = [string]$info.resolved
            if (-not $resolved) { continue }
            $key = "$name@$resolved"
            if (-not $components.Contains($key)) {
                $component = [ordered]@{
                    name = [string]$name
                    version = $resolved
                    direct = $false
                    projects = New-Object 'System.Collections.Generic.SortedSet[string]'
                    dependencies = New-Object 'System.Collections.Generic.SortedSet[string]'
                    contentHash = if ($info.ContainsKey('contentHash')) { [string]$info.contentHash } else { '' }
                }
                $components[$key] = $component
            }
            $entry = $components[$key]
            if ([string]$info.type -eq 'Direct') { $entry.direct = $true }
            [void]$entry.projects.Add($project)
            if ($info.ContainsKey('dependencies') -and $null -ne $info.dependencies) {
                foreach ($depName in $info.dependencies.Keys) {
                    [void]$entry.dependencies.Add([string]$depName)
                }
            }
        }
    }
}

$componentList = New-Object 'System.Collections.Generic.List[object]'
foreach ($key in ($components.Keys | Sort-Object)) {
    $entry = $components[$key]
    $purlName = [Uri]::EscapeDataString($entry.name)
    $purl = "pkg:nuget/$purlName@$($entry.version)"
    $ref = $purl
    $item = [ordered]@{
        type = 'library'
        'bom-ref' = $ref
        name = $entry.name
        version = $entry.version
        purl = $purl
        properties = @(
            [ordered]@{ name = 'heepos:dependency-type'; value = $(if ($entry.direct) { 'Direct' } else { 'Transitive' }) }
            [ordered]@{ name = 'heepos:projects'; value = ($entry.projects -join ', ') }
        )
    }
    if ($entry.contentHash) {
        try {
            $bytes = [Convert]::FromBase64String($entry.contentHash)
            $hex = [Convert]::ToHexString($bytes).ToLowerInvariant()
            if ($bytes.Length -eq 64) { $item.hashes = @([ordered]@{ alg = 'SHA-512'; content = $hex }) }
            elseif ($bytes.Length -eq 32) { $item.hashes = @([ordered]@{ alg = 'SHA-256'; content = $hex }) }
        }
        catch { }
    }
    $componentList.Add($item)
}

$bom = [ordered]@{
    bomFormat = 'CycloneDX'
    specVersion = '1.5'
    version = 1
    metadata = [ordered]@{
        timestamp = $Timestamp
        tools = [ordered]@{
            components = @([ordered]@{
                type = 'application'
                name = 'HeePOS New-ReleaseSbom.ps1'
                version = '1.0'
            })
        }
        component = [ordered]@{
            type = 'application'
            'bom-ref' = 'heepos'
            name = 'HeePOS'
            version = $version
            properties = @(
                [ordered]@{ name = 'heepos:schema'; value = [string]$schema }
                [ordered]@{ name = 'heepos:commit'; value = $Commit }
                [ordered]@{ name = 'heepos:lock-projects'; value = ($projectNames -join ', ') }
            )
        }
        properties = @(
            [ordered]@{ name = 'heepos:package-ecosystem'; value = 'nuget' }
        )
    }
    components = $componentList.ToArray()
}
$parent = Split-Path -Parent $outputPath
if ($parent) { [IO.Directory]::CreateDirectory($parent) | Out-Null }
[IO.File]::WriteAllText($outputPath, ($bom | ConvertTo-Json -Depth 12), $utf8)
Write-Host "SBOM CycloneDX 1.5 ditulis: $outputPath ($($componentList.Count) komponen NuGet dari $($lockFiles.Count) proyek)."
