param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string]$ResultsDirectory = (Join-Path $PSScriptRoot 'TestResults')
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'HeePOS.Tests/HeePOS.Tests.csproj'

Write-Host "Menjalankan xUnit + coverage ($Configuration)..."
& dotnet test $project --configuration $Configuration --nologo `
    --collect:"XPlat Code Coverage" --results-directory $ResultsDirectory
exit $LASTEXITCODE
