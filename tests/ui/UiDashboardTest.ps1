# Dijalankan sebagai user lokal standar "qa" di Windows Sandbox.
# Menguji dasbor web pemilik LAN: aktif/nonaktif, HTTP/HTTPS, kode pasangan benar/salah,
# rate limit, serta tampilan ringkasan toko/stok menipis.
param(
    [Parameter(Mandatory = $true)][string]$Installer
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'UiTestLib.ps1')

$hasil = Join-Path $PSScriptRoot 'hasil-dashboard'
$shots = Join-Path $hasil 'screenshots'
New-Item -ItemType Directory -Force -Path $shots | Out-Null
$logPath = Join-Path $hasil 'ui-log.txt'
$checks = New-Object 'System.Collections.Generic.List[object]'
$script:failures = 0
$script:shotSeq = 0
$OwnerUser = 'pemilik'
$OwnerName = 'Budi Santoso'
$OwnerPass = 'HeePos2026'
$LanPort = '47841'
$DashPort = '47842'
$PairCode = 'DASH12345678'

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
            return $true
        }
        try { $ep.Collapse() } catch { }
    } catch { Log "combo '$Label' UIA gagal: $($_.Exception.Message)" }
    [UiNative]::Activate($MainHwnd)
    Start-Sleep -Milliseconds 150
    try { $combo.SetFocus() } catch { }
    [System.Windows.Forms.SendKeys]::SendWait('{HOME}')
    for ($i = 0; $i -lt $Index; $i++) { [System.Windows.Forms.SendKeys]::SendWait('{DOWN}') }
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Start-Sleep -Milliseconds 300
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
        if ((Count-UiaRegex -Root $Root -Pattern $Pattern) -gt $Before) { return $true }
        Start-Sleep -Milliseconds 250
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $false
}
function Dismiss-FirewallPrompt([int]$TimeoutMs = 4000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($w in @([UiNative]::TopWindows() | Where-Object { $_.Visible })) {
            if ($w.Title -notmatch '^(Windows Security|Keamanan Windows|Windows Firewall|Firewall Windows)$' -and $w.Title -notmatch 'Firewall') { continue }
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
            } catch { }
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
function Wait-WindowTitle([int]$ProcessId, [string]$Title, [int]$TimeoutMs = 10000) {
    return Wait-TopWindow -TimeoutMs $TimeoutMs -Description $Title -Predicate {
        param($w) $w.Pid -eq $ProcessId -and $w.Visible -and $w.Title -eq $Title
    }
}
function Wait-ProcessDialog([int]$ProcessId, [int]$TimeoutMs = 15000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($d in @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $ProcessId -and $_.Class -eq '#32770' })) { return $d }
        Start-Sleep -Milliseconds 250
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $null
}
function Select-ListItemMatching([object]$Root, [string]$Pattern, [int]$TimeoutMs = 6000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($el in @(Get-UiaAll -Root $Root -ControlType ([System.Windows.Automation.ControlType]::ListItem))) {
            try {
                if ([string]$el.Current.Name -match $Pattern) {
                    $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                    Start-Sleep -Milliseconds 250
                    return $true
                }
            } catch { }
        }
        $textEl = Find-UiaRegex -Root $Root -Pattern $Pattern -TimeoutMs 300
        if ($null -ne $textEl) {
            $node = $textEl
            $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
            for ($i = 0; $i -lt 6 -and $null -ne $node; $i++) {
                try {
                    if ($node.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem) {
                        $node.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                        Start-Sleep -Milliseconds 300
                        return $true
                    }
                } catch { }
                $node = $walker.GetParent($node)
            }
            try {
                Click-ElementPhysical -Element $textEl
                Start-Sleep -Milliseconds 300
                return $true
            } catch { }
        }
        Start-Sleep -Milliseconds 200
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $false
}
function Add-Product([IntPtr]$MainHwnd, [object]$MainRoot, [int]$ProcessId, [string]$Barcode, [string]$Name, [string]$Cost, [string]$Sell, [string]$Stock, [string]$MinStock) {
    Check "buka menu Produk ($Name)" (Select-Nav -MainRoot $MainRoot -Title 'Produk') ''
    $tambah = Find-UiaByName -Root $MainRoot -Name 'Tambah Produk' -TimeoutMs 8000 -ControlType ([System.Windows.Automation.ControlType]::Button)
    if ($null -eq $tambah) { throw "Tombol Tambah Produk tidak ditemukan ($Name)." }
    Invoke-Element -Element $tambah
    $dlg = Wait-AppWindow -ProcessId $ProcessId -Title 'Tambah Produk' -Exact -TimeoutMs 8000
    Check "dialog Tambah Produk terbuka ($Name)" ($null -ne $dlg) ''
    $droot = Uia-Root -Hwnd $dlg.Handle
    Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'BarcodeBox' -TimeoutMs 4000) -Value $Barcode
    Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'NameBox' -TimeoutMs 4000) -Value $Name
    Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'CostBox' -TimeoutMs 4000) -Value $Cost
    Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'SellBox' -TimeoutMs 4000) -Value $Sell
    Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'StockBox' -TimeoutMs 4000) -Value $Stock
    Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'MinStockBox' -TimeoutMs 4000) -Value $MinStock
    Start-Sleep -Milliseconds 250
    Invoke-Button -Root $droot -Name 'Simpan Produk' -TimeoutMs 5000
    Check "produk tersimpan ($Name)" (Wait-WindowGone -Hwnd $dlg.Handle -TimeoutMs 6000) ''
    Start-Sleep -Milliseconds 500
}
function Invoke-LocalHttp([string]$Url, [switch]$InsecureTls) {
    if ($InsecureTls) {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        [Net.ServicePointManager]::ServerCertificateValidationCallback = {
            param($sender, $certificate, $chain, $errors) $true
        }
    }
    $req = [Net.WebRequest]::Create($Url)
    $req.Method = 'GET'
    $req.Timeout = 5000
    $req.ReadWriteTimeout = 5000
    $req.Proxy = $null
    $req.KeepAlive = $false
    $resp = $null
    try {
        $resp = $req.GetResponse()
    } catch [Net.WebException] {
        $resp = $_.Exception.Response
        if ($null -eq $resp) { throw "Permintaan HTTP gagal: $($_.Exception.Message)" }
    }
    try {
        $code = [int]$resp.StatusCode
        $stream = $resp.GetResponseStream()
        $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8)
        try { $body = $reader.ReadToEnd() } finally { $reader.Dispose() }
        return [pscustomobject]@{ Status = $code; Body = $body }
    }
    finally { $resp.Close() }
}

$fatal = $null
try {
    $appExe = Join-Path $env:LOCALAPPDATA 'Programs\HeePOS\HeePOS.exe'
    Check 'installer tersedia' (Test-Path -LiteralPath $Installer) $Installer
    $install = Start-Process -FilePath $Installer -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=' -PassThru -Wait
    Check 'instalasi senyap berhasil' ($install.ExitCode -eq 0) "exit=$($install.ExitCode)"
    $app = Start-Process -FilePath $appExe -WorkingDirectory (Split-Path $appExe -Parent) -PassThru
    $auth = Wait-AppWindow -ProcessId $app.Id -Title 'Buat akun pemilik' -TimeoutMs 25000
    Check 'halaman Buat akun pemilik muncul' ($null -ne $auth) ''
    $authRoot = Uia-Root -Hwnd $auth.Handle
    $edits = @(Get-EditElementsSorted $authRoot)
    Check 'form akun pemilik punya 4 isian' ($edits.Count -ge 4) "count=$($edits.Count)"
    $values = @($OwnerUser, $OwnerName, $OwnerPass, $OwnerPass)
    for ($i = 0; $i -lt 4; $i++) { Set-UiaValue -Element $edits[$i] -Value $values[$i] }
    Start-Sleep -Milliseconds 300
    Invoke-Button -Root $authRoot -Name 'Buat akun' -TimeoutMs 5000
    Check 'akun pemilik dibuat' (Wait-WindowGone -Hwnd $auth.Handle -TimeoutMs 8000) ''
    $main = Wait-AppWindow -ProcessId $app.Id -Title 'HeePOS' -Exact -TimeoutMs 15000
    Check 'jendela utama terbuka' ($null -ne $main) ''
    Check 'prompt awal ditangani' (Resolve-StartupPrompts -ProcessId $app.Id -MainHwnd $main.Handle -TimeoutMs 20000) ''
    $mainRoot = Uia-Root -Hwnd $main.Handle

    Add-Product -MainHwnd $main.Handle -MainRoot $mainRoot -ProcessId $app.Id `
        -Barcode '8998888000011' -Name 'Produk Dashboard QA' -Cost '1000' -Sell '2000' -Stock '2' -MinStock '5'
    $prodEl = Find-UiaRegex -Root $mainRoot -Pattern 'Produk Dashboard QA' -TimeoutMs 8000
    Check 'produk stok menipis tampil di aplikasi' ($null -ne $prodEl) ''

    Check 'buka menu Sinkronisasi' (Select-Nav -MainRoot $mainRoot -Title 'Sinkronisasi') ''
    Check 'pilih mode Host LAN' (Select-ComboItem -Root $mainRoot -Label 'Mode perangkat' -ItemText 'Host LAN' -Index 1 -MainHwnd $main.Handle -ProcessId $app.Id) ''
    Check 'isi nama perangkat host' (Set-Field -Root $mainRoot -Label 'Nama perangkat' -Value 'Host Dashboard QA') ''
    Check 'isi port LAN' (Set-Field -Root $mainRoot -Label 'Port host LAN' -Value $LanPort) ''
    Check 'isi kode pasangan' (Set-Field -Root $mainRoot -Label 'Kode pasangan' -Value $PairCode) ''
    Check 'isi port dasbor' (Set-Field -Root $mainRoot -Label 'Port dasbor web pemilik' -Value $DashPort) ''
    Check 'centang aktifkan dasbor web' (Set-Check -Root $mainRoot -Name 'Aktifkan dasbor web pemilik di host (read-only, dilindungi token dasbor)' -Want $true) ''
    $saveCount = Count-UiaRegex -Root $mainRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan'
    Invoke-Button -Root $mainRoot -Name 'Simpan & Terapkan' -TimeoutMs 5000
    Check 'host menyimpan konfigurasi dasbor' (Wait-UiaCountAbove -Root $mainRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan' -Before $saveCount -TimeoutMs 10000) ''
    [void](Dismiss-FirewallPrompt -TimeoutMs 4000)
    $httpInfo = Find-UiaRegex -Root $mainRoot -Pattern "Dasbor web AKTIF: http://[^ ]+:$DashPort/\?code=[A-Za-z0-9]+" -TimeoutMs 8000
    Check 'dasbor web HTTP aktif tampil di host' ($null -ne $httpInfo) $(if ($httpInfo) { $httpInfo.Current.Name } else { '' })
    $dashCode = ''
    if ($null -ne $httpInfo) {
        $mCode = [regex]::Match([string]$httpInfo.Current.Name, '\?code=([A-Za-z0-9]+)')
        if ($mCode.Success) { $dashCode = $mCode.Groups[1].Value }
    }
    Check 'token dasbor terpisah dari kode pasangan' ($dashCode.Length -ge 16 -and $dashCode -ne $PairCode) "tokenLen=$($dashCode.Length) beda=$($dashCode -ne $PairCode)"
    Shot 'dashboard-http-aktif'

    $html = Invoke-LocalHttp "http://127.0.0.1:$DashPort/?code=$dashCode"
    Log ("html status=$($html.Status) len=$($html.Body.Length) head=" + $html.Body.Substring(0, [Math]::Min(500, $html.Body.Length)))
    Check 'GET / dengan kode benar mengembalikan 200' ($html.Status -eq 200) "status=$($html.Status)"
    Check 'HTML dasbor memuat nama toko' ($html.Body -match '<title>HeePOS - Toko</title>' -and $html.Body -match 'Dasbor pemilik LAN') ''
    Check 'HTML dasbor memuat ringkasan penjualan dan stok menipis' ($html.Body -match 'Penjualan hari ini' -and $html.Body -match 'Produk Dashboard QA' -and $html.Body -match 'Stok menipis: <b>1</b>') ''
    $api = Invoke-LocalHttp "http://127.0.0.1:$DashPort/api/summary?code=$dashCode"
    $apiJson = $api.Body | ConvertFrom-Json
    Check 'GET /api/summary mengembalikan JSON ringkasan benar' ($api.Status -eq 200 -and $apiJson.store -eq 'Toko' -and [int]$apiJson.low_stock -eq 1 -and [int]$apiJson.today.transactions -eq 0) $api.Body
    $missing = Invoke-LocalHttp "http://127.0.0.1:$DashPort/"
    Check 'tanpa kode ditolak 401' ($missing.Status -eq 401 -and $missing.Body -match 'Akses ditolak') "status=$($missing.Status)"
    $wrong = Invoke-LocalHttp "http://127.0.0.1:$DashPort/?code=SALAHKODE123"
    Check 'kode salah ditolak 401' ($wrong.Status -eq 401) "status=$($wrong.Status)"
    $pairOnDashboard = Invoke-LocalHttp "http://127.0.0.1:$DashPort/?code=$PairCode"
    Check 'kode pasangan sinkronisasi tidak membuka dasbor' ($pairOnDashboard.Status -eq 401) "status=$($pairOnDashboard.Status)"
    $reset = Invoke-LocalHttp "http://127.0.0.1:$DashPort/?code=$dashCode"
    Check 'kode benar setelah satu kegagalan tetap 200' ($reset.Status -eq 200) "status=$($reset.Status)"
    $lastWrong = $null
    for ($i = 1; $i -le 6; $i++) {
        $lastWrong = Invoke-LocalHttp "http://127.0.0.1:$DashPort/?code=SALAH$i"
    }
    Check 'percobaan kode salah berulang dibatasi 429' ($lastWrong.Status -eq 429 -and $lastWrong.Body -match 'Terlalu banyak percobaan') "status=$($lastWrong.Status)"
    Shot 'dashboard-http-rate-limit'

    Check 'centang HTTPS/TLS dasbor' (Set-Check -Root $mainRoot -Name 'Gunakan HTTPS/TLS untuk dasbor web' -Want $true) ''
    $saveCount2 = Count-UiaRegex -Root $mainRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan'
    Invoke-Button -Root $mainRoot -Name 'Simpan & Terapkan' -TimeoutMs 5000
    Check 'host menyimpan konfigurasi HTTPS dasbor' (Wait-UiaCountAbove -Root $mainRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan' -Before $saveCount2 -TimeoutMs 10000) ''
    [void](Dismiss-FirewallPrompt -TimeoutMs 4000)
    $httpsInfo = Find-UiaRegex -Root $mainRoot -Pattern "Dasbor web AKTIF: https://[^ ]+:$DashPort/\?code=$dashCode" -TimeoutMs 8000
    Check 'dasbor web HTTPS aktif tampil di host' ($null -ne $httpsInfo) $(if ($httpsInfo) { $httpsInfo.Current.Name } else { '' })
    Shot 'dashboard-https-aktif'
    $https = Invoke-LocalHttp "https://127.0.0.1:$DashPort/?code=$dashCode" -InsecureTls
    Check 'GET HTTPS kode benar mengembalikan 200 dan data toko' ($https.Status -eq 200 -and $https.Body -match '<title>HeePOS - Toko</title>' -and $https.Body -match 'Produk Dashboard QA') "status=$($https.Status)"
    $httpsWrong = Invoke-LocalHttp "https://127.0.0.1:$DashPort/api/summary?code=SALAHKODE" -InsecureTls
    Check 'GET HTTPS kode salah ditolak 401' ($httpsWrong.Status -eq 401) "status=$($httpsWrong.Status)"
    Shot 'dashboard-https-ok'

    # Multi-outlet: buat outlet + database terpisah lalu akses dasbor ?outlet=CBG.
    Check 'buka menu Lokasi Stok untuk outlet' (Select-Nav -MainRoot $mainRoot -Title 'Lokasi Stok') ''
    Invoke-Button -Root $mainRoot -Name 'Kelola Outlet & Outlet Aktif' -TimeoutMs 5000
    $outletDlg = Wait-WindowTitle -ProcessId $app.Id -Title 'Outlet / Toko' -TimeoutMs 8000
    Check 'dialog Outlet / Toko terbuka' ($null -ne $outletDlg) ''
    $outletRoot = Uia-Root -Hwnd $outletDlg.Handle
    Invoke-Button -Root $outletRoot -Name 'Tambah' -TimeoutMs 5000
    $addOutlet = Wait-WindowTitle -ProcessId $app.Id -Title 'Tambah Outlet' -TimeoutMs 8000
    Check 'dialog Tambah Outlet terbuka' ($null -ne $addOutlet) ''
    $addRoot = Uia-Root -Hwnd $addOutlet.Handle
    Set-UiaValue -Element (Find-EditNearLabel -Root $addRoot -Label 'Kode outlet') -Value 'CBG'
    Set-UiaValue -Element (Find-EditNearLabel -Root $addRoot -Label 'Nama outlet') -Value 'Cabang Dashboard QA'
    Invoke-Button -Root $addRoot -Name 'Simpan' -TimeoutMs 5000
    Check 'dialog Tambah Outlet tertutup' (Wait-WindowGone -Hwnd $addOutlet.Handle -TimeoutMs 6000) ''
    $outletRoot = Uia-Root -Hwnd $outletDlg.Handle
    Check 'outlet CBG tampil di daftar' (Select-ListItemMatching -Root $outletRoot -Pattern 'CBG') ''
    Invoke-Button -Root $outletRoot -Name 'Buat Database Terpisah' -TimeoutMs 5000
    $dbConfirm = Wait-ProcessDialog -ProcessId $app.Id -TimeoutMs 10000
    Check 'konfirmasi buat database outlet muncul' ($null -ne $dbConfirm) ''
    if ($dbConfirm) {
        $dbConfirmText = Get-DialogText -Hwnd $dbConfirm.Handle
        Log "konfirmasi outlet: title='$($dbConfirm.Title)' text='$dbConfirmText'"
        Check 'konfirmasi database outlet menyebut outlet CBG' ($dbConfirmText -match 'CBG') $dbConfirmText
        [void](Close-DialogButton -Hwnd $dbConfirm.Handle -Kind YES)
        [void](Wait-WindowGone -Hwnd $dbConfirm.Handle -TimeoutMs 5000)
    }
    $dbCreated = Find-UiaRegex -Root $outletRoot -Pattern 'Database outlet dibuat:' -TimeoutMs 10000
    Check 'database outlet terpisah berhasil dibuat' ($null -ne $dbCreated) $(if ($dbCreated) { $dbCreated.Current.Name } else { '' })
    Invoke-Button -Root $outletRoot -Name 'Tutup' -TimeoutMs 5000
    Start-Sleep -Milliseconds 400

    $outletHtml = Invoke-LocalHttp "https://127.0.0.1:$DashPort/?code=$dashCode&outlet=CBG" -InsecureTls
    Check 'dasbor HTTPS outlet CBG mengembalikan data outlet' ($outletHtml.Status -eq 200 -and
        $outletHtml.Body -match 'Cabang Dashboard QA' -and $outletHtml.Body -match 'Penjualan hari ini') "status=$($outletHtml.Status)"
    $outletApi = Invoke-LocalHttp "https://127.0.0.1:$DashPort/api/summary?code=$dashCode&outlet=CBG" -InsecureTls
    $outletJson = $outletApi.Body | ConvertFrom-Json
    Check 'API dasbor outlet CBG memakai database outlet' ($outletApi.Status -eq 200 -and $outletJson.store -eq 'Cabang Dashboard QA') $outletApi.Body
    $unknownOutlet = Invoke-LocalHttp "https://127.0.0.1:$DashPort/?code=$dashCode&outlet=TIDAKADA" -InsecureTls
    Check 'outlet tidak dikenal mengembalikan 404' ($unknownOutlet.Status -eq 404 -and $unknownOutlet.Body -match 'Outlet tidak ditemukan') "status=$($unknownOutlet.Status)"
    Shot 'dashboard-outlet-cbg'

    Check 'kembali ke Sinkronisasi untuk menonaktifkan dasbor' (Select-Nav -MainRoot $mainRoot -Title 'Sinkronisasi') ''
    Check 'hapus centang aktifkan dasbor web' (Set-Check -Root $mainRoot -Name 'Aktifkan dasbor web pemilik di host (read-only, dilindungi token dasbor)' -Want $false) ''
    $saveCount3 = Count-UiaRegex -Root $mainRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan'
    Invoke-Button -Root $mainRoot -Name 'Simpan & Terapkan' -TimeoutMs 5000
    Check 'host menyimpan penonaktifan dasbor' (Wait-UiaCountAbove -Root $mainRoot -Pattern 'Pengaturan sinkronisasi disimpan dan diterapkan' -Before $saveCount3 -TimeoutMs 10000) ''
    Start-Sleep -Milliseconds 700
    $stillActive = Find-UiaRegex -Root $mainRoot -Pattern 'Dasbor web AKTIF' -TimeoutMs 1200
    Check 'status Dasbor web AKTIF hilang setelah dinonaktifkan' ($null -eq $stillActive) ''
    $downFailed = $false
    try { [void](Invoke-LocalHttp "http://127.0.0.1:$DashPort/?code=$dashCode") } catch { $downFailed = $true }
    Check 'dasbor tidak lagi melayani permintaan setelah dinonaktifkan' $downFailed ''
    Shot 'dashboard-nonaktif'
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
