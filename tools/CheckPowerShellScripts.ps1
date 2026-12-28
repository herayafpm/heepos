# Memeriksa sintaks seluruh skrip PowerShell proyek tanpa menjalankannya.
param(
    [string]$Root = (Join-Path $PSScriptRoot '..')
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($Root)
if ($root.EndsWith('\') -or $root.EndsWith('/')) { $root = $root.Substring(0, $root.Length - 1) }
if (-not (Test-Path -LiteralPath $root -PathType Container)) { throw "Folder sumber tidak ditemukan: $root" }

$excluded = '[\\/](bin|obj|publish|build-stage|output|packages|\.git|TestResults|hasil)[\\/]'
$scripts = @(Get-ChildItem -LiteralPath $root -Recurse -File -Filter '*.ps1' |
    Where-Object { $_.FullName -notmatch $excluded } |
    Sort-Object FullName)
if ($scripts.Count -eq 0) { throw "Tidak ada skrip PowerShell ditemukan di $root." }

$failed = $false
foreach ($script in $scripts) {
    $relative = $script.FullName.Substring($root.Length + 1)
    $tokens = $null
    $errors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile(
        $script.FullName, [ref]$tokens, [ref]$errors)
    if ($errors -and $errors.Count -gt 0) {
        $failed = $true
        Write-Host "FAIL  $relative"
        foreach ($parseError in $errors) {
            Write-Host ("  {0}:{1} {2}" -f $parseError.Extent.StartLineNumber, $parseError.Extent.StartColumnNumber, $parseError.Message)
        }
    }
    else {
        Write-Host "PASS  $relative"
    }
}
if ($failed) { throw 'Sintaks skrip PowerShell tidak valid.' }
Write-Host "Sintaks $($scripts.Count) skrip PowerShell valid."
exit 0
