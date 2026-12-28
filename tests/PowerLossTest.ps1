param(
    [string]$PublishDir = (Join-Path $PSScriptRoot "..\publish"),
    [switch]$Keep
)

$ErrorActionPreference = "Stop"
$PublishDir = (Resolve-Path $PublishDir).Path
$temp = Join-Path $env:TEMP ("heepos-powerloss-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $temp -Force | Out-Null
$pwshExe = Join-Path $PSHOME "pwsh.exe"
if (-not (Test-Path -LiteralPath $pwshExe)) {
    $command = Get-Command pwsh.exe -ErrorAction SilentlyContinue
    $pwshExe = if ($command) { $command.Source } else { (Get-Process -Id $PID).Path }
}
$failures = 0

function Check([string]$name, [bool]$ok, [string]$detail) {
    if ($ok) {
        Write-Host "PASS  $name"
    } else {
        $script:failures++
        Write-Host "FAIL  $name -> $detail"
    }
}

function Resolve-SqliteNative([string]$dir) {
    $rootNative = Join-Path $dir "e_sqlcipher.dll"
    if (Test-Path -LiteralPath $rootNative) { return $rootNative }
    $ridNative = Join-Path $dir "runtimes/win-x64/native/e_sqlcipher.dll"
    if (Test-Path -LiteralPath $ridNative) { return $ridNative }
    throw "e_sqlcipher.dll tidak ditemukan di $dir."
}

function Load-Sqlite([string]$dir) {
    [System.Runtime.InteropServices.NativeLibrary]::Load((Resolve-SqliteNative $dir)) | Out-Null
    foreach ($name in @("SQLitePCLRaw.core.dll", "SQLitePCLRaw.provider.e_sqlcipher.dll",
                        "SQLitePCLRaw.batteries_v2.dll", "Microsoft.Data.Sqlite.dll")) {
        [System.Reflection.Assembly]::LoadFrom((Join-Path $dir $name)) | Out-Null
    }
    [SQLitePCL.Batteries_V2]::Init()
}

function Open-Db([string]$path) {
    $conn = [Microsoft.Data.Sqlite.SqliteConnection]::new("Data Source=$path;Pooling=False")
    $conn.Open()
    $cmd = $conn.CreateCommand()
    $cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA busy_timeout=10000;"
    $cmd.ExecuteNonQuery() | Out-Null
    return $conn
}

function Scalar([Microsoft.Data.Sqlite.SqliteConnection]$conn, [string]$sql) {
    $cmd = $conn.CreateCommand()
    $cmd.CommandText = $sql
    return $cmd.ExecuteScalar()
}

function New-TestDatabase([string]$path) {
    $conn = Open-Db $path
    $cmd = $conn.CreateCommand()
    $cmd.CommandText = @"
        CREATE TABLE products(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            barcode TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL,
            stock INTEGER NOT NULL,
            sell_price INTEGER NOT NULL
        );
        CREATE TABLE sales(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL UNIQUE,
            total INTEGER NOT NULL,
            status TEXT NOT NULL,
            created_at TEXT NOT NULL
        );
        CREATE TABLE sale_items(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            sale_id INTEGER NOT NULL,
            product_id INTEGER NOT NULL,
            qty INTEGER NOT NULL,
            price INTEGER NOT NULL
        );
        INSERT INTO products(id, barcode, name, stock, sell_price)
        VALUES(1, 'PL-001', 'Produk Uji', 10, 1000);
"@
    $cmd.ExecuteNonQuery() | Out-Null
    $conn.Close()
    return $path
}

Load-Sqlite $PublishDir

# Worker yang menjalankan transaksi lalu menunggu untuk dimatikan.
$worker = Join-Path $temp "worker.ps1"
@'
param(
    [string]$PublishDir,
    [string]$DbPath,
    [string]$Marker,
    [string]$Mode,
    [string]$SaleNumber
)
$ErrorActionPreference = "Stop"
$native = Join-Path $PublishDir "e_sqlcipher.dll"
if (-not (Test-Path -LiteralPath $native)) { $native = Join-Path $PublishDir "runtimes/win-x64/native/e_sqlcipher.dll" }
[System.Runtime.InteropServices.NativeLibrary]::Load($native) | Out-Null
foreach ($name in @("SQLitePCLRaw.core.dll", "SQLitePCLRaw.provider.e_sqlcipher.dll",
                    "SQLitePCLRaw.batteries_v2.dll", "Microsoft.Data.Sqlite.dll")) {
    [System.Reflection.Assembly]::LoadFrom((Join-Path $PublishDir $name)) | Out-Null
}
[SQLitePCL.Batteries_V2]::Init()
$conn = [Microsoft.Data.Sqlite.SqliteConnection]::new("Data Source=$DbPath;Pooling=False")
$conn.Open()
$cmd = $conn.CreateCommand()
$cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL;"
$cmd.ExecuteNonQuery() | Out-Null
$tx = $conn.BeginTransaction()
$cmd = $conn.CreateCommand()
$cmd.Transaction = $tx
$cmd.CommandText = "UPDATE products SET stock = stock - 1 WHERE id = 1"
$cmd.ExecuteNonQuery() | Out-Null
$cmd = $conn.CreateCommand()
$cmd.Transaction = $tx
$cmd.CommandText = "INSERT INTO sales(number,total,status,created_at) VALUES(`$n,1000,'Completed','2026-11-08 20:00:00')"
$cmd.Parameters.AddWithValue("`$n", $SaleNumber) | Out-Null
$cmd.ExecuteNonQuery() | Out-Null
$idCmd = $conn.CreateCommand()
$idCmd.Transaction = $tx
$idCmd.CommandText = "SELECT last_insert_rowid()"
$saleId = $idCmd.ExecuteScalar()
$cmd = $conn.CreateCommand()
$cmd.Transaction = $tx
$cmd.CommandText = "INSERT INTO sale_items(sale_id,product_id,qty,price) VALUES(`$s,1,1,1000)"
$cmd.Parameters.AddWithValue("`$s", $saleId) | Out-Null
$cmd.ExecuteNonQuery() | Out-Null
if ($Mode -eq "committed") { $tx.Commit() }
Set-Content -Path $Marker -Value "ready"
Start-Sleep -Seconds 300
'@ | Set-Content -Path $worker -Encoding UTF8

function Invoke-CrashTest([string]$mode, [string]$saleNumber, [string]$name) {
    $db = Join-Path $temp "$mode.db"
    New-TestDatabase $db | Out-Null
    $marker = Join-Path $temp "$mode.ready"
    $stdout = Join-Path $temp "$mode.out"
    $stderr = Join-Path $temp "$mode.err"
    Remove-Item $marker, $stdout, $stderr -Force -ErrorAction SilentlyContinue

    $proc = Start-Process -FilePath $pwshExe -ArgumentList @(
        "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", $worker,
        "-PublishDir", $PublishDir, "-DbPath", $db, "-Marker", $marker,
        "-Mode", $mode, "-SaleNumber", $saleNumber
    ) -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr

    $ready = $false
    for ($i = 0; $i -lt 100; $i++) {
        Start-Sleep -Milliseconds 200
        if (Test-Path $marker) { $ready = $true; break }
        if ($proc.HasExited) { break }
    }

    if (-not $ready) {
        $errorText = if (Test-Path $stderr) { Get-Content $stderr -Raw } else { "" }
        Check "$name - worker siap" $false $errorText
        if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
        return
    }

    # Matikan proses secara paksa, seperti listrik mati.
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    $proc.WaitForExit()

    $conn = Open-Db $db
    $integrity = (Scalar $conn "PRAGMA integrity_check").ToString()
    Check "$name - integritas database" ($integrity -eq "ok") $integrity

    $stock = [int](Scalar $conn "SELECT stock FROM products WHERE id = 1")
    $saleCount = [int](Scalar $conn "SELECT COUNT(*) FROM sales WHERE number = '$saleNumber'")

    if ($mode -eq "uncommitted") {
        Check "$name - transaksi belum commit dibatalkan" ($saleCount -eq 0) "sale=$saleCount"
        Check "$name - stok tidak berubah" ($stock -eq 10) "stok=$stock"
    } else {
        Check "$name - transaksi commit tetap ada" ($saleCount -eq 1) "sale=$saleCount"
        Check "$name - stok commit tersimpan" ($stock -eq 9) "stok=$stock"
    }
    $conn.Close()
}

Write-Host "Simulasi listrik mati (proses dibunuh paksa)"
Write-Host "Folder uji: $temp"
Write-Host ""

Invoke-CrashTest "uncommitted" "CRASH-UNCOMMITTED" "Transaksi belum commit"
Invoke-CrashTest "committed" "CRASH-COMMITTED" "Transaksi sudah commit"

Write-Host ""
if ($failures -eq 0) {
    Write-Host "SEMUA SIMULASI LISTRIK MATI LULUS"
} else {
    Write-Host "$failures SIMULASI GAGAL"
}

if (-not $Keep) {
    $resolvedTestRoot = [IO.Path]::GetFullPath($temp)
    $expectedTempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if (-not $resolvedTestRoot.StartsWith($expectedTempRoot, [StringComparison]::OrdinalIgnoreCase) -or
        -not ([IO.Path]::GetFileName($resolvedTestRoot)).StartsWith('heepos-powerloss-')) {
        throw "Folder uji berada di luar direktori sementara yang diharapkan."
    }
    Remove-Item -LiteralPath $resolvedTestRoot -Recurse -Force -ErrorAction SilentlyContinue
}

exit $(if ($failures -eq 0) { 0 } else { 1 })
