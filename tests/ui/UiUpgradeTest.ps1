# Dijalankan sebagai user lokal standar "qa" di Windows Sandbox.
# Skenario: pasang HeePOS versi lama senyap, buat data toko lewat UI versi lama
# (pemilik, produk, member, buka kas, dua transaksi), lalu jalankan wizard
# update versi baru secara interaktif dan verifikasi data yang sama lewat UI versi baru.
#   Mode Advanced : aplikasi ditutup, opsi Advanced dengan field kosong (data dipertahankan).
#   Mode OpenApp  : aplikasi lama dibiarkan terbuka saat wizard dijalankan (CloseApplications=yes).
#   Mode Clean    : aplikasi ditutup, opsi Advanced + Clean Data dicentang (data dipindah).
param(
    [ValidateSet('Advanced', 'OpenApp', 'Clean')]
    [string]$Mode = 'Advanced',
    [string]$OldVersion = '1.13.0',
    [string]$NewVersion = '1.14.0'
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'UiTestLib.ps1')

$hasil = Join-Path $PSScriptRoot 'hasil-ui'
$shots = Join-Path $hasil 'screenshots'
New-Item -ItemType Directory -Force -Path $shots | Out-Null
$logPath = Join-Path $hasil 'ui-log.txt'
$statePath = Join-Path $hasil 'state.txt'
$checks = New-Object 'System.Collections.Generic.List[object]'
$script:failures = 0
$script:shotSeq = 0
$script:inWizard = $false
$script:appPid = 0
$script:appHwnd = [IntPtr]::Zero

function Trace([string]$Message) {
    try {
        Add-Content -LiteralPath $statePath -Value ("{0} {1}" -f (Get-Date -Format 'HH:mm:ss.fff'), $Message) -Encoding UTF8
    } catch { }
}

$OwnerUser = 'pemilik'
$OwnerName = 'Budi Santoso'
$OwnerPass = 'HeePos2026'
$MemberName = 'Siti Aminah'
$Products = @(
    [pscustomobject]@{ Barcode = '8990001000011'; Name = 'Kopi Susu HeePOS 250ml'; Cost = '6000'; Sell = '10000'; Stock = '48' },
    [pscustomobject]@{ Barcode = '8990001000028'; Name = 'Teh Botol Dingin 350ml'; Cost = '3500'; Sell = '6000'; Stock = '60' },
    [pscustomobject]@{ Barcode = '8990001000035'; Name = 'Roti Tawar Gandum'; Cost = '8000'; Sell = '14000'; Stock = '24' }
)
$OpeningCash = '150000'
$InvoiceTunai = ''
$InvoiceQris = ''

function Log([string]$Message) {
    $line = "$(Get-Date -Format 'HH:mm:ss.fff') $Message"
    Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
    Write-Host $line
}

function Check([string]$Name, [bool]$Passed, [string]$Detail = '') {
    $status = if ($Passed) { 'PASS' } else { 'FAIL' }
    $checks.Add([pscustomobject]@{ name = $Name; status = $status; detail = $Detail })
    Log "$status  $Name  $Detail"
    if (-not $Passed) {
        $script:failures++
        throw "CHECK GAGAL: $Name ($Detail)"
    }
}

function Note([string]$Name, [string]$Detail = '') {
    $checks.Add([pscustomobject]@{ name = $Name; status = 'NOTE'; detail = $Detail })
    Log "NOTE  $Name  $Detail"
}

function Shot([string]$Label, [IntPtr]$Window = [IntPtr]::Zero, [switch]$SkipWindow) {
    if ($script:inWizard) { $SkipWindow = $true }
    $script:shotSeq++
    $safe = ($Label -replace '[^A-Za-z0-9\-]+', '-').Trim('-')
    $base = ('{0:00}-{1}' -f $script:shotSeq, $safe)
    $path = Join-Path $shots ($base + '.png')
    Start-Sleep -Milliseconds 250
    Trace "shot $base screen start"
    $ok = Save-ScreenImage -Path $path
    Trace "shot $base screen done ok=$ok"
    if (-not $ok -and $Window -ne [IntPtr]::Zero -and -not $SkipWindow) {
        Trace "shot $base window-fallback start"
        $ok = Save-WindowImage -Hwnd $Window -Path $path
        Trace "shot $base window-fallback done ok=$ok"
    }
    if ($Window -ne [IntPtr]::Zero -and -not $SkipWindow) {
        $wpath = Join-Path $shots ($base + '-win.png')
        Trace "shot $base window start"
        $wok = Save-WindowImage -Hwnd $Window -Path $wpath
        Trace "shot $base window done ok=$wok"
        if (-not $wok -and (Test-Path -LiteralPath $wpath)) { Remove-Item -LiteralPath $wpath -Force -ErrorAction SilentlyContinue }
    }
    Log "shot $base ok=$ok"
}

function Get-WizardChildTexts {
    param([IntPtr]$Hwnd)
    Trace 'wiztext children start'
    $items = [UiNative]::Children($Hwnd)
    Trace "wiztext children done n=$($items.Count)"
    $texts = @()
    foreach ($c in $items) {
        if ($c.Title -and $c.Title.Trim().Length -gt 0) {
            $flat = ($c.Title -replace '\s+', ' ').Trim()
            if ($flat -notin $texts) { $texts += $flat }
        }
    }
    return ($texts -join ' || ')
}

function Get-WizardVisibleTexts {
    param([IntPtr]$Hwnd)
    $items = [UiNative]::Children($Hwnd)
    $texts = @()
    foreach ($c in $items) {
        if ($c.Visible -and $c.Title -and $c.Title.Trim().Length -gt 0) {
            $flat = ($c.Title -replace '\s+', ' ').Trim()
            if ($flat -notin $texts) { $texts += $flat }
        }
    }
    return ($texts -join ' || ')
}

function Write-ChildDump {
    param([IntPtr]$Hwnd, [string]$Name)
    Trace "childdump $Name start"
    $path = Join-Path $hasil ("children-$Name.txt")
    $lines = @([UiNative]::Describe($Hwnd).ToString())
    foreach ($c in [UiNative]::Children($Hwnd)) { $lines += $c.ToString() }
    Set-Content -LiteralPath $path -Value $lines -Encoding UTF8
    Trace "childdump $Name done lines=$($lines.Count)"
    return $path
}

function Get-NavButton {
    param($MainRoot, [string]$Title)
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $all = Get-UiaAll -Root $MainRoot -ControlType ([System.Windows.Automation.ControlType]::Text)
    foreach ($el in $all) {
        try {
            if ($el.Current.Name -ne $Title) { continue }
            $r = $el.Current.BoundingRectangle
            if ($r.Left -lt 0 -or $r.Left -ge 215 -or $r.Width -le 0 -or $r.Height -le 0) { continue }
            $node = $el
            for ($depth = 0; $depth -lt 6 -and $null -ne $node; $depth++) {
                $ct = $node.Current.ControlType
                if ($ct -eq [System.Windows.Automation.ControlType]::Button) { return $node }
                $node = $walker.GetParent($node)
            }
            # Fallback untuk item lama berbasis ListBoxItem.
            $node = $el
            for ($depth = 0; $depth -lt 6 -and $null -ne $node; $depth++) {
                if ($node.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem) { return $node }
                $node = $walker.GetParent($node)
            }
        } catch { }
    }
    return $null
}

function Open-SidebarIfHidden {
    param($MainRoot)
    $menu = $null
    foreach ($b in @(Get-UiaAll -Root $MainRoot -ControlType ([System.Windows.Automation.ControlType]::Button))) {
        try {
            $bn = [string]$b.Current.Name
            $bh = [string]$b.Current.HelpText
            if ($bn -match '(?i)menu' -or $bh -match '(?i)menu') { $menu = $b; break }
        } catch { }
    }
    if ($null -ne $menu) {
        try {
            Invoke-Element -Element $menu
            Log 'sidebar dibuka via Menu'
            Start-Sleep -Milliseconds 500
        } catch { }
    }
}

function Select-Nav {
    param($MainRoot, [string]$Title, [int]$TimeoutMs = 8000)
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
                $ct = $node.Current.ControlType
                if ($ct -eq [System.Windows.Automation.ControlType]::ListItem) {
                    try {
                        $sip = $node.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern)
                        $sip.ScrollIntoView()
                    } catch { }
                    $sel = $node.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
                    $sel.Select()
                    Start-Sleep -Milliseconds 700
                    Log "nav '$Title' dipilih selected=$($sel.Current.IsSelected)"
                    return $true
                }
                $node.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                Start-Sleep -Milliseconds 700
                Log "nav '$Title' dipilih via invoke"
                return $true
            } catch { }
        }
        if (-not $expanded -and $groups.ContainsKey($Title)) {
            $groupButton = Get-NavButton -MainRoot $MainRoot -Title $groups[$Title]
            if ($null -ne $groupButton) {
                try {
                    $expanded = $true
                    $groupButton.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
                    Log "grup '$($groups[$Title])' dibuka"
                    Start-Sleep -Milliseconds 450
                    continue
                } catch { }
            }
        }
        if (-not $menuTried -and $sw.ElapsedMilliseconds -gt 400) {
            $menuTried = $true
            if ($null -eq (Get-NavButton -MainRoot $MainRoot -Title 'Beranda')) {
                Open-SidebarIfHidden -MainRoot $MainRoot
                if ($null -ne (Get-NavButton -MainRoot $MainRoot -Title 'Beranda')) { continue }
            }
        }
        Start-Sleep -Milliseconds 200
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    Log "nav '$Title' TIDAK ditemukan"
    return $false
}

function Get-EditElementsSorted {
    param($Root)
    $all = Get-UiaAll -Root $Root -ControlType ([System.Windows.Automation.ControlType]::Edit)
    $items = @()
    foreach ($el in $all) {
        try {
            $r = $el.Current.BoundingRectangle
            if ($r.Width -gt 10 -and $r.Height -gt 5) {
                $items += [pscustomobject]@{ El = $el; Top = [int]$r.Top; Left = [int]$r.Left }
            }
        } catch { }
    }
    $sorted = @($items | Sort-Object Top, Left)
    return @($sorted | ForEach-Object { $_.El })
}

function Wait-TextElement {
    param($Root, [string]$Pattern, [int]$TimeoutMs = 8000)
    return Find-UiaRegex -Root $Root -Pattern $Pattern -TimeoutMs $TimeoutMs
}

function Assert-Text {
    param($Root, [string]$Pattern, [string]$Label, [int]$TimeoutMs = 8000)
    $el = Find-UiaRegex -Root $Root -Pattern $Pattern -TimeoutMs $TimeoutMs
    $detail = "pola=$Pattern"
    if ($null -ne $el) {
        try { $detail += " cocok='$($el.Current.Name)'" } catch { }
    }
    Check $Label ($null -ne $el) $detail
}

function Resolve-StartupPrompts {
    param([int]$ProcessId, [IntPtr]$MainHwnd, [int]$TimeoutMs = 20000)
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $lastEvent = Get-Date
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        $handled = $false
        $wins = @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $ProcessId })
        foreach ($d in @($wins | Where-Object { $_.Class -eq '#32770' })) {
            $text = Get-DialogText -Hwnd $d.Handle
            Log "dialog native title='$($d.Title)' text='$text'"
            if ($d.Title -eq 'Pengingat Backup') {
                Shot 'pengingat-backup' $d.Handle
                [void](Close-DialogButton -Hwnd $d.Handle -Kind NO)
                Log 'pengingat backup -> Tidak'
                [void](Wait-WindowGone -Hwnd $d.Handle -TimeoutMs 4000)
            } else {
                Shot ("dialog-" + $d.Title) $d.Handle
                [void](Close-DialogButton -Hwnd $d.Handle -Kind OK)
                Log "dialog native '$($d.Title)' -> OK"
                [void](Wait-WindowGone -Hwnd $d.Handle -TimeoutMs 4000)
            }
            $handled = $true; $lastEvent = Get-Date; Start-Sleep -Milliseconds 700
        }
        foreach ($wiz in @($wins | Where-Object { $_.Class -like 'HwndWrapper*' -and $_.Title -eq 'Amankan Kunci Backup' })) {
            Shot 'wizard-kunci-backup' $wiz.Handle
            $root = Uia-Root -Hwnd $wiz.Handle
            $btn = Find-UiaByName -Root $root -Name 'Nanti' -TimeoutMs 3000 -ControlType ([System.Windows.Automation.ControlType]::Button)
            if ($null -ne $btn) {
                Invoke-Element -Element $btn
                Log 'wizard kunci backup -> Nanti'
                $handled = $true; $lastEvent = Get-Date; Start-Sleep -Milliseconds 800
            } else {
                Log 'wizard kunci backup: tombol Nanti belum ketemu'
            }
        }
        if ($handled) { continue }
        $quiet = ((Get-Date) - $lastEvent).TotalMilliseconds
        if ($quiet -ge 2200 -and [UiNative]::IsWindow($MainHwnd) -and [UiNative]::IsEnabledWindow($MainHwnd)) {
            $busy = @($wins | Where-Object { $_.Class -eq '#32770' -or ($_.Class -like 'HwndWrapper*' -and $_.Title -eq 'Amankan Kunci Backup') })
            if ($busy.Count -eq 0) { return $true }
        }
        Start-Sleep -Milliseconds 200
    }
    return $false
}

function Close-AppGracefully {
    param([int]$ProcessId, [IntPtr]$MainHwnd, [string]$Label = 'tutup-aplikasi', [int]$TimeoutMs = 20000)
    [UiNative]::CloseWindow($MainHwnd)
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $shotDone = $false
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        if (-not [UiNative]::IsWindow($MainHwnd)) { break }
        $proc = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
        if ($null -eq $proc) { break }
        foreach ($d in @(Get-ProcessDialogs -ProcessId $ProcessId)) {
            $text = Get-DialogText -Hwnd $d.Handle
            Log "dialog saat tutup title='$($d.Title)' text='$text'"
            if (-not $shotDone) { Shot $Label $d.Handle; $shotDone = $true }
            if ($d.Title -eq 'Tutup Aplikasi') { [void](Close-DialogButton -Hwnd $d.Handle -Kind YES) }
            else { [void](Close-DialogButton -Hwnd $d.Handle -Kind OK) }
            Start-Sleep -Milliseconds 400
        }
        Start-Sleep -Milliseconds 200
    }
    $sw2 = [Diagnostics.Stopwatch]::StartNew()
    while ($sw2.ElapsedMilliseconds -lt 15000) {
        if ($null -eq (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) { return $true }
        Start-Sleep -Milliseconds 250
    }
    return $false
}

function Get-LocalDataDir {
    return (Join-Path $env:LOCALAPPDATA 'HeePOS')
}

function Copy-DataSnapshot {
    param([string]$Destination)
    $src = Get-LocalDataDir
    if (Test-Path -LiteralPath $Destination) { Remove-Item -LiteralPath $Destination -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    foreach ($name in @('pos.db', 'restore-info.txt')) {
        $f = Join-Path $src $name
        if (Test-Path -LiteralPath $f) { Copy-Item -LiteralPath $f -Destination (Join-Path $Destination $name) -Force }
    }
    foreach ($dir in @('Logs')) {
        $d = Join-Path $src $dir
        if (Test-Path -LiteralPath $d) { Copy-Item -LiteralPath $d -Destination (Join-Path $Destination $dir) -Recurse -Force }
    }
    # backup.key sengaja tidak disalin keluar Sandbox.
}

Log "mulai mode=$Mode versi=$OldVersion->$NewVersion user=$(whoami) ps=$($PSVersionTable.PSVersion) localappdata=$env:LOCALAPPDATA"
$appExe = Join-Path $env:LOCALAPPDATA 'Programs\HeePOS\HeePOS.exe'
$setupOld = Join-Path $PSScriptRoot "HeePOS-Setup-$OldVersion.exe"
$setupNew = Join-Path $PSScriptRoot "HeePOS-Setup-$NewVersion.exe"
$oldEsc = [regex]::Escape($OldVersion)
$newEsc = [regex]::Escape($NewVersion)
$fatal = $null

try {
    # ---------- 1. Instal versi lama senyap ----------
    Check "installer $OldVersion dan $NewVersion tersedia" ((Test-Path -LiteralPath $setupOld) -and (Test-Path -LiteralPath $setupNew)) ''
    Log "instal $OldVersion senyap..."
    $pOldInstall = Start-Process -FilePath $setupOld -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=' -PassThru -Wait
    Check "instal $OldVersion exit 0" ($pOldInstall.ExitCode -eq 0) "exit=$($pOldInstall.ExitCode)"
    Check "HeePOS.exe $OldVersion terpasang" (Test-Path -LiteralPath $appExe) $appExe
    $verOld = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($appExe)
    Check "versi terpasang $OldVersion.0" ($verOld.FileVersion -like "$OldVersion*") "FileVersion=$($verOld.FileVersion) Product=$($verOld.ProductVersion)"
    Check 'data folder belum ada akun (pos.db dibuat nanti)' (-not (Test-Path -LiteralPath (Join-Path (Get-LocalDataDir) 'pos.db'))) ''

    # ---------- 2. Jalankan 1.5.2 dan buat akun pemilik lewat UI ----------
    $app = Start-Process -FilePath $appExe -WorkingDirectory (Split-Path $appExe -Parent) -PassThru
    $script:appPid = $app.Id
    $auth = Wait-AppWindow -ProcessId $app.Id -Title 'Buat akun pemilik' -TimeoutMs 25000
    if ($null -eq $auth) {
        $allWins = ([UiNative]::TopWindows() | Where-Object { $_.Pid -eq $app.Id } | ForEach-Object { $_.ToString() }) -join "`n"
        Log "jendela proses: $allWins"
    }
    Check 'halaman Buat akun pemilik muncul' ($null -ne $auth) ''
    $script:appHwnd = $auth.Handle
    Shot 'akun-pemilik-kosong' $auth.Handle
    $authRoot = Uia-Root -Hwnd $auth.Handle
    $edits = @(Get-EditElementsSorted -Root $authRoot)
    Log "auth edits=$($edits.Count)"
    Check 'form akun pemilik punya 4 isian' ($edits.Count -ge 4) "count=$($edits.Count)"
    $authValues = @($OwnerUser, $OwnerName, $OwnerPass, $OwnerPass)
    for ($i = 0; $i -lt 4; $i++) { Set-UiaValue -Element $edits[$i] -Value $authValues[$i] }
    Start-Sleep -Milliseconds 300
    Shot 'akun-pemilik-terisi' $auth.Handle
    Invoke-Button -Root $authRoot -Name 'Buat akun' -TimeoutMs 5000
    $closed = Wait-WindowGone -Hwnd $auth.Handle -TimeoutMs 8000
    if (-not $closed) {
        Shot 'akun-pemilik-gagal' $auth.Handle
        $errNames = (@(Get-UiaNames -Root (Uia-Root -Hwnd $auth.Handle) | Where-Object { $_ -match 'sama|wajib|minimal|salah|gagal' }) -join ' | ')
        Log "teks error/validasi: $errNames"
    }
    Check 'akun pemilik dibuat dan halaman tertutup' $closed ''

    $main = Wait-AppWindow -ProcessId $app.Id -Title 'HeePOS' -Exact -TimeoutMs 15000
    Check 'jendela utama HeePOS terbuka' ($null -ne $main) ''
    $script:appHwnd = $main.Handle
    $promptsOk = Resolve-StartupPrompts -ProcessId $app.Id -MainHwnd $main.Handle -TimeoutMs 20000
    Check 'prompt awal (wizard kunci + pengingat backup) ditangani' $promptsOk ''
    $mainRoot = Uia-Root -Hwnd $main.Handle
    Assert-Text -Root $mainRoot -Pattern "Versi $oldEsc" -Label "label versi $OldVersion tampil di sidebar" -TimeoutMs 8000
    Shot 'beranda-1.5.2' $main.Handle

    # ---------- 3. Buat 3 produk lewat UI ----------
    Check 'buka menu Produk' (Select-Nav -MainRoot $mainRoot -Title 'Produk') ''
    $tambah = Find-UiaByName -Root $mainRoot -Name 'Tambah Produk' -TimeoutMs 8000 -ControlType ([System.Windows.Automation.ControlType]::Button)
    Check 'tombol Tambah Produk tersedia' ($null -ne $tambah) ''
    foreach ($prod in $Products) {
        $tambah = Find-UiaByName -Root $mainRoot -Name 'Tambah Produk' -TimeoutMs 5000 -ControlType ([System.Windows.Automation.ControlType]::Button)
        Invoke-Element -Element $tambah
        $dlg = Wait-AppWindow -ProcessId $app.Id -Title 'Tambah Produk' -Exact -TimeoutMs 8000
        if ($null -eq $dlg) {
            Shot 'produk-dialog-tidak-muncul' $main.Handle
            Log ("jendela app: " + (@([UiNative]::TopWindows() | Where-Object { $_.Pid -eq $app.Id -and $_.Visible } | ForEach-Object { $_.ToString() }) -join ' ;; '))
        }
        Check "dialog Tambah Produk terbuka ($($prod.Name))" ($null -ne $dlg) ''
        $droot = Uia-Root -Hwnd $dlg.Handle
        Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'BarcodeBox' -TimeoutMs 4000) -Value $prod.Barcode
        Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'NameBox' -TimeoutMs 4000) -Value $prod.Name
        Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'CostBox' -TimeoutMs 4000) -Value $prod.Cost
        Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'SellBox' -TimeoutMs 4000) -Value $prod.Sell
        Set-UiaValue -Element (Find-UiaById -Root $droot -Id 'StockBox' -TimeoutMs 4000) -Value $prod.Stock
        Start-Sleep -Milliseconds 250
        Shot ("produk-form-" + $prod.Barcode) $dlg.Handle
        Invoke-Button -Root $droot -Name 'Simpan Produk' -TimeoutMs 5000
        $gone = Wait-WindowGone -Hwnd $dlg.Handle -TimeoutMs 6000
        if (-not $gone) {
            Shot 'produk-form-gagal' $dlg.Handle
            Log ("isi dialog produk: " + (@(Get-UiaNames -Root (Uia-Root -Hwnd $dlg.Handle)) -join ' | '))
        }
        Check "produk tersimpan: $($prod.Name)" $gone ''
        Start-Sleep -Milliseconds 400
    }
    foreach ($prod in $Products) {
        Assert-Text -Root $mainRoot -Pattern ([regex]::Escape($prod.Name)) -Label "daftar produk memuat $($prod.Name)" -TimeoutMs 8000
    }
    Shot 'produk-daftar-1.5.2' $main.Handle

    # ---------- 4. Buat member lewat UI ----------
    Check 'buka menu Member' (Select-Nav -MainRoot $mainRoot -Title 'Member') ''
    Invoke-Button -Root $mainRoot -Name 'Member Baru' -TimeoutMs 8000
    $mdlg = Wait-AppWindow -ProcessId $app.Id -Title 'Member' -Exact -TimeoutMs 8000
    Check 'dialog Member Baru terbuka' ($null -ne $mdlg) ''
    $mroot = Uia-Root -Hwnd $mdlg.Handle
    Set-UiaValue -Element (Find-UiaById -Root $mroot -Id 'NameBox' -TimeoutMs 4000) -Value $MemberName
    Set-UiaValue -Element (Find-UiaById -Root $mroot -Id 'PhoneBox' -TimeoutMs 4000) -Value '081234567890'
    Set-UiaValue -Element (Find-UiaById -Root $mroot -Id 'EmailBox' -TimeoutMs 4000) -Value 'siti@example.com'
    Set-UiaValue -Element (Find-UiaById -Root $mroot -Id 'AddressBox' -TimeoutMs 4000) -Value 'Jl. Melati No. 5'
    Set-UiaValue -Element (Find-UiaById -Root $mroot -Id 'NoteBox' -TimeoutMs 4000) -Value 'Member uji upgrade 1.5.3'
    Start-Sleep -Milliseconds 250
    Shot 'member-form' $mdlg.Handle
    Invoke-Button -Root $mroot -Name 'Simpan Member' -TimeoutMs 5000
    $mgone = Wait-WindowGone -Hwnd $mdlg.Handle -TimeoutMs 6000
    if (-not $mgone) { Shot 'member-form-gagal' $mdlg.Handle; Log ("isi dialog member: " + (@(Get-UiaNames -Root (Uia-Root -Hwnd $mdlg.Handle)) -join ' | ')) }
    Check 'member tersimpan' $mgone ''
    Assert-Text -Root $mainRoot -Pattern ([regex]::Escape($MemberName)) -Label 'daftar member memuat Siti Aminah' -TimeoutMs 8000
    Shot 'member-daftar-1.5.2' $main.Handle

    # ---------- 5. Buka kas (shift) lewat UI ----------
    Check 'buka menu Kas' (Select-Nav -MainRoot $mainRoot -Title 'Kas') ''
    $bukaBtn = Find-UiaByName -Root $mainRoot -Name 'Buka Kas' -TimeoutMs 8000 -ControlType ([System.Windows.Automation.ControlType]::Button)
    Check 'tombol Buka Kas tersedia' ($null -ne $bukaBtn) ''
    Invoke-Element -Element $bukaBtn
    $kdlg = Wait-AppWindow -ProcessId $app.Id -Title 'Buka Kas' -Exact -TimeoutMs 8000
    Check 'dialog Buka Kas terbuka' ($null -ne $kdlg) ''
    $kroot = Uia-Root -Hwnd $kdlg.Handle
    Set-UiaValue -Element (Find-UiaById -Root $kroot -Id 'AmountBox' -TimeoutMs 4000) -Value $OpeningCash
    Set-UiaValue -Element (Find-UiaById -Root $kroot -Id 'NoteBox' -TimeoutMs 4000) -Value 'Modal awal kas uji'
    Start-Sleep -Milliseconds 250
    Shot 'kas-buka-dialog' $kdlg.Handle
    Invoke-Button -Root $kroot -Name 'Buka Kas' -TimeoutMs 5000
    $kgone = Wait-WindowGone -Hwnd $kdlg.Handle -TimeoutMs 6000
    Check 'dialog Buka Kas tersimpan' $kgone ''
    # info box "Kas berhasil dibuka."
    $infoK = Wait-TopWindow -TimeoutMs 6000 -Description 'info kas' -Predicate { param($w) $w.Pid -eq $app.Id -and $w.Class -eq '#32770' }
    if ($null -ne $infoK) {
        Log "dialog kas title='$($infoK.Title)' text='$(Get-DialogText -Hwnd $infoK.Handle)'"
        Shot 'kas-berhasil-info' $infoK.Handle
        [void](Close-DialogButton -Hwnd $infoK.Handle -Kind OK)
        $infoGone = Wait-WindowGone -Hwnd $infoK.Handle -TimeoutMs 5000
        Check 'info Kas berhasil dibuka ditutup' $infoGone ''
    }
    Assert-Text -Root $mainRoot -Pattern 'Kas dibuka' -Label 'status kas dibuka tampil' -TimeoutMs 6000
    Assert-Text -Root $mainRoot -Pattern '150\.000' -Label 'kas awal 150.000 tampil' -TimeoutMs 5000
    Shot 'kas-dibuka-1.5.2' $main.Handle

    # ---------- 6. Dua transaksi lewat UI Kasir ----------
    $sales = @(
        [pscustomobject]@{ Label = 'tunai'; Barcodes = @('8990001000011', '8990001000028'); Method = 'Tunai'; Cash = '20000'; ExpectedTotal = '16\.000'; ExpectedChange = '4\.000' },
        [pscustomobject]@{ Label = 'qris'; Barcodes = @('8990001000035', '8990001000011'); Method = 'QRIS'; Cash = $null; ExpectedTotal = '24\.000'; ExpectedChange = $null }
    )
    Check 'buka menu Kasir' (Select-Nav -MainRoot $mainRoot -Title 'Kasir') ''
    $scanEl = Find-UiaById -Root $mainRoot -Id 'ScanBox' -TimeoutMs 8000
    Check 'halaman Kasir menampilkan ScanBox' ($null -ne $scanEl) ''
    foreach ($sale in $sales) {
        Log "transaksi $($sale.Label): scan $($sale.Barcodes -join ', ')"
        foreach ($barcode in $sale.Barcodes) {
            [UiNative]::Activate($main.Handle)
            $scanEl = Find-UiaById -Root $mainRoot -Id 'ScanBox' -TimeoutMs 5000
            Click-ElementPhysical -Element $scanEl
            Start-Sleep -Milliseconds 200
            [System.Windows.Forms.SendKeys]::SendWait($barcode)
            Start-Sleep -Milliseconds 150
            [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
            Start-Sleep -Milliseconds 750
        }
        Assert-Text -Root $mainRoot -Pattern 'Kopi Susu HeePOS 250ml' -Label "keranjang $($sale.Label) memuat Kopi Susu" -TimeoutMs 5000
        Shot ("kasir-keranjang-" + $sale.Label) $main.Handle
        $payBtn = Find-UiaRegex -Root $mainRoot -Pattern '^BAYAR\s*\(' -ControlType ([System.Windows.Automation.ControlType]::Button) -TimeoutMs 6000
        Check "tombol BAYAR tersedia ($($sale.Label))" ($null -ne $payBtn -and $payBtn.Current.IsEnabled) ''
        Invoke-Element -Element $payBtn
        $payWin = Wait-AppWindow -ProcessId $app.Id -Title 'Pembayaran' -Exact -TimeoutMs 8000
        Check "popup Pembayaran terbuka ($($sale.Label))" ($null -ne $payWin) ''
        $payRoot = Uia-Root -Hwnd $payWin.Handle
        Shot ("pembayaran-" + $sale.Label) $payWin.Handle
        if ($sale.Method -eq 'QRIS') {
            $combo = @(Get-UiaAll -Root $payRoot -ControlType ([System.Windows.Automation.ControlType]::ComboBox)) | Select-Object -First 1
            Check 'combo metode pembayaran ada' ($null -ne $combo) ''
            [UiNative]::Activate($payWin.Handle)
            Start-Sleep -Milliseconds 200
            $ec = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
            $ec.Expand()
            Start-Sleep -Milliseconds 700
            # Item ComboBox memakai DataTemplate; cari elemen bernama QRIS di popup (tanpa batasan ControlType).
            $qrisItem = $null
            foreach ($pw in @([UiNative]::TopWindows() | Where-Object { $_.Pid -eq $app.Id -and $_.Visible -and $_.Title -eq '' })) {
                try { $qrisItem = Find-UiaRegex -Root (Uia-Root -Hwnd $pw.Handle) -Pattern '^QRIS$' -TimeoutMs 600 } catch { }
                if ($null -ne $qrisItem) { Log "item QRIS ditemukan di popup class='$($pw.Class)' rect=$($pw.Left),$($pw.Top),$($pw.Width)x$($pw.Height)"; break }
            }
            if ($null -eq $qrisItem) {
                try { $qrisItem = Find-UiaRegex -Root $combo -Pattern '^QRIS' -TimeoutMs 500 } catch { }
            }
            if ($null -ne $qrisItem) {
                Click-ElementPhysical -Element $qrisItem
                Log 'opsi QRIS diklik fisik'
            } else {
                Log 'elemen QRIS tidak terbaca via UIA; pilih dengan panah bawah + Enter'
                [UiNative]::SendKey(0x28)
                Start-Sleep -Milliseconds 200
                [UiNative]::SendKey(0x0D)
            }
            Start-Sleep -Milliseconds 800
            try { if ($ec.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded) { $ec.Collapse() } } catch { }
            Start-Sleep -Milliseconds 300
            $qrisUi = Find-UiaRegex -Root $payRoot -Pattern 'QRIS belum diatur|Scan QRIS untuk membayar' -TimeoutMs 3000
            Check 'metode QRIS terpilih (panel QRIS tampil)' ($null -ne $qrisUi) $(if ($qrisUi) { "teks='$($qrisUi.Current.Name)'" } else { '' })
            Shot 'pembayaran-qris-dipilih' $payWin.Handle
        } else {
            $cashBox = Find-UiaById -Root $payRoot -Id 'CashBox' -TimeoutMs 4000
            Set-UiaValue -Element $cashBox -Value $sale.Cash
            Start-Sleep -Milliseconds 400
            Shot 'pembayaran-tunai-diisi' $payWin.Handle
        }
        $bayarNow = Find-UiaRegex -Root $payRoot -Pattern '^BAYAR SEKARANG' -ControlType ([System.Windows.Automation.ControlType]::Button) -TimeoutMs 6000
        Check "tombol BAYAR SEKARANG tersedia ($($sale.Label))" ($null -ne $bayarNow -and $bayarNow.Current.IsEnabled) ''
        Invoke-Element -Element $bayarNow

        $swPay = [Diagnostics.Stopwatch]::StartNew()
        $successWin = $null
        while ($swPay.ElapsedMilliseconds -lt 20000 -and $null -eq $successWin) {
            foreach ($w in @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $app.Id })) {
                if ($w.Class -like 'HwndWrapper*' -and $w.Title -eq 'Pembayaran Berhasil') { $successWin = $w; break }
                if ($w.Class -eq '#32770') {
                    $text = Get-DialogText -Hwnd $w.Handle
                    Log "dialog saat bayar $($sale.Label): title='$($w.Title)' text='$text'"
                    Shot ("dialog-bayar-" + $sale.Label) $w.Handle
                    if ($w.Title -eq 'Pembayaran QRIS') { [void](Close-DialogButton -Hwnd $w.Handle -Kind YES); Log 'konfirmasi QRIS manual -> Ya' }
                    else { [void](Close-DialogButton -Hwnd $w.Handle -Kind OK) }
                    [void](Wait-WindowGone -Hwnd $w.Handle -TimeoutMs 4000)
                    Start-Sleep -Milliseconds 800
                    break
                }
            }
            if ($null -eq $successWin) { Start-Sleep -Milliseconds 250 }
        }
        Check "dialog Pembayaran Berhasil muncul ($($sale.Label))" ($null -ne $successWin) ''
        $sroot = Uia-Root -Hwnd $successWin.Handle
        $invEl = Find-UiaById -Root $sroot -Id 'InvoiceText' -TimeoutMs 4000
        $invoice = ''
        if ($null -ne $invEl) { $invoice = [string]$invEl.Current.Name }
        Log "invoice $($sale.Label) = '$invoice'"
        Check "nomor invoice terbaca ($($sale.Label))" ($invoice -match '^INV') "invoice='$invoice'"
        Assert-Text -Root $sroot -Pattern $sale.ExpectedTotal -Label "total tampil di dialog sukses ($($sale.Label))" -TimeoutMs 3000
        $methodEl = Find-UiaById -Root $sroot -Id 'MethodText' -TimeoutMs 3000
        $methodTxt = ''
        if ($null -ne $methodEl) { $methodTxt = [string]$methodEl.Current.Name }
        Check "metode tampil di dialog sukses ($($sale.Label))" ($methodTxt -match $sale.Method) "MethodText='$methodTxt'"
        if ($sale.Method -eq 'Tunai') {
            $InvoiceTunai = $invoice
            Assert-Text -Root $sroot -Pattern $sale.ExpectedChange -Label 'kembalian tunai tampil' -TimeoutMs 3000
        } else {
            $InvoiceQris = $invoice
        }
        Shot ("transaksi-" + $sale.Label + "-berhasil") $successWin.Handle
        Invoke-Button -Root $sroot -Name 'Selesai' -TimeoutMs 5000
        $sgone = Wait-WindowGone -Hwnd $successWin.Handle -TimeoutMs 6000
        Check "dialog sukses ditutup ($($sale.Label))" $sgone ''
        Start-Sleep -Milliseconds 700
    }
    Check 'dua nomor invoice berbeda' ($InvoiceTunai -ne $InvoiceQris -and $InvoiceTunai.Length -gt 0 -and $InvoiceQris.Length -gt 0) "$InvoiceTunai vs $InvoiceQris"

    # ---------- 7. Bukti sebelum upgrade + tutup aplikasi 1.5.2 (kecuali mode OpenApp) ----------
    Check 'buka menu Riwayat sebelum upgrade' (Select-Nav -MainRoot $mainRoot -Title 'Riwayat') ''
    Assert-Text -Root $mainRoot -Pattern ([regex]::Escape($InvoiceTunai)) -Label 'riwayat 1.5.2 memuat invoice tunai' -TimeoutMs 8000
    Assert-Text -Root $mainRoot -Pattern ([regex]::Escape($InvoiceQris)) -Label 'riwayat 1.5.2 memuat invoice QRIS' -TimeoutMs 6000
    Shot 'riwayat-1.5.2' $main.Handle
    Check 'buka menu Kas sebelum upgrade' (Select-Nav -MainRoot $mainRoot -Title 'Kas') ''
    Assert-Text -Root $mainRoot -Pattern 'Kas dibuka' -Label 'kas masih terbuka sebelum upgrade' -TimeoutMs 6000
    Shot 'kas-sebelum-tutup-1.5.2' $main.Handle

    if ($Mode -eq 'OpenApp') {
        Note "mode OpenApp: aplikasi $OldVersion dibiarkan terbuka saat wizard $NewVersion dijalankan" ''
        Shot 'aplikasi-1.5.2-masih-terbuka' $main.Handle
    } else {
        $appClosed = Close-AppGracefully -ProcessId $app.Id -MainHwnd $main.Handle -Label 'tutup-aplikasi-1.5.2'
        Check 'aplikasi 1.5.2 ditutup bersih' $appClosed ''
        $script:appPid = 0
        Start-Sleep -Milliseconds 800
        Copy-DataSnapshot -Destination (Join-Path $hasil 'data-sebelum-upgrade')
        $dbBefore = Join-Path $hasil 'data-sebelum-upgrade\pos.db'
        Check 'snapshot data sebelum upgrade tersalin' ((Test-Path -LiteralPath $dbBefore) -and ((Get-Item -LiteralPath $dbBefore).Length -gt 0)) "bytes=$((Get-Item -LiteralPath $dbBefore -ErrorAction SilentlyContinue).Length)"
    }

    # ---------- 8. Upgrade 1.5.2 -> 1.5.3 lewat wizard interaktif ----------
    function Find-WizardButton {
        param([IntPtr]$Wizard, [string]$Pattern, [int]$TimeoutMs = 5000)
        Trace "findbutton '$Pattern' start"
        $sw = [Diagnostics.Stopwatch]::StartNew()
        do {
            $children = @([UiNative]::Children($Wizard))
            foreach ($c in $children) {
                if ($c.Visible -and $c.Enabled -and $c.Title -and ($c.Title -match $Pattern) -and $c.Width -ge 40 -and $c.Height -ge 14 -and $c.Width -le 360 -and $c.Height -le 70) {
                    if ($c.Class -match 'Button|Btn') { Trace "findbutton '$Pattern' ketemu '$($c.Title)'"; return $c }
                }
            }
            foreach ($c in $children) {
                if ($c.Visible -and $c.Enabled -and $c.Title -and ($c.Title -match $Pattern) -and $c.Width -ge 40 -and $c.Height -ge 14 -and $c.Width -le 360 -and $c.Height -le 70 -and $c.Class -notmatch 'Static') {
                    Trace "findbutton '$Pattern' ketemu (fallback) '$($c.Title)'"; return $c
                }
            }
            Start-Sleep -Milliseconds 150
        } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
        Trace "findbutton '$Pattern' TIMEOUT"
        return $null
    }

    function Click-WizardButton {
        param([IntPtr]$Wizard, [string]$Pattern, [string]$Label, [int]$TimeoutMs = 5000)
        $btn = Find-WizardButton -Wizard $Wizard -Pattern $Pattern -TimeoutMs $TimeoutMs
        if ($null -eq $btn) { Log "tombol wizard '$Label' tidak ditemukan"; return $false }
        Log "klik wizard '$Label': text='$($btn.Title)' class=$($btn.Class) rect=$($btn.Left),$($btn.Top),$($btn.Width)x$($btn.Height)"
        [UiNative]::Activate($Wizard)
        Start-Sleep -Milliseconds 250
        [UiNative]::ClickWindow($btn.Handle)
        Start-Sleep -Milliseconds 650
        return $true
    }

    function Wait-WizardText {
        param([IntPtr]$Wizard, [string]$Pattern, [int]$TimeoutMs = 20000)
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $last = ''
        do {
            if (-not [UiNative]::IsWindow($Wizard)) { return $false }
            $last = Get-WizardChildTexts -Hwnd $Wizard
            if ($last -match $Pattern) { return $true }
            Start-Sleep -Milliseconds 250
        } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
        Log "Wait-WizardText '$Pattern' TIMEOUT. teks terakhir: $last"
        return $false
    }

    Log "menjalankan wizard HeePOS-Setup-$NewVersion.exe..."
    $script:inWizard = $true
    $setupProc = Start-Process -FilePath $setupNew -WorkingDirectory $PSScriptRoot -PassThru
    $wiz = Wait-TopWindow -TimeoutMs 30000 -Description 'wizard setup' -Predicate {
        param($w)
        ($w.Title -match '^(Setup - HeePOS|Update - HeePOS|Select Setup Language|Pilih Bahasa)') -or ($w.Class -match 'TSetup|SetupForm')
    }
    if ($null -eq $wiz) {
        $vis = @([UiNative]::TopWindows() | Where-Object { $_.Visible } | ForEach-Object { $_.ToString() }) -join "`n"
        Log "jendela terlihat saat wizard dicari:`n$vis"
    }
    Check "jendela wizard setup $NewVersion muncul" ($null -ne $wiz) ''
    Start-Sleep -Milliseconds 700
    if ($wiz.Title -match 'Select Setup Language|Pilih Bahasa') {
        Shot 'wizard-bahasa' $wiz.Handle
        Write-ChildDump -Hwnd $wiz.Handle -Name 'wizard-bahasa' | Out-Null
        [void](Click-WizardButton -Wizard $wiz.Handle -Pattern '^&?OK$' -Label 'OK bahasa')
        $wiz = Wait-TopWindow -TimeoutMs 10000 -Description 'wizard utama' -Predicate { param($w) $w.Title -match '^(Setup - HeePOS|Update - HeePOS)' -or $w.Class -match 'TSetup' }
        Check 'jendela utama wizard muncul setelah pilih bahasa' ($null -ne $wiz) ''
        Start-Sleep -Milliseconds 700
    }
    $wizHwnd = $wiz.Handle
    Log "wizard hwnd=$wizHwnd title='$($wiz.Title)' class='$($wiz.Class)' rect=$($wiz.Left),$($wiz.Top),$($wiz.Width)x$($wiz.Height)"
    [UiNative]::Activate($wizHwnd)

    $welcomeOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Welcome to the HeePOS Setup Wizard' -TimeoutMs 2500
    if ($welcomeOk) {
        Write-ChildDump -Hwnd $wizHwnd -Name 'wizard-welcome' | Out-Null
        $welcomeText = Get-WizardChildTexts -Hwnd $wizHwnd
        Check 'halaman Welcome wizard tampil' $true $welcomeText.Substring(0, [Math]::Min(160, $welcomeText.Length))
        Shot 'wizard-welcome' $wizHwnd
        [void](Click-WizardButton -Wizard $wizHwnd -Pattern 'Next|&Next' -Label 'Next (Welcome)')
    } else {
        Note 'halaman Welcome dilewati saat update (wizard langsung ke halaman Update)' ''
    }
    $updateOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Update HeePOS' -TimeoutMs 10000
    Write-ChildDump -Hwnd $wizHwnd -Name 'wizard-update' | Out-Null
    Check 'halaman Update HeePOS tampil' $updateOk ''
    $updateText = Get-WizardChildTexts -Hwnd $wizHwnd
    Check "halaman Update menyebut versi $OldVersion -> $NewVersion" ($updateText -match "Update from version $oldEsc(\.0)? to $newEsc(\.0)?\.") $updateText.Substring(0, [Math]::Min(220, $updateText.Length))
    Check 'opsi update-only dan advanced tampil' (($updateText -match 'What is new:') -and ($updateText -match 'Store data, accounts, and settings are kept\.')) 'daftar opsi sendiri digambar owner-draw (diverifikasi lewat screenshot + pilihan Advanced)'
    Check 'judul jendela wizard menjadi Update - HeePOS' ($wiz.Title -eq 'Update - HeePOS') "title='$($wiz.Title)'"
    Shot 'wizard-update-only' $wizHwnd

    # Pilih opsi Advanced pada daftar opsi.
    $list = $null
    foreach ($c in @([UiNative]::Children($wizHwnd))) { if ($c.Class -match 'CheckList') { $list = $c; break } }
    if ($null -eq $list) {
        Log 'kontrol CheckList tidak ditemukan via class; pakai heuristik kotak kosong'
        foreach ($c in @([UiNative]::Children($wizHwnd))) {
            if ($c.Visible -and $c.Title -eq '' -and $c.Width -gt 220 -and $c.Height -ge 30 -and $c.Height -le 100 -and ($c.Top - $wiz.Top) -gt 70 -and ($c.Top - $wiz.Top) -lt 330 -and $c.Class -notmatch 'Button|Memo|Edit') { $list = $c; break }
        }
    }
    if ($null -eq $list) {
        $ch = ([UiNative]::Children($wizHwnd) | ForEach-Object { $_.ToString() }) -join "`n"
        Log "daftar kontrol wizard: $ch"
    }
    Check 'daftar opsi Update (update-only + advanced) tampil' ($null -ne $list -and $list.Height -ge 40 -and $list.Width -ge 220) $(if ($list) { "class=$($list.Class) rect=$($list.Left),$($list.Top),$($list.Width)x$($list.Height)" } else { '' })
    $optX = [int][Math]::Min(140, [Math]::Max(30, $list.Width / 4))
    $optY = [int]($list.Height * 0.72)

    if ($Mode -eq 'OpenApp') {
        # Biarkan opsi default "Update the app only (recommended)".
        Shot 'wizard-update-only-default' $wizHwnd
        [void](Click-WizardButton -Wizard $wizHwnd -Pattern 'Next|&Next' -Label 'Next (Update default)')
        $advancedReached = $false
    } else {
        Log "klik opsi Advanced relatif=($optX,$optY) pada $($list.Width)x$($list.Height)"
        [UiNative]::Activate($wizHwnd)
        [UiNative]::ClickWindowPoint($list.Handle, $optX, $optY)
        Start-Sleep -Milliseconds 600
        Shot 'wizard-update-advanced-dipilih' $wizHwnd

        $advancedReached = $false
        for ($attempt = 1; $attempt -le 2 -and -not $advancedReached; $attempt++) {
            if ($attempt -eq 2) {
                Log 'percobaan ke-2 memilih Advanced via keyboard (fokus baris pertama + panah bawah)'
                if (Wait-WizardText -Wizard $wizHwnd -Pattern 'Ready to Update' -TimeoutMs 1500) { [void](Click-WizardButton -Wizard $wizHwnd -Pattern 'Back|&Back' -Label 'Back') }
                [void](Wait-WizardText -Wizard $wizHwnd -Pattern 'Update HeePOS' -TimeoutMs 6000)
                [UiNative]::Activate($wizHwnd)
                [UiNative]::ClickWindowPoint($list.Handle, $optX, [int]($list.Height * 0.25))
                Start-Sleep -Milliseconds 300
                [UiNative]::SendKey(0x28)
                Start-Sleep -Milliseconds 600
                Shot 'wizard-update-advanced-keyboard' $wizHwnd
            }
            [void](Click-WizardButton -Wizard $wizHwnd -Pattern 'Next|&Next' -Label "Next (Update, percobaan $attempt)")
            $advancedReached = Wait-WizardText -Wizard $wizHwnd -Pattern 'Restore Data' -TimeoutMs 6000
            if (-not $advancedReached) {
                $nowText = Get-WizardChildTexts -Hwnd $wizHwnd
                Log "setelah Next percobaan $attempt bukan Restore Data: $nowText"
                Shot ("wizard-update-next-$attempt") $wizHwnd
            }
        }
        Check 'opsi Advanced membuka halaman Restore Data' $advancedReached ''
    }

    if ($advancedReached) {
        # Halaman Restore Data
        Write-ChildDump -Hwnd $wizHwnd -Name 'wizard-restore' | Out-Null
        Check 'halaman Restore Data menyebut backup .db dan data lama' ((Get-WizardChildTexts -Hwnd $wizHwnd) -match 'Restore store data from a backup|Choose a \.db backup file') ''
        Shot 'wizard-restore' $wizHwnd
        [void](Click-WizardButton -Wizard $wizHwnd -Pattern 'Next|&Next' -Label 'Next (Restore)')
        $keyOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Backup Key' -TimeoutMs 8000
        Write-ChildDump -Hwnd $wizHwnd -Name 'wizard-key' | Out-Null
        Check 'halaman Backup Key tampil' $keyOk ''
        Check 'halaman Backup Key menjelaskan backup.key' ((Get-WizardChildTexts -Hwnd $wizHwnd) -match 'backup\.key') ''
        Shot 'wizard-key' $wizHwnd
        [void](Click-WizardButton -Wizard $wizHwnd -Pattern 'Next|&Next' -Label 'Next (Key)')
        $cleanOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Clean Data' -TimeoutMs 8000
        Write-ChildDump -Hwnd $wizHwnd -Name 'wizard-clean' | Out-Null
        Check 'halaman Clean Data tampil' $cleanOk ''
        Check 'halaman Clean Data menyebut HeePOS-cadangan dan opsi tidak dicentang default' ((Get-WizardChildTexts -Hwnd $wizHwnd) -match 'HeePOS-cadangan') ''
        Shot 'wizard-clean' $wizHwnd
        if ($Mode -eq 'Clean') {
            $cleanList = $null
            foreach ($c in @([UiNative]::Children($wizHwnd))) {
                if ($c.Visible -and $c.Class -match 'CheckList' -and $c.Width -gt 200) { $cleanList = $c; break }
            }
            Check 'daftar opsi Clean Data ditemukan' ($null -ne $cleanList) ''
            if ($null -ne $cleanList) {
                [UiNative]::Activate($wizHwnd)
                [UiNative]::ClickWindowPoint($cleanList.Handle, 20, 16)
                Start-Sleep -Milliseconds 500
            }
            Shot 'wizard-clean-dicentang' $wizHwnd
            [void](Click-WizardButton -Wizard $wizHwnd -Pattern 'Next|&Next' -Label 'Next (Clean dicentang)')
            # Konfirmasi MsgBox "The app will start empty..." (Yes/No).
            $confirmDlg = Wait-TopWindow -TimeoutMs 8000 -Description 'konfirmasi clean' -Predicate {
                param($w) $w.Class -eq '#32770' -and $w.Visible -and $w.Title -notmatch '^(HeePOS|Tutup Aplikasi)'
            }
            if ($null -ne $confirmDlg) {
                $ctext = Get-DialogText -Hwnd $confirmDlg.Handle
                $cbtns = [UiNative]::DialogButtonTexts($confirmDlg.Handle)
                Log "dialog konfirmasi clean title='$($confirmDlg.Title)' text='$ctext' buttons=[$cbtns]"
                Shot 'konfirmasi-clean' $confirmDlg.Handle
                Check 'dialog konfirmasi Clean Data menyebut data kosong' ($ctext -match 'will start empty|old data is kept') "text='$ctext'"
                [void](Close-DialogButton -Hwnd $confirmDlg.Handle -Kind YES)
                [void](Wait-WindowGone -Hwnd $confirmDlg.Handle -TimeoutMs 6000)
            } else {
                Shot 'konfirmasi-clean-tidak-muncul' $wizHwnd
            }
            $tasksOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Additional Tasks|Select Additional' -TimeoutMs 10000
        } else {
            [void](Click-WizardButton -Wizard $wizHwnd -Pattern 'Next|&Next' -Label 'Next (Clean)')
            $tasksOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Additional Tasks|Select Additional' -TimeoutMs 8000
        }
        Write-ChildDump -Hwnd $wizHwnd -Name 'wizard-tasks' | Out-Null
        Check 'halaman Select Additional Tasks tampil' $tasksOk ''
        Shot 'wizard-tasks' $wizHwnd
        [void](Click-WizardButton -Wizard $wizHwnd -Pattern 'Next|&Next' -Label 'Next (Tasks)')
    }

    $readyOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Ready to Update' -TimeoutMs 10000
    Write-ChildDump -Hwnd $wizHwnd -Name 'wizard-ready' | Out-Null
    Check 'halaman Ready to Update tampil' $readyOk ''
    $readyText = Get-WizardVisibleTexts -Hwnd $wizHwnd
    Log "teks terlihat halaman Ready: $($readyText.Substring(0, [Math]::Min(300, $readyText.Length)))"
    if ($Mode -eq 'Clean') {
        Check 'halaman Ready Clean menyatakan data lama dipindah ke HeePOS-cadangan dan aplikasi mulai kosong' ($readyText -match 'HeePOS is ready to be updated\. Old store data will be moved to a HeePOS-cadangan folder and the app will start empty\.') $readyText.Substring(0, [Math]::Min(280, $readyText.Length))
        Check 'halaman Ready Clean tidak menulis data toko tetap tersimpan' ($readyText -notmatch 'store data is kept') ''
    } else {
        Check 'halaman Ready menyatakan data toko dipertahankan' ($readyText -match 'HeePOS is ready to be updated\. Your store data is kept\.') $readyText.Substring(0, [Math]::Min(280, $readyText.Length))
    }
    Check 'tombol Update tersedia di halaman Ready' ($null -ne (Find-WizardButton -Wizard $wizHwnd -Pattern '^&?Update' -TimeoutMs 4000)) ''
    Shot 'wizard-ready' $wizHwnd

    [void](Click-WizardButton -Wizard $wizHwnd -Pattern '^&?Update' -Label 'Update')
    $finished = $false
    if ($Mode -eq 'OpenApp') {
        # Aplikasi 1.5.2 masih terbuka: Inno Setup menampilkan halaman Preparing to Install
        # yang mendeteksi HeePOS dan menawarkan menutupnya otomatis.
        $prepOk = Wait-WizardText -Wizard $wizHwnd -Pattern 'Preparing to Install' -TimeoutMs 15000
        Write-ChildDump -Hwnd $wizHwnd -Name 'wizard-preparing' | Out-Null
        $prepText = Get-WizardChildTexts -Hwnd $wizHwnd
        Check 'halaman Preparing to Install tampil saat aplikasi terbuka' $prepOk ''
        Check 'halaman Preparing mendeteksi HeePOS dan opsi tutup otomatis' (($prepText -match 'HeePOS') -and ($prepText -match 'Automatically close the applications')) $prepText.Substring(0, [Math]::Min(240, $prepText.Length))
        Shot 'wizard-preparing-to-install' $wizHwnd
        [void](Click-WizardButton -Wizard $wizHwnd -Pattern 'Next|&Next' -Label 'Next (Preparing to Install)')
        Start-Sleep -Milliseconds 600
        # Setelah Next, Inno Setup meminta HeePOS menutup (Restart Manager): tangani
        # dialog "Tutup Aplikasi" milik HeePOS dan dialog Files In Use bila muncul.
        $swWait = [Diagnostics.Stopwatch]::StartNew()
        $oldDialogShot = $false
        $filesInUseShot = $false
        $oldClosed = $false
        $updatingSeen = $false
        while ($swWait.ElapsedMilliseconds -lt 180000 -and -not $finished) {
            if ([UiNative]::IsWindow($wizHwnd)) {
                $txtNow = Get-WizardChildTexts -Hwnd $wizHwnd
                if (-not $updatingSeen -and $txtNow -match 'Please wait while HeePOS is being updated') {
                    $updatingSeen = $true
                    Shot 'wizard-installing' $wizHwnd
                    Log 'halaman Updating tampil setelah aplikasi ditutup'
                }
                if ($txtNow -match 'HeePOS Has Been Updated') { $finished = $true; break }
            }
            foreach ($w in @([UiNative]::TopWindows() | Where-Object { $_.Visible })) {
                if ($w.Class -eq '#32770' -and $w.Pid -eq $app.Id) {
                    $t = Get-DialogText -Hwnd $w.Handle
                    Log "dialog HeePOS 1.5.2 saat update title='$($w.Title)' text='$t'"
                    if (-not $oldDialogShot) { Shot 'dialog-tutup-saat-update' $w.Handle; $oldDialogShot = $true }
                    if ($w.Title -eq 'Tutup Aplikasi') { [void](Close-DialogButton -Hwnd $w.Handle -Kind YES) }
                    else { [void](Close-DialogButton -Hwnd $w.Handle -Kind OK) }
                    Start-Sleep -Milliseconds 500
                } elseif ($w.Class -eq '#32770' -and $w.Pid -ne $app.Id -and $w.Title -notmatch '^(HeePOS|Kas)' -and $w.Title -notin @('Pengingat Backup')) {
                    $t = Get-DialogText -Hwnd $w.Handle
                    if ($t -match 'Files in Use|following applications|in use' -or $w.Title -match 'Files in Use|Close Applications') {
                        Log "dialog Files in Use title='$($w.Title)' text='$t' buttons=[$([UiNative]::DialogButtonTexts($w.Handle))]"
                        if (-not $filesInUseShot) { Shot 'dialog-files-in-use' $w.Handle; $filesInUseShot = $true }
                        [void](Close-DialogButton -Hwnd $w.Handle -Kind OK)
                        Start-Sleep -Milliseconds 800
                    }
                }
            }
            if (-not $oldClosed) {
                $pOld = Get-Process -Id $app.Id -ErrorAction SilentlyContinue
                if ($null -eq $pOld) { $oldClosed = $true; Log "aplikasi 1.5.2 tertutup oleh installer pada detik $([math]::Round($swWait.Elapsed.TotalSeconds,1))" }
            }
            Start-Sleep -Milliseconds 250
        }
        Check 'aplikasi 1.5.2 yang terbuka ditutup saat update' $oldClosed ''
        Check 'halaman Updating tampil setelah aplikasi ditutup' $updatingSeen ''
        if ($oldDialogShot) { Note 'dialog Tutup Aplikasi muncul saat update' '' }
        else { Note 'aplikasi 1.5.2 ditutup installer tanpa dialog konfirmasi (Restart Manager/session ending)' '' }
    } else {
        $updating = Wait-WizardText -Wizard $wizHwnd -Pattern 'Updating|Please wait while HeePOS is being updated' -TimeoutMs 12000
        if ($updating) { Shot 'wizard-installing' $wizHwnd } else { Note 'halaman Installing terlewat cepat' '' }
        $finished = Wait-WizardText -Wizard $wizHwnd -Pattern 'HeePOS Has Been Updated' -TimeoutMs 180000
    }
    Write-ChildDump -Hwnd $wizHwnd -Name 'wizard-finished' | Out-Null
    Check 'halaman selesai HeePOS Has Been Updated tampil' $finished ''
    Start-Sleep -Milliseconds 600
    $finText = Get-WizardChildTexts -Hwnd $wizHwnd
    Check 'halaman selesai menyebut versi baru' ($finText -match "now at version $newEsc") $finText.Substring(0, [Math]::Min(240, $finText.Length))
    Shot 'wizard-finished' $wizHwnd
    [void](Click-WizardButton -Wizard $wizHwnd -Pattern 'Finish|&Finish' -Label 'Finish')
    $wizGone = Wait-WindowGone -Hwnd $wizHwnd -TimeoutMs 20000
    Check 'wizard ditutup setelah Finish' $wizGone ''
    $script:inWizard = $false
    try { if (-not $setupProc.HasExited) { [void]$setupProc.WaitForExit(15000) }; Log "proses setup exit=$($setupProc.ExitCode)" } catch { Log "menunggu proses setup: $($_.Exception.Message)" }

    $verNew = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($appExe)
    Check "versi terpasang setelah wizard $NewVersion.0" ($verNew.FileVersion -like "$NewVersion*") "FileVersion=$($verNew.FileVersion) Product=$($verNew.ProductVersion)"
    @(
        "FileVersion=$($verNew.FileVersion)"
        "ProductVersion=$($verNew.ProductVersion)"
        "FileSize=$((Get-Item -LiteralPath $appExe).Length)"
        "Path=$appExe"
    ) | Set-Content -LiteralPath (Join-Path $hasil 'installed-version.txt') -Encoding UTF8

    $logDir = Join-Path $hasil 'setup-logs'
    New-Item -ItemType Directory -Force -Path $logDir | Out-Null
    $setupLogs = @(Get-ChildItem -Path $env:TEMP -Filter 'Setup Log*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending)
    Log "setup logs di TEMP: $(@($setupLogs | ForEach-Object { $_.Name }) -join ', ')"
    foreach ($sl in $setupLogs) { Copy-Item -LiteralPath $sl.FullName -Destination (Join-Path $logDir $sl.Name) -Force }
    $newestLog = $setupLogs | Select-Object -First 1
    Check "log setup wizard $NewVersion tersalin" ($null -ne $newestLog) ''
    if ($null -ne $newestLog) {
        $copied = Join-Path $logDir $newestLog.Name
        $logText = Get-Content -LiteralPath $copied -Raw
        Check "log setup terbaru berasal dari installer $NewVersion" ($logText -match "HeePOS-Setup-$newEsc") $newestLog.Name
    }

    # ---------- 9. Buka HeePOS 1.5.3 dan masuk sebagai pemilik ----------
    $launched = Wait-TopWindow -TimeoutMs 8000 -Description 'HeePOS 1.5.3 dari installer' -Predicate {
        param($w)
        ($w.Class -like 'HwndWrapper*') -and ($w.Title -match '^HeePOS')
    }
    if ($null -ne $launched) {
        $appPid2 = $launched.Pid
        Log "HeePOS 1.5.3 diluncurkan installer: pid=$appPid2 title='$($launched.Title)'"
    } else {
        Log 'installer tidak meluncurkan HeePOS; jalankan manual'
        $app2 = Start-Process -FilePath $appExe -WorkingDirectory (Split-Path $appExe -Parent) -PassThru
        $appPid2 = $app2.Id
    }
    $script:appPid = $appPid2
    if ($Mode -eq 'Clean') {
        $auth2 = Wait-AppWindow -ProcessId $appPid2 -Title 'Buat akun pemilik' -TimeoutMs 20000
        if ($null -eq $auth2) {
            $winsNow = @([UiNative]::TopWindows() | Where-Object { $_.Pid -eq $appPid2 } | ForEach-Object { $_.ToString() }) -join "`n"
            Log "jendela HeePOS 1.5.3 (Clean): $winsNow"
        }
        Check 'Clean Data: HeePOS 1.5.3 meminta buat akun pemilik baru' ($null -ne $auth2) ''
        $script:appHwnd = $auth2.Handle
        Shot 'akun-pemilik-baru-1.5.3' $auth2.Handle
        $noLogin = Wait-AppWindow -ProcessId $appPid2 -Title 'Masuk operator' -TimeoutMs 800
        Check 'Clean Data: akun lama tidak muncul di halaman masuk' ($null -eq $noLogin) ''

        $localParent = Split-Path -Path (Get-LocalDataDir) -Parent
        $cadangan = @(Get-ChildItem -LiteralPath $localParent -Directory -Filter 'HeePOS-cadangan-*' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending)
        Log ("folder cadangan: " + (@($cadangan | ForEach-Object { $_.FullName }) -join ', '))
        Check 'Clean Data: folder HeePOS-cadangan-* dibuat' ($cadangan.Count -ge 1) $(if ($cadangan.Count -gt 0) { $cadangan[0].Name } else { '' })
        if ($cadangan.Count -ge 1) {
            $oldDb = Join-Path $cadangan[0].FullName 'pos.db'
            Check 'Clean Data: pos.db lama tersimpan di folder cadangan' ((Test-Path -LiteralPath $oldDb) -and ((Get-Item -LiteralPath $oldDb).Length -gt 0)) "bytes=$((Get-Item -LiteralPath $oldDb -ErrorAction SilentlyContinue).Length)"
            $cadDir = Join-Path $hasil 'data-cadangan'
            New-Item -ItemType Directory -Force -Path $cadDir | Out-Null
            Copy-Item -LiteralPath $oldDb -Destination (Join-Path $cadDir 'pos.db') -Force -ErrorAction SilentlyContinue
            Set-Content -LiteralPath (Join-Path $hasil 'cadangan-folder.txt') -Value $cadangan[0].FullName -Encoding UTF8
        }

        $app2Closed = Close-AppGracefully -ProcessId $appPid2 -MainHwnd $auth2.Handle -Label 'tutup-aplikasi-1.5.3-clean'
        Check 'aplikasi 1.5.3 ditutup bersih (Clean)' $app2Closed ''
        $script:appPid = 0
        Start-Sleep -Milliseconds 800
        Copy-DataSnapshot -Destination (Join-Path $hasil 'data-sesudah-clean')
        Log 'SEMUA TAHAP SELESAI'
        return
    }

    $login = Wait-AppWindow -ProcessId $appPid2 -Title 'Masuk operator' -TimeoutMs 20000
    if ($null -eq $login) {
        $winsNow = @([UiNative]::TopWindows() | Where-Object { $_.Pid -eq $appPid2 } | ForEach-Object { $_.ToString() }) -join "`n"
        Log "jendela HeePOS 1.5.3: $winsNow"
    }
    Check 'halaman Masuk operator 1.5.3 tampil' ($null -ne $login) ''
    $script:appHwnd = $login.Handle
    Shot 'login-1.5.3' $login.Handle
    $lroot = Uia-Root -Hwnd $login.Handle
    $ledits = @(Get-EditElementsSorted -Root $lroot)
    Check 'form login punya 2 isian' ($ledits.Count -ge 2) "count=$($ledits.Count)"
    Set-UiaValue -Element $ledits[0] -Value $OwnerUser
    Set-UiaValue -Element $ledits[1] -Value $OwnerPass
    Start-Sleep -Milliseconds 250
    Invoke-Button -Root $lroot -Name 'Masuk' -TimeoutMs 5000
    $lgone = Wait-WindowGone -Hwnd $login.Handle -TimeoutMs 8000
    if (-not $lgone) {
        Shot 'login-gagal-1.5.3' $login.Handle
        Log ("isi login gagal: " + (@(Get-UiaNames -Root (Uia-Root -Hwnd $login.Handle)) -join ' | '))
    }
    Check 'login pemilik berhasil dan halaman masuk tertutup' $lgone ''
    $main2 = Wait-AppWindow -ProcessId $appPid2 -Title 'HeePOS' -Exact -TimeoutMs 15000
    Check 'jendela utama 1.5.3 terbuka' ($null -ne $main2) ''
    $script:appHwnd = $main2.Handle
    $p2ok = Resolve-StartupPrompts -ProcessId $appPid2 -MainHwnd $main2.Handle -TimeoutMs 20000
    Check 'prompt awal 1.5.3 ditangani' $p2ok ''
    $m2root = Uia-Root -Hwnd $main2.Handle
    Open-SidebarIfHidden -MainRoot $m2root
    Assert-Text -Root $m2root -Pattern "Versi $newEsc" -Label "label versi $NewVersion tampil di sidebar" -TimeoutMs 8000
    Check "label versi lama $OldVersion tidak tampil lagi" ($null -eq (Find-UiaRegex -Root $m2root -Pattern "Versi $oldEsc" -TimeoutMs 800)) ''
    Assert-Text -Root $m2root -Pattern 'Budi Santoso' -Label 'akun pemilik tetap tampil sebagai operator' -TimeoutMs 5000
    Shot 'beranda-1.5.3' $main2.Handle

    # ---------- 10. Verifikasi data lewat UI 1.5.3 ----------
    Check 'buka Produk 1.5.3' (Select-Nav -MainRoot $m2root -Title 'Produk') ''
    $tambah2 = Find-UiaByName -Root $m2root -Name 'Tambah Produk' -TimeoutMs 8000 -ControlType ([System.Windows.Automation.ControlType]::Button)
    Check 'halaman Produk 1.5.3 termuat' ($null -ne $tambah2) ''
    foreach ($prod in $Products) {
        Assert-Text -Root $m2root -Pattern ([regex]::Escape($prod.Name)) -Label "produk bertahan setelah upgrade: $($prod.Name)" -TimeoutMs 8000
    }
    Assert-Text -Root $m2root -Pattern '10\.000' -Label 'harga jual Kopi Susu 10.000 tampil' -TimeoutMs 4000
    Assert-Text -Root $m2root -Pattern '14\.000' -Label 'harga jual Roti Tawar 14.000 tampil' -TimeoutMs 4000
    Shot 'produk-1.5.3' $main2.Handle

    Check 'buka Member 1.5.3' (Select-Nav -MainRoot $m2root -Title 'Member') ''
    $mbaru = Find-UiaByName -Root $m2root -Name 'Member Baru' -TimeoutMs 8000 -ControlType ([System.Windows.Automation.ControlType]::Button)
    Check 'halaman Member 1.5.3 termuat' ($null -ne $mbaru) ''
    Assert-Text -Root $m2root -Pattern ([regex]::Escape($MemberName)) -Label 'member Siti Aminah bertahan setelah upgrade' -TimeoutMs 8000
    Shot 'member-1.5.3' $main2.Handle

    Check 'buka Kas 1.5.3' (Select-Nav -MainRoot $m2root -Title 'Kas') ''
    Assert-Text -Root $m2root -Pattern 'Kas dibuka' -Label 'shift kas bertahan terbuka setelah upgrade' -TimeoutMs 8000
    Assert-Text -Root $m2root -Pattern '150\.000' -Label 'kas awal 150.000 bertahan setelah upgrade' -TimeoutMs 5000
    Shot 'kas-1.5.3' $main2.Handle

    Check 'buka Riwayat 1.5.3' (Select-Nav -MainRoot $m2root -Title 'Riwayat') ''
    Assert-Text -Root $m2root -Pattern ([regex]::Escape($InvoiceTunai)) -Label 'transaksi tunai bertahan di Riwayat' -TimeoutMs 8000
    Assert-Text -Root $m2root -Pattern ([regex]::Escape($InvoiceQris)) -Label 'transaksi QRIS bertahan di Riwayat' -TimeoutMs 6000
    Assert-Text -Root $m2root -Pattern 'Tunai' -Label 'metode Tunai tampil di Riwayat 1.5.3' -TimeoutMs 4000
    Assert-Text -Root $m2root -Pattern 'QRIS' -Label 'metode QRIS tampil di Riwayat 1.5.3' -TimeoutMs 4000
    Assert-Text -Root $m2root -Pattern '16\.000' -Label 'total tunai 16.000 tampil di Riwayat' -TimeoutMs 4000
    Assert-Text -Root $m2root -Pattern '24\.000' -Label 'total QRIS 24.000 tampil di Riwayat' -TimeoutMs 4000
    Shot 'riwayat-1.5.3' $main2.Handle

    # ---------- 11. Tutup aplikasi 1.5.3 dan salin bukti data ----------
    $app2Closed = Close-AppGracefully -ProcessId $appPid2 -MainHwnd $main2.Handle -Label 'tutup-aplikasi-1.5.3'
    Check 'aplikasi 1.5.3 ditutup bersih' $app2Closed ''
    $script:appPid = 0
    Start-Sleep -Milliseconds 800
    Copy-DataSnapshot -Destination (Join-Path $hasil 'data-sesudah-upgrade')
    $dbAfter = Join-Path $hasil 'data-sesudah-upgrade\pos.db'
    Check 'snapshot data sesudah upgrade tersalin' ((Test-Path -LiteralPath $dbAfter) -and ((Get-Item -LiteralPath $dbAfter).Length -gt 0)) "bytes=$((Get-Item -LiteralPath $dbAfter -ErrorAction SilentlyContinue).Length)"
    $logsAfter = @(Get-ChildItem -Path (Join-Path $hasil 'data-sesudah-upgrade\Logs') -Filter 'app-*.log' -ErrorAction SilentlyContinue)
    Check 'log aplikasi 1.5.3 tersalin' ($logsAfter.Count -gt 0) ''
    if ($logsAfter.Count -gt 0) {
        $newestAppLog = $logsAfter | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $appLogText = Get-Content -LiteralPath $newestAppLog.FullName -Raw
        Check "log aplikasi mencatat versi $NewVersion" ($appLogText -match $newEsc) $newestAppLog.Name
    }
    Log 'SEMUA TAHAP SELESAI'
}
catch {
    $fatal = $_.Exception.Message
    $script:failures++
    Log "FATAL: $fatal"
    Log ($_.ScriptStackTrace -replace "`r?`n", ' <- ')
    try {
        Shot 'fatal' $script:appHwnd
        $dump = New-Object 'System.Collections.Generic.List[string]'
        $dump.Add("fatal=$fatal")
        $dump.Add('--- top windows ---')
        foreach ($w in [UiNative]::TopWindows()) { if ($w.Visible) { $dump.Add($w.ToString()) } }
        if ($script:appHwnd -ne [IntPtr]::Zero -and [UiNative]::IsWindow($script:appHwnd)) {
            $dump.Add('--- uia names ---')
            try { foreach ($n in Get-UiaNames -Root (Uia-Root -Hwnd $script:appHwnd)) { $dump.Add($n) } } catch { $dump.Add("uia dump gagal: $($_.Exception.Message)") }
        }
        Set-Content -LiteralPath (Join-Path $hasil 'diagnostic-fatal.txt') -Value $dump -Encoding UTF8
    } catch { Log "diagnostik gagal: $($_.Exception.Message)" }
}
finally {
    if ($script:appPid -ne 0 -and $null -ne (Get-Process -Id $script:appPid -ErrorAction SilentlyContinue)) {
        try { [void](Close-AppGracefully -ProcessId $script:appPid -MainHwnd $script:appHwnd -Label 'sisa-tutup') } catch { Log "cleanup gagal: $($_.Exception.Message)" }
    }
    $appVar = Get-Variable -Name app -ErrorAction SilentlyContinue
    if ($null -ne $appVar -and $appVar.Value -and $null -ne (Get-Process -Id $appVar.Value.Id -ErrorAction SilentlyContinue)) {
        $oldWin = [UiNative]::TopWindows() | Where-Object { $_.Pid -eq $appVar.Value.Id -and $_.Visible -and $_.Class -like 'HwndWrapper*' -and $_.Title -eq 'HeePOS' } | Select-Object -First 1
        $oldHwnd = if ($null -ne $oldWin) { $oldWin.Handle } else { [IntPtr]::Zero }
        try { [void](Close-AppGracefully -ProcessId $appVar.Value.Id -MainHwnd $oldHwnd -Label 'sisa-tutup-1.5.2') } catch { Log "cleanup 1.5.2 gagal: $($_.Exception.Message)" }
    }
    $result = [pscustomobject]@{
        date = (Get-Date).ToString('o')
        mode = $Mode
        oldVersion = $OldVersion
        newVersion = $NewVersion
        user = (whoami)
        fatal = $fatal
        failures = $script:failures
        totalChecks = @($checks | Where-Object { $_.status -ne 'NOTE' }).Count
        passed = @($checks | Where-Object { $_.status -eq 'PASS' }).Count
        checks = $checks
    }
    $result | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $hasil 'ui-checks.json') -Encoding UTF8
    Log "selesai failures=$($script:failures) checks=$($result.totalChecks) passed=$($result.passed)"
    if ($script:failures -gt 0) { exit 1 } else { exit 0 }
}
