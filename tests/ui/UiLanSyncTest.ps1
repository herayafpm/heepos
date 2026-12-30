# Dijalankan sebagai user lokal standar "qa" di Windows Sandbox.
# Menjalankan dua instance HeePOS dengan folder data terpisah (host + terminal),
# mengonfigurasi LAN + TLS lewat UI, menguji penolakan kode salah, pairing/pin
# sertifikat, sinkronisasi katalog dua arah, rotasi sertifikat + hapus pin, dan
# sinkronisasi otomatis.
param(
    [Parameter(Mandatory = $true)][string]$Installer
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'UiTestLib.ps1')

$hasil = Join-Path $PSScriptRoot 'hasil-lan-sync'
$shots = Join-Path $hasil 'screenshots'
New-Item -ItemType Directory -Force -Path $shots | Out-Null
$logPath = Join-Path $hasil 'ui-log.txt'
$checks = New-Object 'System.Collections.Generic.List[object]'
$script:failures = 0
$script:shotSeq = 0
$OwnerUser = 'pemilik'
$OwnerName = 'Budi Santoso'
$OwnerPass = 'HeePos2026'
$Port = '47831'
$PairCode = 'QALAN1234567'

function Log([string]$Message) {
    $line = "$(Get-Date -Format 'HH:mm:ss.fff') $Message"
    Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
    Write-Host $line
}
function Check([string]$Name, [bool]$Passed, [string]$Detail = '') {
    $status = if ($Passed) { 'PASS' } else { 'FAIL' }
    $checks.Add([pscustomobject]@{ name = $Name; status = $status; detail = $Detail })
    Log "$status  $Name  $Detail"
    if (-not $Passed) { $script:failures++; throw "CHECK GAGAL: $Name ($Detail)" }
}
function Shot([string]$Label) {
    $script:shotSeq++
    $safe = ($Label -replace '[^A-Za-z0-9\-]+', '-').Trim('-')
    $path = Join-Path $shots ('{0:00}-{1}.png' -f $script:shotSeq, $safe)
    $ok = Save-ScreenImage -Path $path
    Log "shot $safe ok=$ok"
}
function Get-EditElementsSorted([object]$Root) {
    $items = @()
    foreach ($el in @(Get-UiaAll -Root $Root -ControlType ([System.Windows.Automation.ControlType]::Edit))) {
        try {
            $r = $el.Current.BoundingRectangle
            if ($r.Width -gt 10 -and $r.Height -gt 5) { $items += [pscustomobject]@{ El = $el; Top = [int]$r.Top; Left = [int]$r.Left } }
        } catch { }
    }
    return @(@($items | Sort-Object Top, Left) | ForEach-Object { $_.El })
}
function Get-NavButton([object]$MainRoot, [string]$Title) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    foreach ($el in @(Get-UiaAll -Root $MainRoot -ControlType ([System.Windows.Automation.ControlType]::Text))) {
        try {
            if ($el.Current.Name -ne $Title) { continue }
            $r = $el.Current.BoundingRectangle
            if ($r.Left -lt 0 -or $r.Left -ge 215 -or $r.Width -le 0 -or $r.Height -le 0) { continue }
            $node = $el
            for ($depth = 0; $depth -lt 6 -and $null -ne $node; $depth++) {
                if ($node.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button) { return $node }
                $node = $walker.GetParent($node)
            }
        } catch { }
    }
    return $null
}
function Open-SidebarIfHidden([object]$MainRoot) {
    foreach ($b in @(Get-UiaAll -Root $MainRoot -ControlType ([System.Windows.Automation.ControlType]::Button))) {
        try {
            if ([string]$b.Current.Name -match '(?i)menu' -or [string]$b.Current.HelpText -match '(?i)menu') {
                Invoke-Element -Element $b
                Start-Sleep -Milliseconds 500
                return
            }
        } catch { }
    }
}
function Select-Nav([object]$MainRoot, [string]$Title, [int]$TimeoutMs = 8000) {
    $groups = @{
        'Produk' = 'Inventaris'; 'Stok' = 'Inventaris'; 'Opname' = 'Inventaris'
        'Kedaluwarsa' = 'Inventaris'; 'Lokasi Stok' = 'Inventaris'
        'Member' = 'Penjualan'; 'Promo & Member' = 'Penjualan'
        'Grosir & Promo' = 'Penjualan'; 'Label Harga' = 'Penjualan'
        'Pembelian' = 'Operasional'; 'Data & Ekspor' = 'Operasional'; 'Sinkronisasi' = 'Operasional'
    }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $expanded = $false
    $menuTried = $false
    do {
        $node = Get-NavButton -MainRoot $MainRoot -Title $Title
        if ($null -ne $node) {
            try {
                $node.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                Start-Sleep -Milliseconds 700
                Log "nav '$Title' dipilih"
                return $true
            } catch { }
        }
        if (-not $expanded -and $groups.ContainsKey($Title)) {
            $groupButton = Get-NavButton -MainRoot $MainRoot -Title $groups[$Title]
            if ($null -ne $groupButton) {
                try {
                    $expanded = $true
                    $groupButton.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
                    Start-Sleep -Milliseconds 450
                    continue
                } catch { }
            }
        }
        if (-not $menuTried -and $sw.ElapsedMilliseconds -gt 400) {
            $menuTried = $true
            if ($null -eq (Get-NavButton -MainRoot $MainRoot -Title 'Beranda')) {
                Open-SidebarIfHidden $MainRoot
                if ($null -ne (Get-NavButton -MainRoot $MainRoot -Title 'Beranda')) { continue }
            }
        }
        Start-Sleep -Milliseconds 200
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    Log "nav '$Title' TIDAK ditemukan"
    return $false
}
function Find-EditNearLabel([object]$Root, [string]$Label, [int]$TimeoutMs = 3000) {
    $labelEl = Find-UiaByName -Root $Root -Name $Label -TimeoutMs $TimeoutMs -ControlType ([System.Windows.Automation.ControlType]::Text)
    if ($null -eq $labelEl) { return $null }
    $lr = $labelEl.Current.BoundingRectangle
    $best = $null; $bestScore = [double]::MaxValue
    foreach ($e in @(Get-UiaAll -Root $Root -ControlType ([System.Windows.Automation.ControlType]::Edit))) {
        try {
            $r = $e.Current.BoundingRectangle
            if ($r.Width -le 10 -or $r.Height -le 5) { continue }
            $dy = $r.Top - $lr.Bottom
            if ($dy -lt -25 -or $dy -gt 220) { continue }
            $dx = [Math]::Abs($r.Left - $lr.Left)
            $score = $dy + $dx
            if ($score -lt $bestScore) { $bestScore = $score; $best = $e }
        } catch { }
    }
    if ($null -ne $best) { return $best }
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $node = $walker.GetParent($labelEl)
    for ($depth = 0; $depth -lt 4 -and $null -ne $node; $depth++) {
        $edits = @(Get-UiaAll -Root $node -ControlType ([System.Windows.Automation.ControlType]::Edit))
        if ($edits.Count -eq 1) { return $edits[0] }
        $node = $walker.GetParent($node)
    }
    return $null
}
function Set-Field([object]$Root, [string]$Label, [string]$Value) {
    $edit = Find-EditNearLabel -Root $Root -Label $Label
    if ($null -eq $edit) { throw "Field '$Label' tidak ditemukan." }
    Set-UiaValue -Element $edit -Value $Value
    Start-Sleep -Milliseconds 150
    return $true
}
function Get-Field([object]$Root, [string]$Label) {
    $edit = Find-EditNearLabel -Root $Root -Label $Label
    if ($null -eq $edit) { return '' }
    try { return [string]$edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } catch { return '' }
}
function Find-ComboNearLabel([object]$Root, [string]$Label, [int]$TimeoutMs = 3000) {
    $labelEl = Find-UiaByName -Root $Root -Name $Label -TimeoutMs $TimeoutMs -ControlType ([System.Windows.Automation.ControlType]::Text)
    if ($null -eq $labelEl) { return $null }
    $lr = $labelEl.Current.BoundingRectangle
    $best = $null; $bestScore = [double]::MaxValue
    foreach ($e in @(Get-UiaAll -Root $Root -ControlType ([System.Windows.Automation.ControlType]::ComboBox))) {
        try {
            $r = $e.Current.BoundingRectangle
            if ($r.Width -le 10 -or $r.Height -le 5) { continue }
            $dy = $r.Top - $lr.Bottom
            if ($dy -lt -25 -or $dy -gt 220) { continue }
            $dx = [Math]::Abs($r.Left - $lr.Left)
            $score = $dy + $dx
            if ($score -lt $bestScore) { $bestScore = $score; $best = $e }
        } catch { }
    }
    return $best
}
function Select-ComboItem([object]$Root, [string]$Label, [string]$ItemText, [int]$Index, [IntPtr]$MainHwnd, [int]$ProcessId) {
    $combo = Find-ComboNearLabel -Root $Root -Label $Label
    if ($null -eq $combo) { throw "ComboBox '$Label' tidak ditemukan." }
    try {
        $ep = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
        $ep.Expand()
        Start-Sleep -Milliseconds 450
        $candidates = @()
        $candidates += @(Get-UiaAll -Root $combo -ControlType ([System.Windows.Automation.ControlType]::ListItem))
        $candidates += @(Get-UiaAll -Root $Root -ControlType ([System.Windows.Automation.ControlType]::ListItem))
        foreach ($w in @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $ProcessId -and $_.Handle -ne $MainHwnd })) {
            try { $candidates += @(Get-UiaAll -Root (Uia-Root -Hwnd $w.Handle) -ControlType ([System.Windows.Automation.ControlType]::ListItem)) } catch { }
        }
        $item = $null
        foreach ($c in $candidates) {
            try { if ([string]$c.Current.Name -eq $ItemText) { $item = $c; break } } catch { }
        }
        if ($null -eq $item -and $candidates.Count -gt $Index) { $item = $candidates[$Index] }
        if ($null -ne $item) {
            $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Start-Sleep -Milliseconds 250
            try { if ($ep.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded) { $ep.Collapse() } } catch { }
            Log "combo '$Label' dipilih '$($item.Current.Name)'"
            return $true
        }
        try { $ep.Collapse() } catch { }
    } catch { Log "combo '$Label' UIA gagal: $($_.Exception.Message)" }
    [UiNative]::Activate($MainHwnd)
    Start-Sleep -Milliseconds 150
    try { $combo.SetFocus() } catch { }
    Start-Sleep -Milliseconds 150
    [System.Windows.Forms.SendKeys]::SendWait('{HOME}')
    for ($i = 0; $i -lt $Index; $i++) { [System.Windows.Forms.SendKeys]::SendWait('{DOWN}') }
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Start-Sleep -Milliseconds 300
    Log "combo '$Label' dipilih via keyboard index=$Index"
    return $true
}
function Set-Check([object]$Root, [string]$Name, [bool]$Want) {
    $cb = Find-UiaByName -Root $Root -Name $Name -TimeoutMs 5000 -ControlType ([System.Windows.Automation.ControlType]::CheckBox)
    if ($null -eq $cb) { return $false }
    $pattern = $cb.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $on = $pattern.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On
    if ($on -ne $Want) { $pattern.Toggle(); Start-Sleep -Milliseconds 250 }
    return (($pattern.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On) -eq $Want)
}
function Count-UiaRegex([object]$Root, [string]$Pattern) {
    $count = 0
    foreach ($el in @(Get-UiaAll -Root $Root)) {
        try {
            $name = [string]$el.Current.Name
            if ($name -and [regex]::IsMatch($name, $Pattern)) { $count++ }
        } catch { }
    }
    return $count
}
function Wait-UiaCountAbove([object]$Root, [string]$Pattern, [int]$Before, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        $count = Count-UiaRegex -Root $Root -Pattern $Pattern
        if ($count -gt $Before) { return $true }
        Start-Sleep -Milliseconds 250
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $false
}
function Resolve-StartupPrompts([int]$ProcessId, [IntPtr]$MainHwnd, [int]$TimeoutMs = 20000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $lastEvent = Get-Date
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $handled = $false
        $wins = @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $ProcessId })
        foreach ($d in @($wins | Where-Object { $_.Class -eq '#32770' })) {
            if ($d.Title -eq 'Pengingat Backup') { [void](Close-DialogButton -Hwnd $d.Handle -Kind NO) }
            else { [void](Close-DialogButton -Hwnd $d.Handle -Kind OK) }
            [void](Wait-WindowGone -Hwnd $d.Handle -TimeoutMs 4000)
            $handled = $true; $lastEvent = Get-Date; Start-Sleep -Milliseconds 700
        }
        foreach ($wiz in @($wins | Where-Object { $_.Class -like 'HwndWrapper*' -and $_.Title -eq 'Amankan Kunci Backup' })) {
            $root = Uia-Root -Hwnd $wiz.Handle
            $btn = Find-UiaByName -Root $root -Name 'Nanti' -TimeoutMs 3000 -ControlType ([System.Windows.Automation.ControlType]::Button)
            if ($null -ne $btn) {
                Invoke-Element -Element $btn
                $handled = $true; $lastEvent = Get-Date; Start-Sleep -Milliseconds 800
            }
        }
        if ($handled) { continue }
        $quiet = ((Get-Date) - $lastEvent).TotalMilliseconds
        if ($quiet -ge 2000 -and [UiNative]::IsWindow($MainHwnd) -and [UiNative]::IsEnabledWindow($MainHwnd)) {
            $busy = @($wins | Where-Object { $_.Class -eq '#32770' -or ($_.Class -like 'HwndWrapper*' -and $_.Title -eq 'Amankan Kunci Backup') })
            if ($busy.Count -eq 0) { return $true }
        }
        Start-Sleep -Milliseconds 200
    }
    return $false
}
function Start-AppInstance([string]$DataDir) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $script:appExe
    $psi.WorkingDirectory = Split-Path $script:appExe -Parent
    $psi.UseShellExecute = $false
    $psi.EnvironmentVariables['HEEPOS_DATA'] = $DataDir
    return [System.Diagnostics.Process]::Start($psi)
}
function Initialize-App($Process, [string]$Label) {
    $auth = Wait-AppWindow -ProcessId $Process.Id -Title 'Buat akun pemilik' -TimeoutMs 30000
    Check "halaman Buat akun pemilik muncul ($Label)" ($null -ne $auth) ''
    $authRoot = Uia-Root -Hwnd $auth.Handle
    $edits = @(Get-EditElementsSorted $authRoot)
    Check "form akun pemilik punya 4 isian ($Label)" ($edits.Count -ge 4) "count=$($edits.Count)"
    $values = @($OwnerUser, "$OwnerName ($Label)", $OwnerPass, $OwnerPass)
    for ($i = 0; $i -lt 4; $i++) { Set-UiaValue -Element $edits[$i] -Value $values[$i] }
    Start-Sleep -Milliseconds 300
    Invoke-Button -Root $authRoot -Name 'Buat akun' -TimeoutMs 5000
    Check "akun pemilik dibuat ($Label)" (Wait-WindowGone -Hwnd $auth.Handle -TimeoutMs 8000) ''
    $main = Wait-AppWindow -ProcessId $Process.Id -Title 'HeePOS' -Exact -TimeoutMs 15000
    Check "jendela utama terbuka ($Label)" ($null -ne $main) ''
    Check "prompt awal ditangani ($Label)" (Resolve-StartupPrompts -ProcessId $Process.Id -MainHwnd $main.Handle -TimeoutMs 20000) ''
    return $main
}
function Wait-ProcessDialog([int]$ProcessId, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($d in @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $ProcessId -and $_.Class -eq '#32770' })) {
            return $d
        }
        Start-Sleep -Milliseconds 250
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $null
}
function Dismiss-FirewallPrompt([int]$TimeoutMs = 4000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $logged = $false
    do {
        foreach ($w in @([UiNative]::TopWindows() | Where-Object { $_.Visible })) {
            if ($w.Title -notmatch '^(Windows Security|Keamanan Windows|Windows Firewall|Firewall Windows)$' -and $w.Title -notmatch 'Firewall') { continue }
            if (-not $logged) {
                $logged = $true
                Log "firewall window terdeteksi: $($w.ToString())"
            }
            try {
                $wroot = Uia-Root -Hwnd $w.Handle
                $isFirewall = Find-UiaRegex -Root $wroot -Pattern 'Windows Firewall|Firewall Windows|firewall has blocked' -TimeoutMs 1200
                $btn = Find-UiaRegex -Root $wroot -Pattern '^(Cancel|Batal|Tutup|Close)$' -ControlType ([System.Windows.Automation.ControlType]::Button) -TimeoutMs 1500
                if ($null -ne $isFirewall -and $null -ne $btn) {
                    Invoke-Element -Element $btn
                    Log 'firewall prompt ditutup via UIA'
                    [void](Wait-WindowGone -Hwnd $w.Handle -TimeoutMs 4000)
                    Start-Sleep -Milliseconds 400
                    return $true
                }
            } catch { Log "firewall UIA gagal: $($_.Exception.Message)" }
            try {
                [UiNative]::Activate($w.Handle)
                Start-Sleep -Milliseconds 200
                [UiNative]::SendKey(0x1B)
                Log 'firewall prompt ditutup via Escape'
                Start-Sleep -Milliseconds 600
                return $true
            } catch { }
        }
        Start-Sleep -Milliseconds 250
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $false
}
function Add-Product([IntPtr]$MainHwnd, [object]$MainRoot, [int]$ProcessId, [string]$Barcode, [string]$Name, [string]$Cost, [string]$Sell, [string]$Stock) {
    Check "buka menu Produk ($Name)" (Select-Nav -MainRoot $MainRoot -Title 'Produk') ''
    $tambah = Find-UiaByName -Root $MainRoot -Name 'Tambah Produk' -TimeoutMs 8000 -ControlType ([System.Windows.Automation.ControlType]::Button)
    if ($null -eq $tambah) { throw "Tombol Tambah Produk tidak ditemukan ($Name)." }
    Invoke-Element -Element $tambah
    $dlg = Wait-AppWindow -ProcessId $ProcessId -Title 'Tambah Produk' -Exact -TimeoutMs 8000
    if ($null -eq $dlg) {
        $wins = @([UiNative]::TopWindows() | Where-Object { $_.Pid -eq $ProcessId -and $_.Visible } | ForEach-Object { $_.ToString() }) -join "`n"
        Log "jendela saat dialog produk tidak muncul: $wins"
    }
    Check "dialog Tambah Produk terbuka ($Name)" ($null -ne $dlg) ''
    $droot = Uia-Root -Hwnd $dlg.Handle
    Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'BarcodeBox' -TimeoutMs 4000) -Value $Barcode
    Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'NameBox' -TimeoutMs 4000) -Value $Name
    Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'CostBox' -TimeoutMs 4000) -Value $Cost
    Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'SellBox' -TimeoutMs 4000) -Value $Sell
    Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'StockBox' -TimeoutMs 4000) -Value $Stock
    Start-Sleep -Milliseconds 250
    Invoke-Button -Root $droot -Name 'Simpan Produk' -TimeoutMs 5000
    $gone = Wait-WindowGone -Hwnd $dlg.Handle -TimeoutMs 6000
    if (-not $gone) {
        $names = (@(Get-UiaAll -Root (Uia-Root -Hwnd $dlg.Handle) | ForEach-Object { try { $_.Current.Name } catch { } } | Where-Object { $_ })) -join ' | '
        Log "isi dialog produk: $names"
    }
    Check "produk tersimpan ($Name)" $gone ''
    Start-Sleep -Milliseconds 500
}

$fatal = $null
try {
    $script:appExe = Join-Path $env:LOCALAPPDATA 'Programs\HeePOS\HeePOS.exe'
    $hostData = 'C:\qa-work\host-data'
    $terminalData = 'C:\qa-work\terminal-data'
    New-Item -ItemType Directory -Force -Path $hostData, $terminalData | Out-Null
    Check 'installer tersedia' (Test-Path -LiteralPath $Installer) $Installer
    $install = Start-Process -FilePath $Installer -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=' -PassThru -Wait
    Check 'instalasi senyap berhasil' ($install.ExitCode -eq 0) "exit=$($install.ExitCode)"
    Check 'aplikasi terpasang' (Test-Path -LiteralPath $appExe) $appExe

    $hostProc = Start-AppInstance $hostData
    $hostMain = Initialize-App -Process $hostProc -Label 'Host'
    $hostRoot = Uia-Root -Hwnd $hostMain.Handle
    $termProc = Start-AppInstance $terminalData
    $termMain = Initialize-App -Process $termProc -Label 'Terminal'
    $termRoot = Uia-Root -Hwnd $termMain.Handle
    Check 'dua instance HeePOS berjalan dengan data terpisah' ((Get-Process -Id $hostProc.Id -ErrorAction SilentlyContinue) -and (Get-Process -Id $termProc.Id -ErrorAction SilentlyContinue)) ''

    # ---------- Host LAN + TLS ----------
    Check 'host buka menu Sinkronisasi' (Select-Nav -MainRoot $hostRoot -Title 'Sinkronisasi') ''
    Check 'host pilih mode Host LAN' (Select-ComboItem -Root $hostRoot -Label 'Mode perangkat' -ItemText 'Host LAN' -Index 1 -MainHwnd $hostMain.Handle -ProcessId $hostProc.Id) ''
    Check 'host isi nama perangkat' (Set-Field $hostRoot 'Nama perangkat' 'Host QA') ''
    Check 'host isi port LAN' (Set-Field $hostRoot 'Port host LAN' $Port) ''
    Check 'host isi kode pasangan' (Set-Field $hostRoot 'Kode pasangan' $PairCode) ''
    Check 'host isi rahasia per outlet (enkripsi sesi per outlet)' (Set-Field $hostRoot 'Rahasia per outlet (khusus host)' 'PUSAT=RAHASIA-QA-OUTLET-1') ''
    Check 'host centang TLS LAN' (Set-Check -Root $hostRoot -Name 'Gunakan TLS bersertifikat (self-signed, dipin terminal) untuk koneksi LAN' -Want $true) ''
    $legacyToggle = Find-UiaRegex -Root $hostRoot -Pattern 'Mode ketat' -TimeoutMs 1200
    Check 'opsi mode ketat kode pasangan lama sudah dihapus dari UI' ($null -eq $legacyToggle) ''
    $hostSaveCount = Count-UiaRegex -Root $hostRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan'
    Invoke-Button -Root $hostRoot -Name 'Simpan & Terapkan' -TimeoutMs 5000
    Check 'host menyimpan konfigurasi LAN' (Wait-UiaCountAbove -Root $hostRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan' -Before $hostSaveCount -TimeoutMs 10000) ''
    [void](Dismiss-FirewallPrompt -TimeoutMs 4000)
    $hostActive = Find-UiaRegex -Root $hostRoot -Pattern 'Host AKTIF di port 47831' -TimeoutMs 8000
    Check 'host LAN aktif di port yang dipilih' ($null -ne $hostActive) ''
    $hostTls = Find-UiaRegex -Root $hostRoot -Pattern 'TLS aktif; fingerprint sertifikat host: [0-9A-Fa-f]+' -TimeoutMs 8000
    Check 'host TLS aktif dan menampilkan fingerprint' ($null -ne $hostTls) $(if ($hostTls) { $hostTls.Current.Name } else { '' })
    $hostFp1 = ''
    if ($null -ne $hostTls) {
        $m = [regex]::Match([string]$hostTls.Current.Name, 'fingerprint sertifikat host: ([0-9A-Fa-f]+)')
        if ($m.Success) { $hostFp1 = $m.Groups[1].Value }
    }
    Check 'fingerprint host awal terbaca' ($hostFp1.Length -ge 32) "fp=$hostFp1"
    Shot 'host-lan-aktif'

    # ---------- Terminal LAN + TLS ----------
    Check 'terminal buka menu Sinkronisasi' (Select-Nav -MainRoot $termRoot -Title 'Sinkronisasi') ''
    Check 'terminal pilih mode Terminal LAN' (Select-ComboItem -Root $termRoot -Label 'Mode perangkat' -ItemText 'Terminal LAN' -Index 2 -MainHwnd $termMain.Handle -ProcessId $termProc.Id) ''
    Check 'terminal isi nama perangkat' (Set-Field $termRoot 'Nama perangkat' 'Terminal QA') ''
    Check 'terminal isi port host LAN' (Set-Field $termRoot 'Port host LAN' $Port) ''
    Check 'terminal isi alamat host loopback' (Set-Field $termRoot 'Alamat host (khusus terminal)' "127.0.0.1:$Port") ''
    Check 'terminal isi kode pasangan' (Set-Field $termRoot 'Kode pasangan' $PairCode) ''
    Check 'terminal isi rahasia outlet (enkripsi sesi per outlet)' (Set-Field $termRoot 'Rahasia outlet (khusus terminal)' 'RAHASIA-QA-OUTLET-1') ''
    Check 'terminal centang TLS LAN' (Set-Check -Root $termRoot -Name 'Gunakan TLS bersertifikat (self-signed, dipin terminal) untuk koneksi LAN' -Want $true) ''
    $termSaveCount = Count-UiaRegex -Root $termRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan'
    Invoke-Button -Root $termRoot -Name 'Simpan & Terapkan' -TimeoutMs 5000
    Check 'terminal menyimpan konfigurasi LAN' (Wait-UiaCountAbove -Root $termRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan' -Before $termSaveCount -TimeoutMs 10000) ''
    Shot 'terminal-lan-terkonfigurasi'

    # ---------- Tolak kode pasangan salah ----------
    Check 'terminal isi kode pasangan salah' (Set-Field $termRoot 'Kode pasangan' 'SALAH1234567') ''
    Log 'mulai klik Tes Koneksi Host (kode salah)'
    $swWrong = [Diagnostics.Stopwatch]::StartNew()
    Invoke-Button -Root $termRoot -Name 'Tes Koneksi Host' -TimeoutMs 5000
    Log "selesai klik Tes Koneksi Host (kode salah) elapsed=$([math]::Round($swWrong.Elapsed.TotalSeconds,1))s"
    $wrongErr = Find-UiaRegex -Root $termRoot -Pattern 'Host menolak pesan|Host LAN tidak merespons|TLS LAN gagal|tidak dapat terhubung|kode pasangan salah' -TimeoutMs 15000
    Check 'kode pasangan salah ditolak dan errornya tampil' ($null -ne $wrongErr) $(if ($wrongErr) { $wrongErr.Current.Name } else { '' })
    Shot 'terminal-kode-salah'
    Check 'terminal kembalikan kode pasangan benar' (Set-Field $termRoot 'Kode pasangan' $PairCode) ''

    # ---------- Tolak rahasia outlet salah (kunci sesi per outlet) ----------
    Check 'terminal isi rahasia outlet salah' (Set-Field $termRoot 'Rahasia outlet (khusus terminal)' 'RAHASIA-SALAH-QA-1') ''
    Invoke-Button -Root $termRoot -Name 'Tes Koneksi Host' -TimeoutMs 5000
    $wrongSecretErr = Find-UiaRegex -Root $termRoot -Pattern 'Host menolak pesan|Host LAN tidak merespons|TLS LAN gagal|tidak dapat terhubung|kode pasangan salah' -TimeoutMs 15000
    Check 'rahasia outlet salah ditolak di lapisan enkripsi' ($null -ne $wrongSecretErr) $(if ($wrongSecretErr) { $wrongSecretErr.Current.Name } else { '' })
    Check 'terminal kembalikan rahasia outlet benar' (Set-Field $termRoot 'Rahasia outlet (khusus terminal)' 'RAHASIA-QA-OUTLET-1') ''

    # ---------- Pairing/TLS benar ----------
    $connectCountBefore = Count-UiaRegex -Root $termRoot -Pattern 'Host terhubung: Host QA'
    Invoke-Button -Root $termRoot -Name 'Tes Koneksi Host' -TimeoutMs 5000
    Check 'terminal terhubung ke host dengan TLS dan pin belajar' (Wait-UiaCountAbove -Root $termRoot -Pattern 'Host terhubung: Host QA' -Before $connectCountBefore -TimeoutMs 10000) ''
    Shot 'terminal-terhubung'

    # ---------- Sinkron katalog host -> terminal ----------
    Add-Product -MainHwnd $hostMain.Handle -MainRoot $hostRoot -ProcessId $hostProc.Id `
        -Barcode '8999999000011' -Name 'Produk LAN QA' -Cost '4000' -Sell '7000' -Stock '10'
    $hostList = Find-UiaRegex -Root $hostRoot -Pattern 'Produk LAN QA' -TimeoutMs 8000
    Check 'produk host tampil di daftar host' ($null -ne $hostList) ''

    Check 'terminal buka menu Sinkronisasi untuk sync manual' (Select-Nav -MainRoot $termRoot -Title 'Sinkronisasi') ''
    $termStatusBefore = Count-UiaRegex -Root $termRoot -Pattern 'Status: Tersinkron'
    Invoke-Button -Root $termRoot -Name 'Sinkronkan Sekarang' -TimeoutMs 5000
    Check 'terminal sinkron manual berhasil' (Wait-UiaCountAbove -Root $termRoot -Pattern 'Status: Tersinkron' -Before $termStatusBefore -TimeoutMs 20000) ''
    Check 'terminal buka Produk setelah sync' (Select-Nav -MainRoot $termRoot -Title 'Produk') ''
    $termProd = Find-UiaRegex -Root $termRoot -Pattern 'Produk LAN QA' -TimeoutMs 10000
    Check 'produk dari host tersinkron ke terminal' ($null -ne $termProd) ''
    Shot 'terminal-katalog-tersinkron'

    # ---------- Sinkron katalog terminal -> host ----------
    Add-Product -MainHwnd $termMain.Handle -MainRoot $termRoot -ProcessId $termProc.Id `
        -Barcode '8999999000028' -Name 'Produk Terminal QA' -Cost '3000' -Sell '5000' -Stock '7'
    Check 'terminal buka menu Sinkronisasi untuk kirim produk' (Select-Nav -MainRoot $termRoot -Title 'Sinkronisasi') ''
    Invoke-Button -Root $termRoot -Name 'Sinkronkan Sekarang' -TimeoutMs 5000
    Start-Sleep -Seconds 2
    Check 'host buka menu Produk' (Select-Nav -MainRoot $hostRoot -Title 'Produk') ''
    Invoke-Button -Root $hostRoot -Name 'Muat Ulang' -TimeoutMs 5000
    $hostTermProd = Find-UiaRegex -Root $hostRoot -Pattern 'Produk Terminal QA' -TimeoutMs 10000
    Check 'produk dari terminal tersinkron ke host' ($null -ne $hostTermProd) ''
    Shot 'host-produk-terminal-tersinkron'

    # ---------- Rotasi sertifikat TLS + reset pin ----------
    Check 'host buka menu Sinkronisasi untuk rotasi' (Select-Nav -MainRoot $hostRoot -Title 'Sinkronisasi') ''
    Invoke-Button -Root $hostRoot -Name 'Rotasi Sertifikat TLS Host' -TimeoutMs 5000
    $rotDlg = Wait-ProcessDialog -ProcessId $hostProc.Id -TimeoutMs 10000
    Check 'konfirmasi rotasi sertifikat muncul' ($null -ne $rotDlg) ''
    if ($rotDlg) {
        $rotText = Get-DialogText -Hwnd $rotDlg.Handle
        Log "dialog rotasi: title='$($rotDlg.Title)' text='$rotText'"
        Check 'konfirmasi rotasi menyebut pin terminal lama' ($rotText -match 'pin|fingerprint lama|Hapus Pin') $rotText
        [void](Close-DialogButton -Hwnd $rotDlg.Handle -Kind YES)
        [void](Wait-WindowGone -Hwnd $rotDlg.Handle -TimeoutMs 5000)
    }
    [void](Dismiss-FirewallPrompt -TimeoutMs 4000)
    $rotHint = Find-UiaRegex -Root $hostRoot -Pattern 'Sertifikat TLS host dirotasi' -TimeoutMs 8000
    Check 'host melaporkan rotasi sertifikat' ($null -ne $rotHint) ''
    $hostFp2 = ''
    $swFp = [Diagnostics.Stopwatch]::StartNew()
    while ($swFp.ElapsedMilliseconds -lt 8000 -and -not $hostFp2) {
        $el = Find-UiaRegex -Root $hostRoot -Pattern 'TLS aktif; fingerprint sertifikat host: [0-9A-Fa-f]+' -TimeoutMs 500
        if ($null -ne $el) {
            $m = [regex]::Match([string]$el.Current.Name, 'fingerprint sertifikat host: ([0-9A-Fa-f]+)')
            if ($m.Success) { $hostFp2 = $m.Groups[1].Value }
        }
        Start-Sleep -Milliseconds 300
    }
    Check 'fingerprint host berubah setelah rotasi' ($hostFp2.Length -ge 32 -and $hostFp2 -ne $hostFp1) "lama=$hostFp1 baru=$hostFp2"
    Shot 'host-sertifikat-dirotasi'

    Check 'terminal buka menu Sinkronisasi untuk uji pin' (Select-Nav -MainRoot $termRoot -Title 'Sinkronisasi') ''
    Invoke-Button -Root $termRoot -Name 'Tes Koneksi Host' -TimeoutMs 5000
    $pinErr = Find-UiaRegex -Root $termRoot -Pattern 'TLS LAN gagal|remote certificate|fingerprint|Sertifikat' -TimeoutMs 15000
    Check 'terminal menolak fingerprint sertifikat lama' ($null -ne $pinErr) $(if ($pinErr) { $pinErr.Current.Name } else { '' })
    Shot 'terminal-pin-lama-ditolak'
    Invoke-Button -Root $termRoot -Name 'Hapus Pin Sertifikat Host' -TimeoutMs 5000
    $pinHint = Find-UiaRegex -Root $termRoot -Pattern 'Pin sertifikat host dihapus' -TimeoutMs 8000
    Check 'terminal menghapus pin sertifikat host' ($null -ne $pinHint) ''
    $connectCountAfter = Count-UiaRegex -Root $termRoot -Pattern 'Host terhubung: Host QA'
    Invoke-Button -Root $termRoot -Name 'Tes Koneksi Host' -TimeoutMs 5000
    Check 'terminal terhubung kembali dan mempelajari fingerprint baru' (Wait-UiaCountAbove -Root $termRoot -Pattern 'Host terhubung: Host QA' -Before $connectCountAfter -TimeoutMs 12000) ''
    Invoke-Button -Root $termRoot -Name 'Sinkronkan Sekarang' -TimeoutMs 5000
    Start-Sleep -Seconds 2
    $errAfterSync = Find-UiaRegex -Root $termRoot -Pattern 'Host menolak pesan|TLS LAN gagal' -TimeoutMs 1200
    Check 'sinkronisasi tetap berhasil setelah reset pin' ($null -eq $errAfterSync) ''
    Shot 'terminal-pin-baru-terhubung'

    # ---------- Sinkronisasi otomatis ----------
    Add-Product -MainHwnd $hostMain.Handle -MainRoot $hostRoot -ProcessId $hostProc.Id `
        -Barcode '8999999000035' -Name 'Produk Auto QA' -Cost '2000' -Sell '3500' -Stock '5'
    Check 'terminal buka menu Sinkronisasi untuk mode otomatis' (Select-Nav -MainRoot $termRoot -Title 'Sinkronisasi') ''
    Check 'terminal centang sinkron otomatis' (Set-Check -Root $termRoot -Name 'Sinkronkan otomatis setiap 3 detik (mode terminal)' -Want $true) ''
    $termAutoSaveCount = Count-UiaRegex -Root $termRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan'
    Invoke-Button -Root $termRoot -Name 'Simpan & Terapkan' -TimeoutMs 5000
    Check 'terminal menyimpan mode sinkron otomatis' (Wait-UiaCountAbove -Root $termRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan' -Before $termAutoSaveCount -TimeoutMs 10000) ''
    Start-Sleep -Seconds 9
    Check 'terminal buka Produk setelah sync otomatis' (Select-Nav -MainRoot $termRoot -Title 'Produk') ''
    $autoProd = Find-UiaRegex -Root $termRoot -Pattern 'Produk Auto QA' -TimeoutMs 15000
    Check 'produk baru host masuk ke terminal lewat sinkron otomatis' ($null -ne $autoProd) ''
    Shot 'terminal-sinkron-otomatis'
    Log 'SEMUA TAHAP SELESAI'
}
catch {
    $fatal = $_.Exception.Message
    Log "FATAL: $fatal"
    try { Shot 'fatal' } catch { }
}
finally {
    $report = [ordered]@{
        date = (Get-Date).ToString('o'); user = (whoami); fatal = $fatal; failures = $script:failures
        totalChecks = $checks.Count; passed = @($checks | Where-Object status -eq 'PASS').Count
        checks = @($checks.ToArray())
    }
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $hasil 'ui-checks.json') -Encoding UTF8
    if ($fatal) { exit 1 }
    if ($script:failures -gt 0) { exit 1 }
    exit 0
}
