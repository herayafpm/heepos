param(
    [switch]$FromMemory,
    [string[]]$TestArguments = @(),
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [switch]$NoBuild
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'SmokeTest/SmokeTest.csproj'
if (-not $FromMemory) {
    if ($NoBuild) {
        & dotnet run --project $project --configuration $Configuration --no-build --no-restore -- @TestArguments
    } else {
        & dotnet run --project $project --configuration $Configuration -- @TestArguments
    }
    exit $LASTEXITCODE
}
if ([Threading.Thread]::CurrentThread.GetApartmentState() -ne 'STA') {
    throw 'Gunakan: pwsh -NoProfile -STA -File tests/RunSmokeTest.ps1 -FromMemory'
}
if (-not $NoBuild) {
    & dotnet build $project --configuration $Configuration --nologo
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
$testBin = Join-Path $PSScriptRoot "SmokeTest/bin/$Configuration/net10.0-windows"
$desktopRoot = $null
$runtimeLine = & dotnet --list-runtimes 2>$null |
    Where-Object { $_ -match '^Microsoft\.WindowsDesktop\.App 10\.' } | Select-Object -First 1
if ($runtimeLine -match '\[(.+)\]$') { $desktopRoot = $Matches[1] }
if (-not $desktopRoot) { $desktopRoot = Join-Path $env:ProgramFiles 'dotnet/shared/Microsoft.WindowsDesktop.App' }
$desktop = Get-ChildItem $desktopRoot -Directory | Where-Object Name -Like '10.*' |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (-not $desktop) { throw '.NET 10 Windows Desktop runtime tidak ditemukan.' }
# Resolution callbacks may run without a PowerShell runspace on worker threads.
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Runtime.InteropServices;
using System.Collections.Concurrent;
public static class HeePosSmokeAssemblyLoader
{
    private static string[] folders;
    private static IntPtr sqlite;
    private static readonly ConcurrentDictionary<string, Assembly> loaded = new();
    public static void Install(string bin, string desktop)
    {
        folders = new[] { bin, desktop };
        AssemblyLoadContext.Default.Resolving += Resolve;
        sqlite = NativeLibrary.Load(Path.Combine(bin, "runtimes/win-x64/native/e_sqlcipher.dll"));
        foreach (var name in new[] { "SQLitePCLRaw.core", "SQLitePCLRaw.provider.e_sqlcipher", "SQLitePCLRaw.batteries_v2" })
            NativeLibrary.SetDllImportResolver(Load(name), ResolveNative);
    }
    private static IntPtr ResolveNative(string name, Assembly assembly, DllImportSearchPath? path)
        => name == "e_sqlcipher" ? sqlite : IntPtr.Zero;
    private static Assembly Resolve(AssemblyLoadContext context, AssemblyName name)
    {
        if (loaded.TryGetValue(name.Name, out var cached)) return cached;
        foreach (var folder in folders)
        {
            var file = Path.Combine(folder, name.Name + ".dll");
            if (File.Exists(file)) return loaded.GetOrAdd(name.Name, _ => Assembly.Load(File.ReadAllBytes(file)));
        }
        return null;
    }
    public static Assembly Load(string name) => Resolve(AssemblyLoadContext.Default, new AssemblyName(name));
}
'@
[HeePosSmokeAssemblyLoader]::Install($testBin, $desktop.FullName)
$smokeAssembly = [HeePosSmokeAssemblyLoader]::Load('SmokeTest')
$testExit = $smokeAssembly.EntryPoint.Invoke($null, [object[]]@(,[string[]]$TestArguments))
exit $testExit
