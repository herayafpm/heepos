param([switch]$FromMemory, [string[]]$TestArguments = @())
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'SmokeTest/SmokeTest.csproj'
if (-not $FromMemory) {
    & dotnet run --project $project -- @TestArguments
    exit $LASTEXITCODE
}
if ([Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') {
    throw 'Gunakan: pwsh -NoProfile -STA -File tests/RunSmokeTest.ps1 -FromMemory'
}
& dotnet build $project --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$testBin = Join-Path $PSScriptRoot 'SmokeTest/bin/Debug/net10.0-windows'
$desktopRoot = Join-Path $env:ProgramFiles 'dotnet/shared/Microsoft.WindowsDesktop.App'
$desktop = Get-ChildItem $desktopRoot -Directory | Where-Object Name -Like '10.*' |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (-not $desktop) { throw '.NET 10 Windows Desktop runtime tidak ditemukan.' }
$loadedAssemblies = @{}
[Runtime.Loader.AssemblyLoadContext]::Default.add_Resolving(
    [Func[Runtime.Loader.AssemblyLoadContext,Reflection.AssemblyName,Reflection.Assembly]] {
        param($context, $name)
        if ($loadedAssemblies.ContainsKey($name.Name)) { return $loadedAssemblies[$name.Name] }
        foreach ($folder in @($testBin, $desktop.FullName)) {
            $candidate = Join-Path $folder ($name.Name + '.dll')
            if (Test-Path -LiteralPath $candidate) {
                $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($candidate))
                $loadedAssemblies[$name.Name] = $assembly
                return $assembly
            }
        }
        return $null
    })
$nativeSqlite = [Runtime.InteropServices.NativeLibrary]::Load((Join-Path $testBin 'runtimes/win-x64/native/e_sqlite3.dll'))
foreach ($assemblyName in @('SQLitePCLRaw.core','SQLitePCLRaw.provider.e_sqlite3','SQLitePCLRaw.batteries_v2')) {
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $testBin ($assemblyName + '.dll'))))
    $loadedAssemblies[$assemblyName] = $assembly
    [Runtime.InteropServices.NativeLibrary]::SetDllImportResolver($assembly,
        [Runtime.InteropServices.DllImportResolver] {
            param($name, $assembly, $searchPath)
            if ($name -eq 'e_sqlite3') { return $nativeSqlite }
            return [IntPtr]::Zero
        })
}
$smokeAssembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $testBin 'SmokeTest.dll')))
$testExit = $smokeAssembly.EntryPoint.Invoke($null, [object[]]@(,[string[]]$TestArguments))
exit $testExit
